using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Core.Event;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game;

/// <summary>
/// Duels between two players, like the original's duel manager: one /pvp asks, the other's /pvp
/// accepts and starts the fight; the winner's victim may take revenge with /pvp; a duel ends after 10 minutes
/// without a hit. Commands still run on the connection threads (ADR-001 step 1), hence the lock.
/// </summary>
public sealed class PvpManager
{
    public static readonly TimeSpan Expiry = TimeSpan.FromMinutes(10);

    /// <summary>A challenge nobody answers lapses after this long</summary>
    public static readonly TimeSpan ChallengeExpiry = TimeSpan.FromSeconds(30);

    /// <summary>A player gets a new challenge at most this often, from anybody (ten a second would bury the chat)</summary>
    public static readonly TimeSpan TargetWait = TimeSpan.FromSeconds(5);

    // PVP_MODE_* of the original
    internal const byte MODE_NONE = 0;
    internal const byte MODE_AGREE = 1;
    internal const byte MODE_FIGHT = 2;
    internal const byte MODE_REVENGE = 3;

    private sealed class Duel(uint high, uint low)
    {
        public readonly uint High = high;
        public readonly uint Low = low;
        public bool HighAgrees;
        public bool LowAgrees;
        public bool Revenge;
        public long LastFight;

        public bool IsFight => HighAgrees && LowAgrees;

        public bool Agrees(uint pid) => pid == High ? HighAgrees : LowAgrees;

        /// <summary>The packet's mode, and whether High is its src (the one who agrees). Read it under the lock.</summary>
        public (byte Mode, bool HighIsSrc) State =>
            IsFight ? (MODE_FIGHT, true) : (Revenge ? MODE_REVENGE : MODE_AGREE, HighAgrees);

        public void Agree(uint pid)
        {
            if (pid == High) HighAgrees = true;
            else LowAgrees = true;
        }
    }

    private readonly IWorld _world;
    private readonly EventSystem _events;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly Dictionary<(uint High, uint Low), Duel> _duels = new();
    private readonly Dictionary<uint, long> _lastChallenge = new(); // by target pid, when it was last challenged

    public PvpManager(IWorld world, EventSystem events, TimeProvider time)
    {
        _world = world;
        _events = events;
        _time = time;
    }

    private static (uint High, uint Low) Key(uint a, uint b) => (Math.Max(a, b), Math.Min(a, b));

    /// <summary>/pvp: asks for a duel, or accepts the one the other player asked for (or takes revenge)</summary>
    public void Request(IPlayerEntity from, IPlayerEntity to)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        uint fromPid = from.Player.Id, toPid = to.Player.Id;
        if (fromPid == toPid || from.Dead || to.Dead) return;

        // Asking and answering both need the other in view: the original lets anybody in the game be challenged
        if (!InReach(from, to))
        {
            from.SendText(Texts.PvpTooFar, to.Name);
            return;
        }

        bool started;
        Duel duel;
        (byte, bool) state;
        lock (_lock)
        {
            if (_duels.TryGetValue(Key(fromPid, toPid), out var existing))
            {
                var wasFight = existing.IsFight;
                var asked = existing.Agrees(fromPid);
                existing.Agree(fromPid);
                if (wasFight) return;
                if (!existing.IsFight)
                {
                    if (asked) from.SendText(Texts.PvpAlreadyAsked, to.Name);
                    return;
                }

                existing.LastFight = _time.GetTimestamp();
                duel = existing;
                started = true;
            }
            else
            {
                // The original starts such a duel and then lets neither hit the other (a party never fights itself)
                if (from.Party is not null && from.Party == to.Party)
                {
                    from.SendText(Texts.PvpSameParty, to.Name);
                    return;
                }

                var now = _time.GetTimestamp();
                if (_lastChallenge.TryGetValue(toPid, out var last) && _time.GetElapsedTime(last, now) < TargetWait)
                {
                    from.SendText(Texts.PvpTargetBusy, to.Name);
                    return;
                }

                if (_lastChallenge.Count >= 512) PruneChallenges(now);
                _lastChallenge[toPid] = now;
                var (high, low) = Key(fromPid, toPid);
                duel = new Duel(high, low) { LastFight = now };
                duel.Agree(fromPid);
                _duels[(high, low)] = duel;
                started = false;
            }

            state = duel.State;
        }

        if (!started)
        {
            _events.EnqueueEvent(() => Expire(duel), Expiry);
            _events.EnqueueEvent(() => ExpireChallenge(duel), ChallengeExpiry);
        }

        Broadcast(duel, state);
        if (started)
        {
            from.SendText(Texts.PvpStarted, to.Name);
            to.SendText(Texts.PvpStarted, from.Name);
        }
        else
        {
            to.SendText(Texts.PvpChallenged, from.Name, (int)ChallengeExpiry.TotalSeconds);
            from.SendText(Texts.PvpChallengeSent, to.Name);
        }
    }

    /// <summary>
    /// /pvp_refuse: the challenged player turns a waiting challenge down, or the challenger takes it back. A duel
    /// already fought is not ended this way. The other player is told.
    /// </summary>
    public void Refuse(IPlayerEntity from, IPlayerEntity other)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(other);
        Duel duel;
        bool withdrawn;
        lock (_lock)
        {
            if (!_duels.TryGetValue(Key(from.Player.Id, other.Player.Id), out var found) || found.IsFight)
            {
                from.SendText(Texts.PvpNothingToRefuse, other.Name);
                return;
            }

            duel = found;
            withdrawn = duel.Agrees(from.Player.Id);
            _duels.Remove((duel.High, duel.Low));
        }

        Broadcast(duel, Ended);
        from.SendText(withdrawn ? Texts.PvpWithdrawnYou : Texts.PvpRefusedYou, other.Name);
        other.SendText(withdrawn ? Texts.PvpWithdrawn : Texts.PvpRefused, from.Name);
    }

    /// <summary>Same map and inside the view distance, the range in which players see each other</summary>
    private static bool InReach(IPlayerEntity a, IPlayerEntity b) =>
        a.Map is not null && a.Map == b.Map && a.DistanceTo(b) <= Entity.VIEW_DISTANCE;

    private void PruneChallenges(long now)
    {
        foreach (var (pid, at) in _lastChallenge)
        {
            if (_time.GetElapsedTime(at, now) >= TargetWait) _lastChallenge.Remove(pid);
        }
    }

    /// <summary>
    /// Whether one player may hit another, like the original's attack check for players: another empire
    /// always; a duel being fought always, even for two who joined one party after it began; otherwise the same
    /// party never; otherwise no. Each hit of a duel keeps it alive.
    /// </summary>
    // ponytail: PK modes (free/guild/revenge) and alignment are not implemented, so in the same empire only a duel
    // allows a hit, as in the original's default peace mode.
    public bool CanAttack(IPlayerEntity attacker, IPlayerEntity victim)
    {
        ArgumentNullException.ThrowIfNull(attacker);
        ArgumentNullException.ThrowIfNull(victim);
        if (attacker == victim) return false;
        if (attacker.Empire != victim.Empire) return true;

        lock (_lock)
        {
            if (!_duels.TryGetValue(Key(attacker.Player.Id, victim.Player.Id), out var duel) || !duel.IsFight)
            {
                return false;
            }

            duel.LastFight = _time.GetTimestamp();
            return true;
        }
    }

    /// <summary>Whether the player is fighting a duel right now, with anyone</summary>
    public bool IsDueling(IPlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        lock (_lock)
        {
            foreach (var (key, duel) in _duels)
            {
                if (duel.IsFight && (key.High == player.Player.Id || key.Low == player.Player.Id)) return true;
            }

            return false;
        }
    }

    /// <summary>Whether the two are fighting a duel right now (they are enemies for as long as it lasts)</summary>
    public bool InDuel(IPlayerEntity a, IPlayerEntity b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        lock (_lock)
        {
            return _duels.TryGetValue(Key(a.Player.Id, b.Player.Id), out var duel) && duel.IsFight;
        }
    }

    /// <summary>
    /// A player died. Killed by the duel partner during a fight: the partner wins, the duel waits for the
    /// loser's revenge (/pvp again). True for a death in a duel, like the original's death in a duel (no murder, no alignment).
    /// </summary>
    public bool Died(IPlayerEntity victim, IPlayerEntity? killer)
    {
        ArgumentNullException.ThrowIfNull(victim);
        if (killer is null) return false;

        Duel duel;
        (byte, bool) state;
        lock (_lock)
        {
            if (!_duels.TryGetValue(Key(victim.Player.Id, killer.Player.Id), out var found) || !found.IsFight)
            {
                return false;
            }

            duel = found;
            duel.LastFight = _time.GetTimestamp();
            duel.Revenge = true;
            if (victim.Player.Id == duel.High) duel.HighAgrees = false;
            else duel.LowAgrees = false;
            state = duel.State;
        }

        Broadcast(duel, state);
        return true;
    }

    /// <summary>
    /// The player left the world (logout, lost connection, warp): their duels end.
    /// </summary>
    // ponytail: the original keeps duels across a reconnect (its disconnect does nothing and its connect updates
    // the VID); ours ends them, the VID changes anyway. Keep them by PID if players ask for it.
    public void Leave(IPlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var pid = player.Player.Id;
        List<Duel>? ended = null;
        lock (_lock)
        {
            foreach (var (key, duel) in _duels)
            {
                if (key.High != pid && key.Low != pid) continue;
                (ended ??= []).Add(duel);
                _duels.Remove(key);
            }
        }

        if (ended is null) return;
        foreach (var duel in ended) Broadcast(duel, Ended, leaving: player);
    }

    internal bool IsFight(uint pidA, uint pidB)
    {
        lock (_lock) return _duels.TryGetValue(Key(pidA, pidB), out var duel) && duel.IsFight;
    }

    /// <summary>A challenge nobody answered lapses; a duel being fought, or waiting for revenge, is the other expiry's</summary>
    private TimeSpan ExpireChallenge(Duel duel)
    {
        lock (_lock)
        {
            if (!_duels.TryGetValue((duel.High, duel.Low), out var current) || current != duel || duel.IsFight ||
                duel.Revenge)
            {
                return TimeSpan.Zero;
            }

            _duels.Remove((duel.High, duel.Low));
        }

        Broadcast(duel, Ended);
        var (high, low) = (_world.GetPlayerByPid(duel.High), _world.GetPlayerByPid(duel.Low));
        if (high is null || low is null) return TimeSpan.Zero;
        high.SendText(Texts.PvpExpired, low.Name);
        low.SendText(Texts.PvpExpired, high.Name);
        return TimeSpan.Zero;
    }

    private TimeSpan Expire(Duel duel)
    {
        lock (_lock)
        {
            if (!_duels.TryGetValue((duel.High, duel.Low), out var current) || current != duel)
            {
                return TimeSpan.Zero; // already ended (leave)
            }

            var left = Expiry - _time.GetElapsedTime(duel.LastFight);
            if (left > TimeSpan.Zero) return left;
            _duels.Remove((duel.High, duel.Low));
        }

        Broadcast(duel, Ended);
        return TimeSpan.Zero;
    }

    /// <summary>
    /// Like the original's duel packet: every player in the game sees the duel state (name colours, attack keys). A leaving
    /// player is already out of the world's list, so it is passed in for its VID.
    /// </summary>
    private static readonly (byte Mode, bool HighIsSrc) Ended = (MODE_NONE, true);

    /// <summary>
    /// <paramref name="state"/> was read under the lock (<see cref="Duel.State"/>): High and Low never change, the
    /// rest of the duel may change on another thread while this sends.
    /// </summary>
    private void Broadcast(Duel duel, (byte Mode, bool HighIsSrc) state, IPlayerEntity? leaving = null)
    {
        var high = leaving?.Player.Id == duel.High ? leaving : _world.GetPlayerByPid(duel.High);
        var low = leaving?.Player.Id == duel.Low ? leaving : _world.GetPlayerByPid(duel.Low);
        if (high is null || low is null) return;

        var (src, dst) = state.HighIsSrc ? (high, low) : (low, high);
        var packet = new Pvp { VidSrc = src.Vid, VidDst = dst.Vid, Mode = state.Mode };
        foreach (var player in _world.GetPlayers())
        {
            player.Connection.Send(packet);
        }
    }
}

using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Core.Event;
using Pallasite.Game.Extensions;
using Pallasite.Game.Matches;
using Pallasite.Game.Quest;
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

    /// <summary>
    /// A challenge nobody answers lapses after this long (the classic game's one clock of 10 minutes). One waiting challenge for each pair,
    /// so a long wait does not become spam; a challenge that was only sent is never a duel
    /// </summary>
    public static readonly TimeSpan ChallengeExpiry = TimeSpan.FromMinutes(10);

    /// <summary>A player sends a new challenge at most this often, to anybody (ten a second would bury the chat)</summary>
    public static readonly TimeSpan AskerWait = TimeSpan.FromSeconds(5);

    /// <summary>The same player cannot challenge the same other again for this long (a refused or lapsed challenge is not asked again at once)</summary>
    public static readonly TimeSpan PairWait = TimeSpan.FromSeconds(30);

    /// <summary>Challenges one player can have waiting for an answer at once</summary>
    public const int MaxWaiting = 3;

    /// <summary>Challenges waiting for the answer of one player: a few, so nobody is buried under them</summary>
    public const int MaxWaitingFor = 5;

    // the original's PvP modes, by number
    internal const byte MODE_NONE = 0;
    internal const byte MODE_AGREE = 1;
    internal const byte MODE_FIGHT = 2;
    internal const byte MODE_REVENGE = 3;

    private sealed class Duel(uint high, uint low, uint asker)
    {
        public readonly uint High = high;
        public readonly uint Low = low;
        public readonly uint Asker = asker;

        /// <summary>It was a fight once: the onlookers saw its name colours, so they hear how it goes on and ends</summary>
        public bool WasFight;

        /// <summary>The 10 minutes expiry is scheduled once, when the first fight begins</summary>
        public bool ExpiryScheduled;
        public bool HighAgrees;
        public bool LowAgrees;
        public bool Revenge;

        /// <summary>The record of a fight that waits for revenge, which this challenge of the winner replaced: it comes back if the challenge ends without a fight</summary>
        public Duel? Replaced;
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
            if (IsFight) Replaced = null; // a new fight: the older record is over for good
        }
    }

    private readonly IWorld _world;
    private readonly EventSystem _events;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly Dictionary<(uint High, uint Low), Duel> _duels = new();
    private readonly Dictionary<uint, long> _lastAsk = new(); // by asker pid, when it last sent a challenge
    private readonly Dictionary<(uint Asker, uint Target), long> _lastPair = new();
    private readonly Dictionary<uint, IPlayerEntity> _blocked = []; // pid -> the session that holds the block; Forget of an older session leaves a newer one
    private readonly Dictionary<uint, long> _lastBlockChange = [];
    public static readonly TimeSpan BlockPace = TimeSpan.FromSeconds(2);

    private readonly GuildWars.IGuildWarRules? _wars;
    private readonly Matches.IMatches? _matches;

    private readonly PvpOptions? _modes; // null when the modes are off

    public PvpManager(IWorld world, EventSystem events, TimeProvider time, GuildWars.IGuildWarRules? wars = null,
        Matches.IMatches? matches = null, Microsoft.Extensions.Options.IOptions<GameOptions>? options = null)
    {
        _modes = options?.Value.Pvp is { Modes: true } pvp ? pvp : null;
        _matches = matches;
        _world = world;
        _events = events;
        _time = time;
        _wars = wars;
    }

    /// <summary>In a match (any state): no duel, war point, murder or alignment comes of a death there</summary>
    public bool InMatch(IPlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return _matches?.Of(player.Player.Id) is not null;
    }

    /// <summary>From the waiting to the end of the round of a match: what is refused there (restarts, items from the bag) is refused only then</summary>
    public bool InRound(IPlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return _matches?.Of(player.Player.Id) is { State: MatchState.Waiting or MatchState.Countdown or MatchState.Round };
    }

    /// <summary>Null if neither is in a match; else whether they are on one team of one</summary>
    public bool? Teammates(IPlayerEntity a, IPlayerEntity b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return Matches.MatchRules.Teammates(_matches, a, b);
    }

    /// <summary>A kill in a guild war (a duel death is no war kill): the killer's guild scores. <c>true</c> if it was one.</summary>
    public bool WarKill(IPlayerEntity killer, IPlayerEntity victim) => _wars?.Killed(killer, victim) == true;

    /// <summary>The restart of a war death: the war's rule (<see cref="GuildWars.IGuildWarRules.Restart"/>)</summary>
    public World.RestartRule WarRestart(World.RestartRule rule) => _wars?.Restart(rule) ?? rule;

    /// <summary>Their guilds fight a running war with each other</summary>
    public bool InWar(IPlayerEntity player) => _wars?.InWar(player) == true;

    internal GuildWars.IGuildWarRules? Wars => _wars;

    public bool AtWar(IPlayerEntity a, IPlayerEntity b) => _wars?.AreEnemies(a, b) == true;

    private static (uint High, uint Low) Key(uint a, uint b) => (Math.Max(a, b), Math.Min(a, b));

    /// <summary>/pvp: asks for a duel, or accepts the one the other player asked for (or takes revenge)</summary>
    public void Request(IPlayerEntity from, IPlayerEntity to, string? typed = null)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(to);
        typed ??= to.Name;
        uint fromPid = from.Player.Id, toPid = to.Player.Id;
        if (fromPid == toPid || from.Dead || to.Dead) return;

        // Asking and answering both need the other in view: the original lets anybody in the game be challenged
        if (!InReach(from, to))
        {
            Deny(from, typed, DuelReason.TooFar, Texts.Duels.TooFar, typed);
            return;
        }

        // Asking and answering are the same call: a duel that nobody can strike in is refused on either side, not left to start
        if (from.PositionIsAttr(EMapAttributes.NON_PVP) || to.PositionIsAttr(EMapAttributes.NON_PVP))
        {
            Deny(from, typed, DuelReason.SafeZone, Texts.Duels.SafeZone);
            return;
        }

        bool started, scheduleExpiry = false;
        Duel duel;
        (byte, bool) state;
        lock (_lock)
        {
            _duels.TryGetValue(Key(fromPid, toPid), out var existing);
            Duel? replaced = null;
            if (existing is { IsFight: false, Revenge: true } && existing.Agrees(fromPid))
            {
                replaced = existing;
                // The winner of a duel asks again: the record of the fight only waits for the loser's revenge, so this is a new challenge,
                // with a record of its own (it replaces the old one only once every question of any other challenge is passed; the old one's
                // ten-minute end then finds another record and does nothing)
                existing = null;
            }

            if (existing is not null)
            {
                var wasFight = existing.IsFight;
                var asked = existing.Agrees(fromPid);

                // Joining a party after asking does not get round it: the answer is checked like the challenge
                if (!wasFight && from.Party is not null && from.Party == to.Party)
                {
                    Deny(from, typed, DuelReason.SameParty, Texts.Duels.SameParty, to.Name);
                    return;
                }

                existing.Agree(fromPid);
                if (wasFight) return;
                if (!existing.IsFight)
                {
                    if (asked) Deny(from, typed, DuelReason.AlreadyAsked, Texts.Duels.AlreadyAsked, to.Name);
                    return;
                }
                else
                {
                    existing.LastFight = _time.GetTimestamp();
                    existing.WasFight = true;
                    duel = existing;
                    started = true;
                    scheduleExpiry = !existing.ExpiryScheduled;
                    existing.ExpiryScheduled = true;
                }
            }
            else
            {
                // The original starts such a duel and then lets neither hit the other (a party never fights itself)
                if (from.Party is not null && from.Party == to.Party)
                {
                    Deny(from, typed, DuelReason.SameParty, Texts.Duels.SameParty, to.Name);
                    return;
                }

                if (_blocked.ContainsKey(toPid))
                {
                    Deny(from, typed, DuelReason.TakesNoDuels, Texts.Duels.Blocked, to.Name);
                    return;
                }

                var now = _time.GetTimestamp();
                if (Waiting(fromPid) >= MaxWaiting)
                {
                    Deny(from, typed, DuelReason.TooMany, Texts.Duels.TooMany, MaxWaiting);
                    return;
                }

                if (WaitingFor(toPid) >= MaxWaitingFor)
                {
                    Deny(from, typed, DuelReason.TooMany, Texts.Duels.TargetFull, to.Name, MaxWaitingFor);
                    return;
                }

                if (_lastAsk.TryGetValue(fromPid, out var lastAsk) && _time.GetElapsedTime(lastAsk, now) < AskerWait)
                {
                    Deny(from, typed, DuelReason.TooSoon, Texts.Duels.AskerBusy);
                    return;
                }

                if (_lastPair.TryGetValue((fromPid, toPid), out var lastPair) &&
                    _time.GetElapsedTime(lastPair, now) < PairWait)
                {
                    Deny(from, typed, DuelReason.TooSoon, Texts.Duels.TargetBusy, to.Name);
                    return;
                }

                if (_lastPair.Count >= 512) PruneChallenges(now);
                _lastAsk[fromPid] = now;
                _lastPair[(fromPid, toPid)] = now;
                var (high, low) = Key(fromPid, toPid);
                // a new challenge of the winner carries the old fight's name colours (its onlookers hear how it goes on) and the revenge it replaced
                duel = new Duel(high, low, fromPid) { LastFight = now, WasFight = replaced?.WasFight ?? false, Replaced = replaced };
                duel.Agree(fromPid);
                _duels[(high, low)] = duel;
                started = false;
            }

            state = duel.State;
        }

        // A waiting challenge only lapses (10 minutes); the 10 minutes of a duel start with the fight, not with the asking
        if (!started) _events.EnqueueEvent(() => ExpireChallenge(duel), ChallengeExpiry);
        else if (scheduleExpiry) _events.EnqueueEvent(() => Expire(duel), Expiry);

        Broadcast(duel, state);
        if (started)
        {
            // the guild's skills do not reach a duel: what both carry ends now, not at the next look a second later
            (from as Pallasite.Game.World.Entities.PlayerEntity)?.EndGuildEffects();
            (to as Pallasite.Game.World.Entities.PlayerEntity)?.EndGuildEffects();
            Tell(from, Notice.Ended, to, 0, DuelReason.Started, Texts.Duels.Started, to.Name);
            Tell(to, Notice.Ended, from, 0, DuelReason.Started, Texts.Duels.Started, from.Name);
        }
        else
        {
            var seconds = (byte)Math.Min(byte.MaxValue, ChallengeExpiry.TotalSeconds); // the notice has one byte
            Tell(to, Notice.AskedYou, from, seconds, 0, Texts.Duels.Challenged, from.Name, (int)ChallengeExpiry.TotalMinutes);
            Tell(from, Notice.YouAsked, to, seconds, 0, Texts.Duels.ChallengeSent, to.Name);
        }
    }

    /// <summary>
    /// /pvp_refuse: the challenged player turns a waiting challenge down, or the challenger takes it back. A duel
    /// already fought is not ended this way. The other player is told.
    /// </summary>
    public void Refuse(IPlayerEntity from, IPlayerEntity other, Text? toOther = null)
    {
        ArgumentNullException.ThrowIfNull(from);
        ArgumentNullException.ThrowIfNull(other);
        Duel duel;
        Duel? restored;
        bool withdrawn;
        lock (_lock)
        {
            // the winner cannot take back the revenge that waits for the loser: only the loser may turn it down
            if (!_duels.TryGetValue(Key(from.Player.Id, other.Player.Id), out var found) || found.IsFight || (found.Revenge && found.Agrees(from.Player.Id)))
            {
                from.SendText(Texts.Duels.NothingToRefuse, other.Name);
                return;
            }

            duel = found;
            withdrawn = duel.Agrees(from.Player.Id);
            restored = EndWaiting(duel);
        }

        AfterWaiting(duel, restored);
        Tell(from, Notice.Ended, other, 0, withdrawn ? DuelReason.WithdrawnByYou : DuelReason.RefusedByYou, withdrawn ? Texts.Duels.WithdrawnYou : Texts.Duels.RefusedYou, other.Name);
        Tell(other, Notice.Ended, from, 0, withdrawn ? DuelReason.WithdrawnByOther : DuelReason.RefusedByOther, withdrawn ? Texts.Duels.Withdrawn : toOther ?? Texts.Duels.Refused, from.Name);
    }

    /// <summary>
    /// Tells one player what happened to a challenge: the <see cref="Notice"/> (B2-37) to a client that asked for notices, the chat line to the others.
    /// The level goes only with <see cref="Notice.AskedYou"/> (the row of the one challenged); in the others it is 0, unknown.
    /// </summary>
    private static void Tell(IPlayerEntity to, byte duelEvent, IPlayerEntity? other, byte seconds, byte reason, Text chat, params object?[] args)
    {
        if (to.NoticesAsked)
        {
            // the player's vid, class and level go only while he is in reach; his name is already known to the one told (it came with the challenge)
            if (other is not null && !InReach(to, other))
            {
                to.SendNotice(Notice.Duel(duelEvent, 0, other.Name, 0, 0, seconds, reason));
                return;
            }

            var level = duelEvent == Notice.AskedYou && other is not null ? (ushort)Math.Clamp(other.GetPoint(EPoint.LEVEL), 0, ushort.MaxValue) : (ushort)0;
            to.SendNotice(Notice.Duel(duelEvent, other?.Vid ?? 0, other?.Name ?? "", level, other is null ? (byte)0 : (byte)other.Player.PlayerClass, seconds, reason));
            return;
        }

        to.SendText(chat, args);
    }

    /// <summary>The player named in a duel command is not in the game</summary>
    internal static void NotFound(IPlayerEntity from, string typed) => Deny(from, typed, DuelReason.NotFound, Texts.Duels.NotFound);

    /// <summary>A denial: the reason and the name as it was typed, nothing of the player it names (he may be out of reach, or not there)</summary>
    private static void Deny(IPlayerEntity to, string? typed, byte reason, Text chat, params object?[] args)
    {
        if (to.NoticesAsked) to.SendNotice(Notice.Duel(Notice.Denied, 0, typed ?? "", 0, 0, 0, reason));
        else to.SendText(chat, args);
    }

    /// <summary>Tells a client that asked for notices whether it takes duels (<see cref="Notice.BlockState"/>); the chat line to the others when <paramref name="line"/> is true</summary>
    internal void TellBlock(IPlayerEntity player, bool line)
    {
        var blocked = IsBlocked(player.Player.Id);
        if (player.NoticesAsked)
        {
            player.SendNotice(Notice.Duel(Notice.BlockState, 0, "", 0, 0, 0, blocked ? DuelReason.BlockOn : DuelReason.BlockOff));
        }
        else if (line)
        {
            player.SendText(blocked ? Texts.Duels.BlockOn : Texts.Duels.BlockOff);
        }
    }

    /// <summary>Same map and inside the view distance, the range in which players see each other</summary>
    private static bool InReach(IPlayerEntity a, IPlayerEntity b) =>
        a.Map is not null && a.Map == b.Map && a.DistanceTo(b) <= Entity.VIEW_DISTANCE;

    private void PruneChallenges(long now)
    {
        foreach (var (pair, at) in _lastPair)
        {
            if (_time.GetElapsedTime(at, now) >= PairWait) _lastPair.Remove(pair);
        }

        foreach (var (pid, at) in _lastAsk)
        {
            if (_time.GetElapsedTime(at, now) >= AskerWait) _lastAsk.Remove(pid);
        }
    }

    /// <summary>Challenges of a player that wait for an answer. Read it under the lock.</summary>
    // ponytail: counts the duels in the table (a few hundred at most); keep a counter if that ever shows in a profile
    private int Waiting(uint asker)
    {
        var waiting = 0;
        foreach (var duel in _duels.Values)
        {
            if (duel.Asker == asker && !duel.IsFight && !duel.Revenge) waiting++;
        }

        return waiting;
    }

    /// <summary>Challenges that wait for the answer of a player (not the ones he sent). Read it under the lock.</summary>
    private int WaitingFor(uint target)
    {
        var waiting = 0;
        foreach (var duel in _duels.Values)
        {
            if (duel.Asker != target && (duel.High == target || duel.Low == target) && !duel.IsFight && !duel.Revenge) waiting++;
        }

        return waiting;
    }

    /// <summary>/pvp_block: the player takes no new duels (or takes them again). The ones already waiting are left to lapse.</summary>
    public bool SetBlocked(IPlayerEntity player, bool? blocked = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        bool now;
        lock (_lock)
        {
            var was = _blocked.ContainsKey(player.Player.Id);
            now = blocked ?? !was;
            if (now == was) // nothing changes: nothing is written, but the block is this session's from here on (it came over a warp)
            {
                if (now) _blocked[player.Player.Id] = player;
                return now;
            }

            var stamp = _time.GetTimestamp();
            if (_lastBlockChange.TryGetValue(player.Player.Id, out var last) && _time.GetElapsedTime(last, stamp) < BlockPace) return was; // the pace of commands
            _lastBlockChange[player.Player.Id] = stamp;
            if (now) _blocked[player.Player.Id] = player;
            else _blocked.Remove(player.Player.Id);
        }

        if (now) RefuseWaiting(player); // the ones waiting for him are turned down, so none lapses later into a duel he blocked
        // kept with the character, as a row of the quest states under an id no quest has (no I/O: the write-behind queue)
        (player as PlayerEntity)?.SaveQuestState(new Pallasite.API.Core.Models.QuestStateData(BlockRow, "", now ? [new(BlockFlag, 1)] : []));
        return now;
    }

    /// <summary>Every challenge that waits for the answer of <paramref name="player"/> is turned down, and its sender told</summary>
    private void RefuseWaiting(IPlayerEntity player)
    {
        List<uint>? askers = null;
        lock (_lock)
        {
            foreach (var duel in _duels.Values)
            {
                if (duel.Asker != player.Player.Id && (duel.High == player.Player.Id || duel.Low == player.Player.Id) && !duel.IsFight && !duel.Revenge)
                {
                    (askers ??= []).Add(duel.Asker);
                }
            }
        }

        if (askers is null) return;
        foreach (var pid in askers)
        {
            if (_world.GetPlayerByPid(pid) is { } asker) Refuse(player, asker, Texts.Duels.BlockedNow);
        }
    }

    /// <summary>The row of the block in the quest states of the character, and its flag</summary>
    internal const string BlockRow = "_duel_block", BlockFlag = "blocked";

    /// <summary>Login: the character had blocked duels at his last session (the saved row says so); nothing is written</summary>
    internal void LoadBlocked(IPlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        lock (_lock) _blocked[player.Player.Id] = player;
    }

    /// <summary>
    /// Whether one player may hit another: the one place that decides it, for hits, area skills, damage over time and
    /// knockbacks. A match decides alone; a guild at war with the victim's guild always; then the PvP modes
    /// (<see cref="Judge"/>), or with them off another empire; otherwise only a duel being fought, even for two
    /// who joined one party after it began. Each hit of a duel keeps it alive. It marks nobody.
    /// No allocation; the duel lock only when the answer depends on a duel
    /// </summary>
    public bool CanAttack(IPlayerEntity attacker, IPlayerEntity victim) => CanAttack(attacker, victim, out _);

    /// <summary>
    /// <see cref="CanAttack(IPlayerEntity, IPlayerEntity)"/>, and from the same look whether the hit marks the attacker: <paramref name="marks"/> is true
    /// when the hit is allowed by the attacker's mode (not by a match, a war, another kingdom, a marked victim or a duel) and so marks the attacker
    /// </summary>
    public bool CanAttack(IPlayerEntity attacker, IPlayerEntity victim, out bool marks)
    {
        ArgumentNullException.ThrowIfNull(attacker);
        ArgumentNullException.ThrowIfNull(victim);
        marks = false;
        if (attacker == victim) return false;
        if (attacker is World.Entities.PlayerEntity { Map: World.Map { ForWedding: true } or World.Map { ForQuiz: true } }) return false; // nobody is hurt at a wedding or a quiz
        // on the war grounds only other kingdoms, on the Holy Land once it may be fought on, and nobody who just stood up
        if (attacker is World.Entities.PlayerEntity striker && victim is World.Entities.PlayerEntity struck && (striker.InWar || struck.InWar))
        {
            return striker.Map is World.Map { Rules: KingdomWar.HolyLandRules { Fighting: true } } ground && struck.Map == ground &&
                attacker.Empire != victim.Empire && !struck.ReviveProtected && !striker.HitsNothing && !struck.HitsNothing;
        }

        if (Matches.MatchRules.MayHit(_matches, attacker, victim) is { } inMatch) return inMatch; // a match decides first, and its answer is final
        if (_wars?.AreEnemies(attacker, victim) == true) return true; // a running war between their guilds: any empire, party or duel state
        if (_modes is { } modes)
        {
            var verdict = Judge(attacker, victim, modes);
            if (verdict != Verdict.No)
            {
                marks = verdict == Verdict.Marks && attacker.Empire == victim.Empire;
                return true;
            }
        }
        else if (attacker.Empire != victim.Empire) return true;

        if (_duels.Count == 0) return false; // no duel at all, the usual answer, without the lock: one that begins meanwhile counts from the next hit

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

    private enum Verdict : byte
    {
        No, // only a duel
        Yes,
        Marks, // yes, and the hit marks the attacker
    }

    /// <summary>
    /// The modes of docs/design/combat/pvp-modes.md, after the match and the war: a protected player on a map of its own
    /// kingdom (either of the two), then another kingdom, one party, a marked victim, and last the attacker's mode.
    /// Two kingdoms are settled by the two modes: only a protected one asks where he is
    /// </summary>
    private static Verdict Judge(IPlayerEntity attacker, IPlayerEntity victim, PvpOptions modes)
    {
        var mode = attacker.PvpMode;
        if (ProtectedAtHome(attacker, mode, modes) || ProtectedAtHome(victim, victim.PvpMode, modes)) return Verdict.No;
        if (attacker.Empire != victim.Empire) return Verdict.Yes;
        if (victim.Party is not null && victim.Party == attacker.Party) return Verdict.No;
        if (victim.Marked) return Verdict.Yes;

        bool good = SeenAlignment(attacker) >= 0, victimGood = SeenAlignment(victim) >= 0;
        switch (mode)
        {
            case EPvpMode.HOSTILE:
                if (SameGuild(attacker, victim)) return Verdict.No;
                if (!good && victimGood) return Verdict.Marks;
                return good && !victimGood ? Verdict.Yes : Verdict.No;
            case EPvpMode.GUILD when SameGuild(attacker, victim):
                return Verdict.No;
            case EPvpMode.GUILD:
            case EPvpMode.FREE:
                return good && !victimGood ? Verdict.Yes : Verdict.Marks; // the good hunting the bad is not marked
            default:
                return Verdict.No;
        }
    }

    /// <summary>The rank as the others see it: what decides who may hit whom</summary>
    internal static int SeenAlignment(IPlayerEntity player) => player.RankHidden ? 0 : player.Alignment;

    private static bool ProtectedAtHome(IPlayerEntity player, EPvpMode mode, PvpOptions modes) =>
        mode == EPvpMode.PROTECTED && (player is PlayerEntity entity
            ? entity.AtHome // looked up once for each map
            : player.Map is { } map && modes.HomeMaps.TryGetValue(map.Name, out var home) && home == player.Empire);

    private static bool SameGuild(IPlayerEntity a, IPlayerEntity b) =>
        a.Player.GuildId is { } guild && guild == b.Player.GuildId;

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
        (killer as PlayerEntity)?.RaiseQuestEvent(new(QuestEventKind.DuelEnd, Other: victim, Won: true));
        (victim as PlayerEntity)?.RaiseQuestEvent(new(QuestEventKind.DuelEnd, Other: killer));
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
        foreach (var duel in ended)
        {
            Broadcast(duel, Ended, leaving: player);
            // a challenge that waited for an answer ends without a word from the one who is gone: the other is told
            if (!duel.IsFight && _world.GetPlayerByPid(duel.High == pid ? duel.Low : duel.High) is { } stays)
            {
                Tell(stays, Notice.Ended, player, 0, DuelReason.WithdrawnByOther, Texts.Duels.Left, player.Name);
            }
        }
    }

    /// <summary>
    /// The session of the player ended (logout, quit, lost connection): the block is forgotten, so the set does not keep the id of every
    /// player who ever blocked duels. Not called at a warp: the player is still playing, and gets the duels back only by asking.
    /// </summary>
    public void Forget(IPlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        lock (_lock)
        {
            // only the session that holds the block drops it: a login that came before this logout finished keeps its own
            if (_blocked.TryGetValue(player.Player.Id, out var held) && ReferenceEquals(held, player)) _blocked.Remove(player.Player.Id);
            _lastBlockChange.Remove(player.Player.Id);
        }
    }

    internal bool IsBlocked(uint pid)
    {
        lock (_lock) return _blocked.ContainsKey(pid);
    }

    /// <summary>
    /// A client forgets the pair with the entity: whoever is shown again in the round of a match gets the fight on again with each opponent,
    /// he and the opponent
    /// </summary>
    internal void ShowMatchAgain(IPlayerEntity player)
    {
        if (_matches?.Of(player.Player.Id) is not { State: MatchState.Round } match) return;
        var team = match.TeamOf(player.Player.Id);
        if (team < 0) return;
        foreach (var id in match.Teams[1 - team])
        {
            if (match.Left.Contains(id) || _world.GetPlayerByPid(id) is not { } other) continue;
            var packet = new Pvp { VidSrc = player.Vid, VidDst = other.Vid, Mode = MODE_FIGHT };
            player.Connection.Send(packet);
            other.Connection.Send(packet);
        }
    }

    internal bool IsFight(uint pidA, uint pidB)
    {
        lock (_lock) return _duels.TryGetValue(Key(pidA, pidB), out var duel) && duel.IsFight;
    }

    /// <summary>
    /// A waiting challenge ends (lapsed, refused or taken back), under the lock. When it was the winner's new challenge over a revenge that still has time,
    /// that revenge comes back (the winner cannot take it away by asking and letting it lapse); the record it returns, or null
    /// </summary>
    private Duel? EndWaiting(Duel duel)
    {
        _duels.Remove((duel.High, duel.Low));
        if (duel.Replaced is not { } old || _time.GetElapsedTime(old.LastFight) >= Expiry) return null;
        _duels[(old.High, old.Low)] = old;
        return old;
    }

    /// <summary>The onlookers and the clock after <see cref="EndWaiting"/>: the revenge is told again, with its own end; else the challenge is over</summary>
    private void AfterWaiting(Duel ended, Duel? restored)
    {
        if (restored is null)
        {
            Broadcast(ended, Ended);
            return;
        }

        Broadcast(restored, restored.State);
        _events.EnqueueEvent(() => Expire(restored), Expiry - _time.GetElapsedTime(restored.LastFight));
    }

    /// <summary>A challenge nobody answered lapses; a duel being fought, or waiting for revenge, is the other expiry's</summary>
    private TimeSpan ExpireChallenge(Duel duel)
    {
        Duel? restored;
        lock (_lock)
        {
            if (!_duels.TryGetValue((duel.High, duel.Low), out var current) || current != duel || duel.IsFight ||
                duel.Revenge)
            {
                return TimeSpan.Zero;
            }

            restored = EndWaiting(duel);
        }

        AfterWaiting(duel, restored);
        var (high, low) = (_world.GetPlayerByPid(duel.High), _world.GetPlayerByPid(duel.Low));
        if (high is null || low is null) return TimeSpan.Zero;
        Tell(high, Notice.Ended, low, 0, DuelReason.Expired, Texts.Duels.Expired, low.Name);
        Tell(low, Notice.Ended, high, 0, DuelReason.Expired, Texts.Duels.Expired, high.Name);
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
    /// Like the original's duel packet: every player in the game sees the duel state (name colours, attack keys) once it is a fight;
    /// a waiting challenge goes to the two players only. A leaving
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
        // A challenge nobody has accepted is the two players' business: the client only needs it for the two of them.
        // Once it was a fight, the onlookers have its name colours and must hear how it ends or goes on.
        if (!duel.WasFight)
        {
            high.Connection.Send(packet);
            low.Connection.Send(packet);
            return;
        }

        foreach (var player in _world.GetPlayers())
        {
            player.Connection.Send(packet);
        }
    }
}

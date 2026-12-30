using Pallasite.API.Core.Timekeeping;

#pragma warning disable CA5394 // the DI's Random: SecureRandom (crypto) in production, a fixed one in tests
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;

namespace Pallasite.Game.World.Entities;

/// <summary>
/// What a hit leaves on its victim: poison and fire that hurt every few seconds, a stun that stops it, a slow that
/// makes it walk less. Only the tick changes them (the same rule as the rest of the world's state): the countdown is
/// the tick's own time, so nothing here reads a clock or queues an event.
/// </summary>
public abstract partial class Entity
{
    private struct DamageOverTime
    {
        public int Left;
        public int Amount;
        public TimeSpan Wait;
        public TimeSpan Interval;
        public IEntity? Source; // a monster, or the entity itself
        public uint? Giver; // another player, by his id: asked for at each bite, so a change of map keeps him and a gone entity is not held
        public bool Allowed; // he might hit the victim when he gave it, and not by a duel or a guild war: not asked again while he is on another map
        public bool Refused; // he might not hit the victim when he gave it: it never hurts
    }

    /// <summary>
    /// A bite whose giver is on another map and might hit the victim when he gave it: what has changed since (a mode, a party, a guild, a
    /// protection) does not take the bite back
    /// </summary>
    private protected bool BitingAsGiven { get; private set; }

    /// <summary>What holds of a poison or a fire of <paramref name="giver"/> from the moment he gives it (players only)</summary>
    private protected virtual (bool Allowed, bool Refused) AskAtTheGift(PlayerEntity giver) => default;

    /// <summary>What a victim is immune to (the original's immune flags of its prototype or its points)</summary>
    internal const uint ImmuneStun = 1 << 0, ImmuneSlow = 1 << 1, ImmuneFall = 1 << 2, ImmuneTerror = 1 << 5;

    internal virtual uint ImmuneFlags => 0;

    /// <summary>As the original's immunity: with the flag, 9 times in 10</summary>
    internal bool IsImmune(uint flag) => (ImmuneFlags & flag) != 0 && Random.Next(1, 101) <= 90;

    /// <summary>A monster is poisoned once in its life; a player as often as it is hit</summary>
    internal bool PoisonedBefore { get; private set; }

    private DamageOverTime _poison, _fire, _bleed;
    private int _defenceCut;
    private TimeSpan _defenceCutLeft;
    private ulong _shownFlags;
    private TimeSpan _stunLeft, _slowLeft;
    private int _slowedBy;

    /// <summary>Stunned: no moving, attacking or casting until it ends</summary>
    internal bool IsStunned => _stunLeft > TimeSpan.Zero;

    /// <summary>How long the stun on it has left</summary>
    internal TimeSpan StunLeft => _stunLeft;

    internal bool IsPoisoned => _poison.Left > 0;

    internal bool IsBurning => _fire.Left > 0;

    /// <summary>Bleeding (the Lycan's): bites like poison that can kill a monster, never together with poison, and no natural recovery</summary>
    internal bool IsBleeding => _bleed.Left > 0;

    /// <summary>A monster bleeds once in its life</summary>
    internal bool BledBefore { get; private set; }

    /// <summary>Points of defence cut from it now</summary>
    private protected int DefenceCut => _defenceCut;

    internal bool IsSlowed => _slowLeft > TimeSpan.Zero;

    /// <summary>How long the slow on it has left</summary>
    internal TimeSpan SlowLeft => _slowLeft;

    /// <summary>Any status running: the one flag the many entities with none are asked each tick</summary>
    internal bool StatusActive { get; private set; }

    /// <summary>On the list of the map's entities with a status (kept by <see cref="Map"/>)</summary>
    internal bool StatusListed { get; set; }

    /// <summary>The affect flags the clients draw for what is on it: poison (also the bleeding, which has no mark of its own), fire, stun, slow</summary>
    internal ulong StatusFlags =>
        (_poison.Left > 0 || _bleed.Left > 0 ? (ulong)EAffectFlags.POISON : 0) | (_fire.Left > 0 ? (ulong)EAffectFlags.FIRE : 0) |
        (_stunLeft > TimeSpan.Zero ? (ulong)EAffectFlags.STUN : 0) | (_slowLeft > TimeSpan.Zero ? (ulong)EAffectFlags.SLOW : 0);

    /// <summary>True for a monster: it has no affects, so its status shows as flags told to the ones in view (a player's is an affect)</summary>
    private protected virtual bool ShowsStatusFlags => false;

    /// <summary>The flags that are shown changed (a status began or ended): tell the ones in view</summary>
    private protected virtual void StatusFlagsChanged()
    {
    }

    /// <summary>Tells once per change, nothing when the flags are the same (no allocation then)</summary>
    private void ShowStatus()
    {
        if (!ShowsStatusFlags) return;
        var flags = StatusFlags;
        if (flags == _shownFlags) return;
        _shownFlags = flags;
        if (!Dead) StatusFlagsChanged();
    }

    private void StatusStarted()
    {
        StatusActive = true;
        (Map as Pallasite.Game.World.Map)?.WatchStatus(this);
    }

    private bool HasStatus => _bleed.Left > 0 || _defenceCutLeft > TimeSpan.Zero || _poison.Left > 0 || _fire.Left > 0 || _stunLeft > TimeSpan.Zero ||
                              _slowLeft > TimeSpan.Zero;

    /// <summary>
    /// Starts poison or fire that deals <paramref name="amount"/> to this entity <paramref name="ticks"/> times, a
    /// first one now and then one every <paramref name="interval"/>. False if it already burns or is poisoned: it does
    /// not start over (the original's event of the same kind is left running).
    /// </summary>
    internal bool StartDamageOverTime(EDamageType type, IEntity source, int amount, int ticks, TimeSpan interval)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (type is not (EDamageType.POISON or EDamageType.FIRE)) throw new ArgumentOutOfRangeException(nameof(type));
        if (type == EDamageType.POISON && IsBleeding) return false;
        if (!Start(ref (type == EDamageType.POISON ? ref _poison : ref _fire), source, amount, ticks, interval)) return false;
        if (type == EDamageType.POISON && this is not PlayerEntity) PoisonedBefore = true;
        OnStatusStarted(type, Seconds(ticks, interval));
        ShowStatus();
        return true;
    }

    /// <summary>Starts the bleeding, bites as of poison; false while it bleeds or is poisoned</summary>
    internal bool StartBleeding(IEntity source, int amount, int ticks, TimeSpan interval)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (IsPoisoned || !Start(ref _bleed, source, amount, ticks, interval)) return false;
        if (this is not PlayerEntity) BledBefore = true;
        OnStatusStarted(EDamageType.POISON, Seconds(ticks, interval), bleed: true);
        ShowStatus();
        return true;
    }

    /// <summary>Takes points of defence off for a time; a new cut replaces the one before</summary>
    internal void CutDefence(int points, TimeSpan time)
    {
        if (Dead) return;
        (_defenceCut, _defenceCutLeft) = (points, time);
        StatusStarted();
    }

    private static int Seconds(int ticks, TimeSpan interval) => (int)Math.Ceiling((ticks - 1) * interval.TotalSeconds) + 1;

    private bool Start(ref DamageOverTime dot, IEntity source, int amount, int ticks, TimeSpan interval)
    {
        if (dot.Left > 0 || ticks <= 0 || Dead) return false;

        StatusStarted();
        var giver = source is PlayerEntity player && player != this ? player.Player.Id : (uint?)null;
        dot = new DamageOverTime { Left = ticks, Amount = amount, Wait = TimeSpan.Zero, Interval = interval, Source = giver is null ? source : null, Giver = giver };
        if (giver is not null) (dot.Allowed, dot.Refused) = AskAtTheGift((PlayerEntity)source);
        return true;
    }

    /// <summary>
    /// Stuns for <paramref name="duration"/>; a longer stun already on is kept. A monster's stun on a player (<paramref name="by"/>) is followed by a
    /// rest in which no monster stuns him again, so a pack cannot hold him (our choice)
    /// </summary>
    internal void StartStun(TimeSpan duration, IEntity? by = null)
    {
        var rester = by is MonsterEntity ? this as PlayerEntity : null;
        if (duration <= _stunLeft || Dead || rester is { RestsFromMonsterStuns: true }) return;
        duration = StunAllowed(duration);
        if (duration <= _stunLeft) return; // refused (nothing) or cut to less than what is already on: not counted
        StunBegun();
        StatusStarted();
        _stunLeft = duration;
        rester?.RestFromMonsterStuns(duration, TimeSpan.FromSeconds(((MonsterEntity)by!).StunRestSeconds));
        Stop();
        OnStatusStarted(null, (int)Math.Ceiling(duration.TotalSeconds), stun: true);
        ShowStatus();
    }

    /// <summary>What a stun lasts for this entity: its own length; a player in an arena match has the diminishing returns (see <c>PlayerEntity</c>), zero is no stun</summary>
    private protected virtual TimeSpan StunAllowed(TimeSpan duration) => duration;

    /// <summary>A stun really begins now (after the checks): where a player's count in a match goes up</summary>
    private protected virtual void StunBegun()
    {
    }

    /// <summary>What a slow lasts for this entity: its own length; a player in an arena match has the diminishing returns (see <c>PlayerEntity</c>), zero is no slow</summary>
    private protected virtual TimeSpan SlowAllowed(TimeSpan duration) => duration;

    /// <summary>A slow really begins now (after the checks): where a player's count in a match goes up</summary>
    private protected virtual void SlowBegun()
    {
    }

    /// <summary>Slows by <paramref name="percent"/> points of the movement speed; one slow at a time</summary>
    internal void StartSlow(TimeSpan duration, int percent)
    {
        if (IsSlowed || Dead) return;
        duration = SlowAllowed(duration);
        if (duration <= TimeSpan.Zero) return; // nothing: not counted
        SlowBegun();
        StatusStarted();
        _slowLeft = duration;
        if (SlowsTheSpeed)
        {
            _slowedBy = Math.Min(percent, MovementSpeed - 1);
            MovementSpeed = (byte)(MovementSpeed - _slowedBy);
        }

        OnStatusStarted(null, (int)Math.Ceiling(duration.TotalSeconds), slow: true, slowPercent: percent);
        ShowStatus();
    }

    /// <summary>For the players: the client shows the status as an affect</summary>
    private protected virtual void OnStatusStarted(EDamageType? dot, int seconds, bool stun = false, bool slow = false,
        int slowPercent = 0, bool bleed = false)
    {
    }

    /// <summary>The countdown of the status, once per tick; nothing to do for the many that have none</summary>
    internal void UpdateStatus(TickContext ctx)
    {
        if (Dead)
        {
            ClearStatus();
            return;
        }

        // on a war ground, who has just stood up does not burn on when his protection is over
        if ((IsPoisoned || IsBurning || IsBleeding) && this is PlayerEntity { ReviveProtected: true, InWar: true }) RemoveBadStatus();
        Tick(ref _poison, EDamageType.POISON, ctx.Delta);
        Tick(ref _fire, EDamageType.FIRE, ctx.Delta);
        // on a player it never kills; on a monster it does
        Tick(ref _bleed, EDamageType.POISON, ctx.Delta, kills: this is not PlayerEntity);
        if (_defenceCutLeft > TimeSpan.Zero && (_defenceCutLeft -= ctx.Delta) <= TimeSpan.Zero) _defenceCut = 0;

        if (_stunLeft > TimeSpan.Zero) _stunLeft -= ctx.Delta;
        if (_slowLeft > TimeSpan.Zero && (_slowLeft -= ctx.Delta) <= TimeSpan.Zero) EndSlow();
        StatusActive = HasStatus;
        ShowStatus();
    }

    private void Tick(ref DamageOverTime dot, EDamageType type, TimeSpan delta, bool kills = false)
    {
        if (dot.Left <= 0) return;

        // he is loading another map and is still the giver: the bites wait for him (not on a ground with its own rules)
        if (dot.Giver is { } loading && !OnRuledGround && Map is Pallasite.Game.World.Map { World: Pallasite.Game.World.World world } && world.IsOnTheWay(loading)) return;

        dot.Wait -= delta;
        // a long tick may owe more than one: they all come, in order
        while (dot.Left > 0 && dot.Wait <= TimeSpan.Zero && !Dead)
        {
            var source = GiverOf(in dot);
            // there it hurts a player only while its giver is on the same ground: else it goes out
            if (OnRuledGround && source?.Map != Map)
            {
                dot = default;
                return;
            }

            dot.Wait += dot.Interval;
            dot.Left--;
            if (dot.Left == 0) (dot.Source, dot.Giver) = (null, null);
            // poison never kills: its last blow leaves 1 life (burning does kill)
            var amount = type == EDamageType.POISON && !kills ? (int)Math.Min(dot.Amount, Math.Max(0, Health - 1)) : dot.Amount;
            if (dot.Refused || amount <= 0 && type == EDamageType.POISON) continue;
            BitingAsGiven = dot.Allowed && source is PlayerEntity && source.Map != Map;
            Damage(source, type, amount);
            BitingAsGiven = false;
        }
    }

    /// <summary>A player in a match or an arena, on a ground of the kingdom war, in a guild war's copy, a wedding hall or the quiz</summary>
    private bool OnRuledGround => this is PlayerEntity && Map is Pallasite.Game.World.Map map &&
                                  (map.ForArena || map.ForWar || map.ForGuildWar || map.ForWedding || map.ForQuiz);

    /// <summary>
    /// Who a bite is from: a player wherever he is in the game, a monster while it is on this map; null when he or it is gone
    /// </summary>
    private IEntity? GiverOf(in DamageOverTime dot)
    {
        if (dot.Giver is { } id) return (Map as Pallasite.Game.World.Map)?.World.GetPlayerByPid(id) is PlayerEntity { Map: not null } player ? player : null;
        return dot.Source == this || dot.Source?.Map == Map ? dot.Source : null;
    }

    /// <summary>False for a player: the slow is an affect there, and its points make the speed</summary>
    private protected virtual bool SlowsTheSpeed => true;

    private void EndSlow()
    {
        MovementSpeed = (byte)Math.Min(byte.MaxValue, MovementSpeed + _slowedBy);
        _slowedBy = 0;
        _slowLeft = TimeSpan.Zero;
    }

    /// <summary>The cure: poison, fire, stun and slow go, and the client is told (for a player)</summary>
    /// <summary>Poison, fire, a stun or a slow is on it</summary>
    internal bool HasBadStatus => HasStatus;

    internal void RemoveBadStatus()
    {
        _poison = default;
        _fire = default;
        _bleed = default;
        (_defenceCut, _defenceCutLeft) = (0, TimeSpan.Zero);
        _stunLeft = TimeSpan.Zero;
        if (IsSlowed) EndSlow();
        StatusActive = HasStatus;
        ShowStatus();
        OnBadStatusRemoved();
    }

    /// <summary>The poison ends; a fire, a stun or a slow goes on</summary>
    private protected void ClearPoison()
    {
        _poison = default;
        StatusActive = HasStatus;
        ShowStatus();
    }

    private protected virtual void OnBadStatusRemoved()
    {
    }

    /// <summary>What a dispel does: the buffs of a player go; a monster has none</summary>
    internal virtual void RemoveGoodAffects()
    {
    }

    /// <summary>Nothing is left on a dead entity (a respawned one starts clean)</summary>
    internal void ClearStatus()
    {
        _poison = default;
        _fire = default;
        _bleed = default;
        (_defenceCut, _defenceCutLeft) = (0, TimeSpan.Zero);
        _stunLeft = TimeSpan.Zero;
        if (IsSlowed) EndSlow();
        StatusActive = false;
        _shownFlags = 0; // dead: the ones in view see it go; one that spawns again starts clean
    }
}

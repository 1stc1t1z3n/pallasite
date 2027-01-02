using System.Collections.Immutable;
using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.API.Game.World.AI;
using Pallasite.API.Packets;
using Pallasite.Core.Utils;
using Pallasite.Game.Extensions;
using Pallasite.Game.Services;
using Pallasite.Game.World.AI;

namespace Pallasite.Game.World.Entities;

public sealed partial class MonsterEntity : Entity
{
    private readonly IDropProvider _dropProvider;
    private readonly ILogger _logger;
    private readonly BattleSettings? _battle;
    public override EEntityType Type => EEntityType.MONSTER;
    internal override uint ImmuneFlags => Proto.ImmuneFlag;
    public override bool IsStone => Proto.Type == EEntityType.STONE;
    public override bool IsBoss => Rank >= EMonsterLevel.BOSS;
    public override ERaceFlags? MonsterRace => (ERaceFlags)Proto.RaceFlag;
    public override int GetMobDamageRate() => _battle?.MobDamageRate ?? 100;

    /// <summary>The time between two hits of a monster without a usable attack motion, or with the option off</summary>
    internal static readonly TimeSpan DefaultAttackInterval = TimeSpan.FromSeconds(2);

    /// <summary>The bounds of <see cref="AttackInterval"/>: the realm's monsters go from about 1.0 to 4.2 s</summary>
    internal static readonly TimeSpan MinAttackInterval = TimeSpan.FromSeconds(0.25),
        MaxAttackInterval = TimeSpan.FromSeconds(5);

    private readonly TimeSpan _attackInterval;

    /// <summary>
    /// The attack motion played at the attack speed the spawn packet gives (the client plays it at speed / 100),
    /// kept between <see cref="MinAttackInterval"/> and <see cref="MaxAttackInterval"/> (a bad motion file would hit
    /// every tick, or never); no motion or no speed: <see cref="DefaultAttackInterval"/>
    /// </summary>
    internal static TimeSpan AttackIntervalOf(Animation? attack, short attackSpeed, out bool clamped)
    {
        var speed = LimitPoint(attackSpeed, MONSTER_SPEED_LIMIT);
        clamped = false;
        if (attack is null || speed == 0) return DefaultAttackInterval;
        var seconds = attack.MotionDuration * 100d / speed;
        var bounded = Math.Clamp(seconds, MinAttackInterval.TotalSeconds, MaxAttackInterval.TotalSeconds);
        clamped = bounded != seconds;
        return TimeSpan.FromSeconds(bounded);
    }

    /// <summary>
    /// The time between two of its hits: its attack motion played at its attack speed, as the client plays it
    /// (<see cref="BattleOptions.MobAttackSpeed"/>)
    /// </summary>
    internal TimeSpan AttackInterval =>
        GodSpeed
            ? IntervalOf(_battle?.MobAttackSpeed ?? true, _battle?.MinAttackIntervalMs ?? 0, MONSTER_SPEED_LIMIT,
                // with no floor the pace is the motion's own, which the speed scales
                _attackSpeed > 0 ? _attackInterval * ((double)_attackSpeed / MONSTER_SPEED_LIMIT) : _attackInterval, _motionSeconds)
            : IntervalOf(_battle?.MobAttackSpeed ?? true, _battle?.MinAttackIntervalMs ?? 0, _attackSpeed, _attackInterval, _motionSeconds);

    /// <summary>
    /// The one function of the time between two blows, for the server and for the wiki export: the default with <c>MobAttackSpeed</c> off, the motion's
    /// own pace (<paramref name="motionPace"/>, from <see cref="AttackIntervalOf"/>) with the floor at 0 or no speed, else <see cref="ClassicInterval"/>
    /// </summary>
    internal static TimeSpan IntervalOf(bool mobAttackSpeed, int floorMs, int attackSpeed, TimeSpan motionPace, double motionSeconds)
    {
        if (!mobAttackSpeed) return DefaultAttackInterval;
        if (floorMs <= 0 || attackSpeed == 0) return motionPace;
        return ClassicInterval(floorMs, attackSpeed, motionSeconds);
    }

    private readonly int _attackSpeed;
    private readonly double _motionSeconds;

    /// <summary>
    /// The classic's wait between two blows: the longer of the floor scaled by the attack speed (at 100 or more <c>floor x 100 / speed</c>, under 100
    /// <c>floor x (200 - speed) / 100</c>: 2 s at 100, 1.33 s at 150, 2.8 s at 60) and the length of the attack motion, which the speed does not scale.
    /// Kept between <see cref="MinAttackInterval"/> and <see cref="MaxAttackInterval"/>
    /// </summary>
    internal static TimeSpan ClassicInterval(int floorMs, int attackSpeed, double motionSeconds)
    {
        var floor = attackSpeed >= 100 ? floorMs * 100d / attackSpeed : floorMs * (200d - attackSpeed) / 100;
        var seconds = Math.Max(floor / 1000, motionSeconds);
        return TimeSpan.FromSeconds(Math.Clamp(seconds, MinAttackInterval.TotalSeconds, MaxAttackInterval.TotalSeconds));
    }
    public EMonsterLevel Rank => (EMonsterLevel)Proto.Rank;

    public override IEntity? Target
    {
        get { return (_behaviour as SimpleBehaviour)?.Target; }
        set
        {
            if (_behaviour is SimpleBehaviour sb)
            {
                sb.Target = value;
            }
        }
    }

    public IBehaviour? Behaviour
    {
        get { return _behaviour; }
        set
        {
            _behaviour = value;
            _behaviourInitialized = false;
            Wake();
        }
    }

    public override byte HealthPercentage
    {
        get { return (byte)(Math.Min(Math.Max(Health / (double)MaxHealth, 0), 1) * 100); }
    }

    private long? _maxHealth;

    /// <summary>The life it has when whole: the prototype's, or the one a dungeon grew it to for the party (<see cref="GrowLife"/>)</summary>
    public long MaxHealth => _maxHealth ?? Proto.Hp;

    /// <summary>The percent of <see cref="GrowLife"/>, 0 when it was not grown</summary>
    internal long GrownPercent { get; private set; }

    /// <summary>A dungeon puts it with more life for a bigger party: <paramref name="percent"/> of the prototype's, whole now. The life bar, the regeneration and the share of the damage follow</summary>
    internal void GrowLife(long percent)
    {
        GrownPercent = percent;
        _maxHealth = Math.Max(1, Proto.Hp * percent / 100);
        Health = _maxHealth.Value;
    }

    public MonsterData Proto { get; private set; }

    public MonsterGroup? Group { get; set; }

    /// <summary>The boss of a dungeon that stones and eggs hold up: its run is asked at each blow. Null on every other monster</summary>
    internal Dungeons.DungeonRun? AidedBy { get; set; }

    /// <summary>The clock of a boss with moves or bands (P17), made when its dungeon takes it in</summary>
    internal Dungeons.BossClock? Moves { get; set; }

    /// <summary>Who is told when this monster is hurt and survives (null: nobody)</summary>
    internal IHealthWatch? Watch { get; set; }

    private IBehaviour? _behaviour;
    private bool _behaviourInitialized;
    /// <summary>A wave or a call of a dungeon: it carries nothing, and gives this percent of its experience. Marks on the monster, as the run's own sets are cleared by its death</summary>
    internal bool NoLoot { get; set; }

    /// <summary>Its death is no kill: nothing that counts or rewards a kill hears of it (a false one of a dungeon that goes away when hurt)</summary>
    internal bool NoKill { get; set; }

    /// <summary>The spawn line of a dungeon phase it belongs to, from 1, when that line comes back (0: none)</summary>
    internal int Line { get; set; }

    internal int? HelpPercent { get; set; }

    /// <summary>
    /// A metin stone called it, or a dungeon put it by a clock or a call (a wave, the help of a boss): anyone could make it happen at will. What a
    /// phase puts when it begins (<c>spawn</c>), the boss that ends it included, is not called: a phase with waves ends by kills only, so no boss
    /// ends a phase by coming in a wave, and the kill of the boss of a phase stays one a quest counts
    /// </summary>
    internal bool Called { get; set; }

    /// <summary>The metin that called it (outside a dungeon's copy): half of its experience goes to that stone (<see cref="ExperienceForPlayers"/>)</summary>
    internal MonsterEntity? CalledBy { get; set; }

    /// <summary>What called monsters gave this stone: part of its experience, shared out when it breaks and gone when it does not</summary>
    private long _extraExperience;

    /// <summary>
    /// The experience a kill of this monster gives the players. A monster called by a metin that stands, outside a dungeon's copy, gives them
    /// half of it (cut down); the other half is added to the stone's own experience, which the usual rules share out when it breaks.
    /// A stone with no experience of its own gets nothing and the monster gives all. Once per kill.
    /// </summary>
    internal int ExperienceForPlayers()
    {
        var experience = (int)Math.Min(int.MaxValue, GetPoint(EPoint.EXPERIENCE));
        if (CalledBy is not { Dead: false, IsStone: true } stone || stone.Map is not Map { IsCopy: false } || stone.Proto.Experience == 0) return experience;
        stone._extraExperience += experience - experience / 2;
        return experience / 2;
    }

    /// <summary>Called by a stone, a boss or a wave, or gives no loot: a kill of it is not one that a quest counts for a reward (anyone can make it happen at will)</summary>
    internal bool CalledOrEmpty => Called || NoLoot || (_map is Map { Rules: { } rules } && rules.NoDrops(this));

    private ServerTimestamp? _diedAt;
    private ServerTimestamp _asleepUntil; // default: awake
    private readonly IMap _map;
    private readonly IMonsterManager _monsters;
    private readonly IServiceProvider _serviceProvider;
    private readonly IWorld _world;

    /// <summary>The map this monster was made for: it spawns there, whatever map the grid has at its coordinates (a copy has the same ones)</summary>
    internal IMap HomeMap => _map;
    private DamageTable _damagers; // who hurt it and how much (BAL-05): the experience and the drops follow it
    private readonly INpcTranslationManager? _npcTranslations;

    /// <summary>The skill this monster uses (docs/design/monsters/monster-skills.md), or null: the option is off, it is not in our table or its slot has none</summary>
    internal Pallasite.Game.Skills.MonsterSkillCaster? Skills
    {
        get;
        set
        {
            field = value;
            SettleSpecial();
        }
    }

    /// <summary>States, skills or a summon number. Settled when it is made: nearly every monster has none, and its behaviour asks nothing more</summary>
    internal bool FightsSpecially { get; private set; }

    internal void SettleSpecial() => FightsSpecially = _hasStates || Skills is not null || Proto.SummonId != 0;

    // ---- regeneration out of combat (docs/design/monsters/monster-regeneration.md)
    private readonly bool _regen, _regenStones;
    private readonly bool _nothingWithoutExperience;
    private readonly int _regenIdleSeconds;
    private bool _fought; // hit, or hit someone, since the map last looked at it
    private ServerTimestamp _quietSince;
    private ServerTimestamp? _lastRegen;

    /// <summary>The player whose campfire this NPC is (fishing): it cannot be hit or aimed at, and a stack of fish given to it is grilled</summary>
    internal PlayerEntity? CampfireOf { get; init; }

    /// <summary>In the map's list of hurt monsters (<see cref="RegenTick"/>)</summary>
    internal bool HurtListed { get; set; }

    public MonsterEntity(IMonsterManager monsterManager, IDropProvider dropProvider,
        IAnimationManager animationManager,
        IServiceProvider serviceProvider,
        IMap map, ILogger logger, uint id, int x, int y, float rotation = 0)
#pragma warning disable CA1062 // validate parameters - impossible here
        : base(animationManager, map.World.GenerateVid())
#pragma warning restore CA1062
    {
        ArgumentNullException.ThrowIfNull(monsterManager);
        ArgumentNullException.ThrowIfNull(animationManager);
        Random = serviceProvider.GetService<Random>() ?? SecureRandom.Instance;
        if (serviceProvider.GetService<Microsoft.Extensions.Options.IOptions<GameOptions>>()?.Value.Battle is { MonsterRegen: true } battle)
        {
            (_regen, _regenStones, _regenIdleSeconds) = (true, battle.MonsterRegenStones, Math.Max(1, battle.MonsterRegenIdleSeconds));
        }

        _nothingWithoutExperience = serviceProvider.GetService<Microsoft.Extensions.Options.IOptions<GameOptions>>()?.Value.Drops.NothingWithoutExperience ?? false;
        _battle = serviceProvider.GetService<BattleSettings>();
        _effects = serviceProvider.GetService<Microsoft.Extensions.Options.IOptions<GameOptions>>()?.Value ?? DefaultEffects;
        Proto = monsterManager.GetMonster(id)
                ?? throw new InvalidOperationException(
                    $"Could not find mob proto for ID {id}. Cannot create mob entity");
        (_monsters, _serviceProvider, _world) = (monsterManager, serviceProvider, map.World);
        (_hasStates, _hasDeathBlow) = StatesOf(Proto);
        _map = map;
        _dropProvider = dropProvider;
        _logger = logger;
        PositionX = x;
        PositionY = y;
        Rotation = rotation;

        MovementSpeed = LimitPoint(Proto.MoveSpeed, MONSTER_SPEED_LIMIT);
        _attackSpeed = LimitPoint(Proto.AttackSpeed, MONSTER_SPEED_LIMIT);
        var motion = animationManager.GetAnimation(id, AnimationType.ATTACK, AnimationSubType.GENERAL);
        _motionSeconds = motion?.MotionDuration ?? 0;
        _attackInterval = AttackIntervalOf(motion, Proto.AttackSpeed, out _);

        Health = Proto.Hp;
        EntityClass = id;
        Skills = BuildSkills(serviceProvider, id);

        if (Proto.Type == (byte)EEntityType.MONSTER)
        {
            // it's a monster
            _behaviour = new SimpleBehaviour(monsterManager, Random,
                serviceProvider.GetService<Microsoft.Extensions.Options.IOptions<GameOptions>>()?.Value.Battle.Aggro);
        }
        else if (Proto.Type == EEntityType.NPC)
        {
            _npcTranslations = serviceProvider.GetRequiredService<INpcTranslationManager>();
        }
        else if (Proto.Type == EEntityType.STONE)
        {
            // the map's own provider: the one given may be the scope of a staff command (/m), closed by the time the stone calls its monsters
            _behaviour = ActivatorUtilities.CreateInstance<StoneBehaviour>((map as Map)?.Services ?? serviceProvider);
        }
    }

    /// <summary>S2-02: asleep, until something happens to it or its next random step is due</summary>
    internal bool Asleep => _asleepUntil != default;

    /// <summary>
    /// Whatever gives <see cref="Update"/> something to do before the next random step calls this: a new target, a hit,
    /// a move, the death
    /// </summary>
    internal void Wake()
    {
        if (Asleep) (_asleepUntil, MayRest) = (default, false); // a fight finds them so on every tick, and writes nothing
        NeedTick();
    }

    /// <summary>When it wakes by itself (<see cref="Asleep"/>)</summary>
    internal ServerTimestamp AsleepUntil => _asleepUntil;

    /// <summary>When the map has it down to wake; default: it has not</summary>
    internal ServerTimestamp ListedToWake { get; set; }

    /// <summary>Asleep, or with nothing it does by itself once it stands there: a person, a portal, a metin (it only answers to hits)</summary>
    internal override bool AtRest => (Asleep || (_behaviourInitialized && _behaviour is null or StoneBehaviour)) &&
                                     !PositionChanged && !Dead && State == EEntityState.IDLE;

    /// <summary>Asleep, and all it would wake for is a random step round its place: with no player on the map nobody misses it</summary>
    internal bool OnlyWanders => Asleep && _behaviour is SimpleBehaviour { InsideLeash: true };

    /// <summary>A player is on the map again: a random step that came due meanwhile comes at a moment of its own, not at once with all the others</summary>
    internal void WanderAgain(TickContext ctx)
    {
        if (Asleep && _asleepUntil <= ctx.Timestamp && _behaviour is SimpleBehaviour ai) _asleepUntil = ai.WanderAgain(ctx);
    }

    public override void Update(TickContext ctx)
    {

        // most monsters of a map: standing idle, nobody to fight. All they do is wait for their next random step
        if (Asleep)
        {
            if (ctx.Timestamp < _asleepUntil) return;
            Wake();
        }

        if (Map is null) return;
        if (Dead)
        {
            if (!_diedAt.HasValue)
            {
                _diedAt = ctx.Timestamp;
            }
            else if (_lie > TimeSpan.Zero && ctx.ElapsedSince(_diedAt.Value) >= _lie && TryBeRevived())
            {
                return;
            }
            else if (ctx.ElapsedSince(_diedAt.Value) >= TimeSpan.FromSeconds(5))
            {
                Map.DespawnEntity(this);
            }
        }

        if (!_behaviourInitialized)
        {
            _behaviour?.Init(this);
            _behaviourInitialized = true;
            MayRest = _behaviour is null or StoneBehaviour;
        }

        Skills?.Tick(ctx);

        if (!Dead && !IsStunned)
        {
            _behaviour?.Update(ctx);
        }

        if (State == EEntityState.MOVING) base.Update(ctx); // all it does is walk; the context is copied for every call

        // one with a target never sleeps: a fight does not ask, on every tick, when it may
        if (_behaviour is SimpleBehaviour { Target: null } ai && !Dead && State == EEntityState.IDLE)
        {
            // not with a cast in its warning: the blow would wait for the next step, and fall on whoever is there by then
            _asleepUntil = Skills is { Casting: true } ? default : ai.SleepUntil(ctx) ?? default;
            MayRest = Asleep;
        }
    }

    public override void Goto(int x, int y, ServerTimestamp startAt)
    {
        Rotation = (float)MathUtils.Rotation(x - PositionX, y - PositionY);

        Wake();
        base.Goto(x, y, startAt);
        if (NearbyEntities.Count == 0) return; // nobody to tell: most random steps are out of everyone's view

        // Send movement to nearby players
        var startTime = (Map as Map)!.Clock.ElapsedAt(startAt);
        var movement = new CharacterMoveOut
        {
            Vid = Vid,
            Rotation = (byte)(Rotation / 5),
            Argument = (byte)CharacterMovementType.WAIT,
            PositionX = TargetPositionX,
            PositionY = TargetPositionY,
            Time = ServerClock.WireMilliseconds(startTime),
            Duration = MovementDuration
        };

        foreach (var entity in NearbyEntities)
        {
            if (entity is PlayerEntity player)
            {
                player.Connection.Send(movement);
            }
        }
    }

    public override EBattleType GetBattleType()
    {
        return Proto.BattleType;
    }

    public override int GetMinDamage()
    {
        return (int)Proto.DamageRange[0];
    }

    public override int GetMaxDamage()
    {
        return (int)Proto.DamageRange[1];
    }

    public override int GetBonusDamage()
    {
        return 0; // monster don't have bonus damage as players have from their weapon
    }

    private Pallasite.Game.Skills.MonsterSkillCaster? BuildSkills(IServiceProvider serviceProvider, uint id)
    {
        if (serviceProvider.GetService<Microsoft.Extensions.Options.IOptions<GameOptions>>()?.Value.MonsterSkills is not { Enabled: true } options ||
            options.RowFor(id) is not { } first)
        {
            return null;
        }

        var skills = serviceProvider.GetService<ISkillManager>();
        var motions = serviceProvider.GetService<IAnimationManager>();
        Pallasite.Game.Skills.MonsterSkillCaster? caster = null;
        for (var row = first; row is not null; row = row.Second)
        {
            if (Proto.Skills.ElementAtOrDefault(row.Slot) is not { Id: > 0 } slot) continue;
            var data = (slot.Id > byte.MaxValue ? skills?.GetMonsterSkill((int)slot.Id) : skills?.GetSkill((ESkill)slot.Id)) ?? StandIn(row, (int)slot.Id);
            var motion = motions?.GetSpecialBlow(id, row.Slot);
            if (caster is null) caster = new Pallasite.Game.Skills.MonsterSkillCaster(this, data, slot.Level, row, options, motion);
            else caster.Add(data, slot.Level, row, motion);
        }

        return caster;
    }

    // a skill the data has no row for: a melee blow of the row's percent of the monster's attack
    private static SkillData StandIn(MonsterSkillRow row, int number) => row.Stand is { } made && made.Number == number
        ? made
        : row.Stand = new SkillData
        {
            Id = ESkill.UNKNOWN, Number = number, Name = "Monster skill", MaxLevel = 1, SplashRange = 300, SkillType = ESkillType.MELEE,
            PointPoly = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"-{row.DamagePercent}*atk/100"),
            Flags = ESkillFlags.ATTACK | ESkillFlags.SPLASH | ESkillFlags.USE_MELEE_DAMAGE,
        };

    internal override void OnHurt()
    {
        if (!_regen) return;
        _fought = true;
        if (!HurtListed && !Dead) (Map as Map)?.WatchHurt(this);
    }

    /// <summary>It hit someone: the time it counts out of combat starts again</summary>
    internal void NoteFight()
    {
        if (_regen) _fought = true;
    }

    /// <summary>
    /// Once a tick for each hurt monster of the map (and only those): after <c>MonsterRegenIdleSeconds</c> with no hit from either
    /// side it recovers <c>RegenPercentage</c> of its life every <c>RegenDelay</c> seconds; at full life the list of who hurt it is
    /// forgotten. Returns whether it still needs looking at.
    /// </summary>
    internal bool RegenTick(TickContext ctx)
    {
        if (!_regen || Dead || Map is null) return false;
        var max = (int)GetPoint(EPoint.MAX_HP);
        if (Health >= max)
        {
            _damagers.Clear(); // all of it: Release only frees the pooled lines, the first eight and the total would stay
            ForgetAttacker();
            _fought = false;
            return false;
        }

        if (Proto.RegenPercentage == 0 || Proto.RegenDelay == 0 || (IsStone && !_regenStones)) return false;
        if (IsBleeding) return true; // no natural recovery while it bleeds
        if (_fought)
        {
            (_fought, _quietSince, _lastRegen) = (false, ctx.Timestamp, null);
            return true;
        }

        if (ctx.ElapsedSince(_quietSince).TotalSeconds < _regenIdleSeconds) return true;
        if (_lastRegen is { } last && ctx.ElapsedSince(last).TotalSeconds < Proto.RegenDelay) return true;

        _lastRegen = ctx.Timestamp;
        Health = Math.Min(max, Health + Math.Max(1, (long)max * Proto.RegenPercentage / 100));
        foreach (var player in TargetedBy) player.SendTarget();
        return true;
    }

    /// <summary>What the table of damage holds in all, for the tests: it must be what the monster lost</summary>
    internal long DamageTotal => _damagers.Total;

    internal override void OnDamageDealt(PlayerEntity attacker, long dealt, bool lethal) =>
        _damagers.Add(attacker.Player.Id, attacker.Party?.Id ?? 0, dealt, lethal);

    /// <summary>
    /// The share of a stone's life (percent) that a group, all of it together, or a player alone must have taken for the stone's kill to
    /// count for the quests: one hit must not be enough to be told of a metin that others destroyed
    /// </summary>
    internal const int StoneShareMinimumPercent = 5;

    /// <summary>
    /// The kill event of a stone for each player or party that took at least <see cref="StoneShareMinimumPercent"/> of its life (the damage of
    /// the party's members added) and is still near, each told once: groups share one stone, so they do not queue for it. Tick only.
    /// </summary>
    /// <returns>Whether <paramref name="most"/>, who did most of the damage, was among those told</returns>
    internal bool RaiseKillToDamagers(PlayerEntity killer, PlayerEntity most)
    {
        var told = false;
        Lines<object?> seen = default;
        Span<object?> parties = seen;
        var m = 0;
        var needed = (long)GetPoint(EPoint.MAX_HP) * StoneShareMinimumPercent / 100;
        for (var i = 0; i < _damagers.Count; i++)
        {
            var p = Taker(_damagers[i].PlayerId, killer);
            if (p is null) continue;
            if (p.Party is { } party)
            {
                if (Told(parties, m, party)) continue;
                if (m < parties.Length) parties[m++] = party;
            }

            long share = 0; // the damage of this player, or of all the party's members that hit it
            for (var j = 0; j < _damagers.Count; j++)
            {
                var other = Taker(_damagers[j].PlayerId, killer);
                if (other is not null && (ReferenceEquals(other, p) || other.Party is { } same && ReferenceEquals(same, p.Party))) share += _damagers[j].Damage;
            }

            if (share >= needed) told |= p.RaiseKillToQuests(this, most);
        }

        return told;
    }

    /// <summary>The player of a damage line if he can be told of the kill: the killer, or one online, alive, on this map and near</summary>
    private PlayerEntity? Taker(uint id, PlayerEntity killer) =>
        id == killer.Player.Id ? killer
        : killer.FindOnline(id) is { Dead: false } p && ReferenceEquals(p.Map, Map) &&
          MathUtils.DistanceApprox(p.PositionX - PositionX, p.PositionY - PositionY) < PartyExperience.Range ? p : null;

    private static bool Told(Span<object?> parties, int count, object party)
    {
        for (var i = 0; i < count; i++)
            if (ReferenceEquals(parties[i], party)) return true;
        return false;
    }

    [InlineArray(DamageTable.MaxLines)]
    private struct Lines<T>
    {
        private T _first;
    }

    /// <summary>
    /// Who is rewarded for this kill and how much of the damage each line did (docs/design/combat/damage-split.md): fills the arrays and
    /// returns how many lines there are; <paramref name="owner"/> is the line of the owner of the drops (-1: none). A line is
    /// in its party's group only if the player is still in the party he hit in; the others stand alone.
    /// </summary>
    private int Resolve(PlayerEntity killer, Span<PlayerEntity?> players, Span<long> damage, Span<int> leader,
        Span<long> groupDamage, out int owner, out long rewarded) =>
        Resolve(killer, players, damage, leader, groupDamage, out owner, out rewarded, out _);

    private int Resolve(PlayerEntity killer, Span<PlayerEntity?> players, Span<long> damage, Span<int> leader,
        Span<long> groupDamage, out int owner, out long rewarded, out int top)
    {
        var n = _damagers.Count;
        Lines<object?> parties = default;
        Span<object?> party = parties;
        Span<bool> eligible = stackalloc bool[n];
        for (var i = 0; i < n; i++)
        {
            var line = _damagers[i];
            var p = line.PlayerId == killer.Player.Id ? killer : killer.FindOnline(line.PlayerId);
            // the killer is always rewarded; the others only if they are still here: online, alive, on this map and near
            eligible[i] = p is not null && (ReferenceEquals(p, killer) || (!p.Dead && ReferenceEquals(p.Map, Map) &&
                MathUtils.DistanceApprox(p.PositionX - PositionX, p.PositionY - PositionY) < PartyExperience.Range));
            players[i] = eligible[i] ? p : null;
            party[i] = line.PartyId != 0 && players[i]?.Party is { } current && current.Id == line.PartyId ? current : null;
            damage[i] = line.Damage;
        }

        owner = DamageSplit.Group(damage[..n], party[..n], eligible[..n], leader, groupDamage, out rewarded, out top);
        return n;
    }

    /// <summary>
    /// The kill's experience split by the damage each attacker did, a party counting as one that then shares its part as
    /// <see cref="Entity.KillShares"/> does. Returns false when no damage was recorded: then the killer takes it all, as
    /// before.
    /// </summary>
    internal bool GiveSplitExperience(PlayerEntity killer, int? experienceToShare = null)
    {
        if (_damagers.Total <= 0) return false;
        if (_damagers.Count == 1)
        {
            // the common kill, one damager: nothing to sort or to group; the 20 % first and the rest are all his
            var line = _damagers[0];
            var only = LineOwner(killer, line.PlayerId);
            var whole = experienceToShare ?? (int)Math.Min(int.MaxValue, GetPoint(EPoint.EXPERIENCE));
            if (only is not null && (ReferenceEquals(only, killer) || IsHere(only)))
            {
                GiveShare(only, DamageSplit.Experience(whole, line.Damage, line.Damage, isTop: true),
                    line.PartyId == 0 || only.Party?.Id != line.PartyId);
            }

            _damagers.Release();
            return true;
        }

        Lines<PlayerEntity?> found = default;
        Span<PlayerEntity?> players = found;
        var count = _damagers.Count;
        Span<long> damage = stackalloc long[count];
        Span<int> leader = stackalloc int[count];
        Span<long> groupDamage = stackalloc long[count];
        var n = Resolve(killer, players, damage, leader, groupDamage, out _, out var rewarded, out var top);
        var experience = experienceToShare ?? (int)Math.Min(int.MaxValue, GetPoint(EPoint.EXPERIENCE));
        for (var l = 0; l < n; l++)
        {
            if (leader[l] != l) continue;
            var best = l; // whoever of the group did the most speaks for it: the share is worked out around it
            for (var i = l; i < n; i++)
            {
                if (leader[i] != l) continue;
                if (damage[i] > damage[best]) best = i;
            }

            // a line alone shares with nobody, whatever party the player is in now
            var alone = _damagers[best].PartyId == 0 || players[best]!.Party?.Id != _damagers[best].PartyId;
            GiveShare(players[best]!, DamageSplit.Experience(experience, groupDamage[l], rewarded, l == top), alone);
        }

        _damagers.Release();
        return true;
    }

    private static PlayerEntity? LineOwner(PlayerEntity killer, uint playerId) =>
        playerId == killer.Player.Id ? killer : killer.FindOnline(playerId);

    /// <summary>Alive, on this map and within 50 m: still here to be rewarded (the killer always is)</summary>
    private bool IsHere(PlayerEntity p) => !p.Dead && ReferenceEquals(p.Map, Map) && Near(p);

    private bool Near(PlayerEntity p) =>
        MathUtils.DistanceApprox(p.PositionX - PositionX, p.PositionY - PositionY) < PartyExperience.Range;

    /// <summary>
    /// The biggest damager: ONE character (never a party's sum) alive, online, on this map and within 50 m (the killer always counts); the
    /// first found on a tie. He owns the drops when only one item falls and his level and bonuses make the drop tables. With no damage
    /// recorded, the one who landed the last hit.
    /// </summary>
    /// <summary>The biggest damager as <see cref="CalculateDrops"/> found him, so the kill does not look for him twice (null: the drops did not run)</summary>
    internal PlayerEntity? KillOwner { get; private set; }

    internal PlayerEntity? DropOwner()
    {
        // the last who hit it, while he is in the game: one who has left owns nothing
        var last = LastAttacker is { Map: not null } present ? present : null;
        if (LastAttacker is null || _damagers.Total <= 0) return last;
        var n = _damagers.Count;
        if (n == 1) // one damager: he is the biggest, if he is still here
        {
            var only = LineOwner(LastAttacker, _damagers[0].PlayerId);
            return only is not null && (ReferenceEquals(only, last) || IsHere(only)) ? only : last;
        }

        Span<uint> ids = stackalloc uint[n];
        Span<long> damage = stackalloc long[n];
        Span<bool> eligible = stackalloc bool[n];
        Lines<PlayerEntity?> found = default;
        Span<PlayerEntity?> players = found;
        for (var i = 0; i < n; i++)
        {
            var line = _damagers[i];
            var p = line.PlayerId == LastAttacker.Player.Id ? LastAttacker : LastAttacker.FindOnline(line.PlayerId);
            (ids[i], damage[i], players[i]) = (line.PlayerId, line.Damage, p);
            eligible[i] = p is not null && (ReferenceEquals(p, last) || (!p.Dead && ReferenceEquals(p.Map, Map) &&
                MathUtils.DistanceApprox(p.PositionX - PositionX, p.PositionY - PositionY) < PartyExperience.Range));
        }

        var best = DamageSplit.Biggest(ids[..n], damage[..n], eligible[..n]);
        return best >= 0 ? players[best] : last;
    }

    /// <summary>
    /// Who is in line for the items when two or more fall (docs/design/combat/damage-split.md): the characters with at least a tenth of all the
    /// damage who are online on this map within 50 m, alive or dead, highest first. Fills <paramref name="order"/>
    /// (their players) and returns how many; 0: no owner at all.
    /// </summary>
    private int ItemTurnOrder(PlayerEntity killer, Span<PlayerEntity?> order)
    {
        var n = _damagers.Count;
        if (n == 1) // all the damage is his, so he has his tenth if he is here (a dead one has his turn)
        {
            var only = LineOwner(killer, _damagers[0].PlayerId);
            if (only is null || !ReferenceEquals(only.Map, Map) || !Near(only)) return 0;
            order[0] = only;
            return 1;
        }

        Span<uint> ids = stackalloc uint[n];
        Span<long> damage = stackalloc long[n];
        Span<bool> eligible = stackalloc bool[n];
        Span<int> turn = stackalloc int[n];
        Lines<PlayerEntity?> found = default;
        Span<PlayerEntity?> players = found;
        for (var i = 0; i < n; i++)
        {
            var line = _damagers[i];
            var p = line.PlayerId == killer.Player.Id ? killer : killer.FindOnline(line.PlayerId);
            (ids[i], damage[i], players[i]) = (line.PlayerId, line.Damage, p);
            // a dead one still has his turn: he is on the map and near when it falls
            eligible[i] = p is not null && ReferenceEquals(p.Map, Map) &&
                          MathUtils.DistanceApprox(p.PositionX - PositionX, p.PositionY - PositionY) < PartyExperience.Range;
        }

        var count = DamageSplit.TurnOrder(ids[..n], damage[..n], eligible[..n], _damagers.Total, turn);
        for (var i = 0; i < count; i++) order[i] = players[turn[i]];
        return count;
    }

    /// <summary>Within 30 m of the monster: a party member this near may take the turn of another (docs/design/combat/damage-split.md)</summary>
    internal const int PartyItemRange = 3000;

    /// <summary>
    /// The player who gets one item whose turn fell to <paramref name="first"/>: himself, or, when he is in a party, the next member in the
    /// party's own turn (one pointer for the party, kept from monster to monster) who is online, alive, on the map and within 30 m. Nobody
    /// fits: he keeps it.
    /// </summary>
    private PlayerEntity PartyTurn(PlayerEntity first)
    {
        if (first.Party is not { Members.Count: > 0 } party) return first;
        var members = party.Members;
        var start = Math.Abs(party.ItemTurn) % members.Count;
        for (var k = 0; k < members.Count; k++)
        {
            var at = (start + k) % members.Count;
            var member = members[at].Id == first.Player.Id ? first : first.FindOnline(members[at].Id);
            if (member is null || member.Dead || !ReferenceEquals(member.Map, Map) ||
                MathUtils.DistanceApprox(member.PositionX - PositionX, member.PositionY - PositionY) >= PartyItemRange) continue;
            party.ItemTurn = (at + 1) % members.Count;
            return member;
        }

        return first;
    }

    /// <summary>It is a vein of ore (docs/design/items/mining.md): a target that no blow hurts and that digging never uses up</summary>
    internal Mining.MiningVein? Vein { get; set; }

    public override int Damage(IEntity? attacker, EDamageType damageType, int damage)
    {
        if (Vein is not null) return -1; // nothing hurts a vein
        if (CampfireOf is not null) return -1; // a campfire is nobody's target: a blow, a skill, an area or an arrow does nothing to it
        damage = base.Damage(attacker, damageType, damage);

        if (damage >= 0)
        {
            var here = attacker?.Map == Map ? attacker : null; // nobody to turn on when the giver of a poison or a fire is elsewhere or gone
            Behaviour?.TookDamage(here, damageType, (uint)damage);
            if (here is not null) Group?.TriggerAll(here, this, damageType, (uint)damage);
        }

        return damage;
    }

    /// <summary>Another of its group was hit: its share of the weight, which it does not pass on</summary>
    public void Trigger(IEntity attacker, EDamageType damageType, uint damage, bool leaderHit)
    {
        if (Behaviour is SimpleBehaviour simple) simple.TookShare(attacker, damageType, damage, leaderHit);
        else Behaviour?.TookDamage(attacker, 0);
    }

    public override void AddPoint(EPoint point, int value)
    {
    }

    public override void SetPoint(EPoint point, uint value)
    {
    }

    public override uint GetPoint(EPoint point)
    {
        switch (point)
        {
            case EPoint.LEVEL:
                return Proto.Level;
            case EPoint.DX:
                return Proto.Dx;
            case EPoint.ATTACK_GRADE:
            case EPoint.MAGIC_ATTACK_GRADE: // the same as the physical one: no damage reads it
                return (uint)(Proto.Level * 2 + Proto.St * 2);
            case EPoint.MAGIC_DEFENCE_GRADE:
            case EPoint.DEFENCE_GRADE:
                return (uint)Math.Max(0, Proto.Level + Proto.Ht + Proto.Defence - DefenceCut);
            case EPoint.DEFENCE_BONUS:
            // S2-37: every normal hit reads them of its victim; the monster data has neither
            case EPoint.BLOCK:
            case EPoint.DODGE:
            // what a skill asks of its victim: a monster has no SP and no bonus against skills
            case EPoint.MAX_SP:
            case EPoint.SKILL_DEFEND_BONUS:
                return 0;
            case EPoint.CRITICAL_PERCENTAGE:
                return (uint)EffectChance(CriticalColumn);
            case EPoint.PENETRATE_PERCENTAGE:
                return (uint)EffectChance(PenetrateColumn);
            case EPoint.EXPERIENCE:
                return (uint)Math.Min(uint.MaxValue, Proto.Experience + _extraExperience);
            case EPoint.MAX_HP:
                return (uint)Math.Min(MaxHealth, uint.MaxValue);
            // the mob_proto resistances, in the order of both: sword, two-handed, dagger, bell, fan, bow, fire,
            // lightning, magic, wind (the 11th, poison, has no point). Signed, as the original keeps them: a
            // negative one (more damage) comes back as its two's complement, read with (int)GetPoint
            case >= EPoint.RESIST_SWORD and <= EPoint.RESIST_WIND:
                return unchecked((uint)(sbyte)Proto.Resists.ElementAtOrDefault(point - EPoint.RESIST_SWORD));
            // what the attack bonus (the attack bonus) asks of a monster: it has none of them (no items, no affects)
            case >= EPoint.ATTACK_BONUS_HUMAN and <= EPoint.RESIST_SHAMAN:
            case >= EPoint.RESIST_ICE and <= EPoint.RESIST_DARK:
            case >= EPoint.ATTACK_BONUS_STONE and <= EPoint.ATTACK_BONUS_DARK:
            case >= EPoint.ATTACK_BONUS_LYCAN and <= EPoint.RESIST_CLAW:
                return 0;
        }

        // once per point: a hit reads DODGE, RESIST_CRITICAL and others of its victim, and this logged every time
        if ((uint)point < (uint)_unimplementedLogged.Length && !_unimplementedLogged[(int)point])
        {
            _unimplementedLogged[(int)point] = true;
            _logger.LogWarning("Point {Point} is not implemented on monster (logged once)", point);
        }

        return 0;
    }

    private static readonly bool[] _unimplementedLogged = new bool[256];

    public override void Die()
    {
        if (Dead || CampfireOf is not null) // a campfire is no kill: no experience, drops, quest count or map rule
        {
            return;
        }

        try
        {
            CalculateDrops();
        }
        catch (Exception e)
        {
            // a bad drop entry must not leave the death half done: the monster dies and the killer is rewarded anyway
            _logger.LogError(e, "Drops of monster {Monster} failed", Proto.Id);
        }

        Wake();
        base.Die();
        BeforeTheBodyFalls(); // before the rules hear of the death: what stands in its place is counted first
        DismissHelpers(); // a caller that dies keeps the count of its fight: what stands up in its place goes on with it
        if (_map is Map { Rules: { } rules }) rules.MonsterDied(this);

        var dead = new CharacterDead { Vid = Vid };
        foreach (var entity in NearbyEntities)
        {
            if (entity is PlayerEntity player)
            {
                player.Connection.Send(dead);
            }
        }
    }

    private void CalculateDrops()
    {
        // no drops if no killer
        if (LastAttacker is null || NoKill) return;
        if (_map is Map { Rules: { } rules } && rules.NoDrops(this)) return;
        var owner = KillOwner = DropOwner();
        // experience and the quest kill are still given: the one that stands in its place carries the yang and the items
        if (Resurrects) return;

        // with nobody left in the game to own them the items still fall, free: the one who left only sizes the rolls
        var roller = owner ?? LastAttacker;
        var drops = new List<ItemInstance>();

        if (!GivesNothing) // the setting of a monster with no experience (its quest items below still come)
        {
            var (delta, range, yangDelta) = _dropProvider.CalculateDropPercentages(roller, this);

            // Common drops (common_drop_item.txt)
            drops.AddRange(_dropProvider.CalculateCommonDropItems(roller, this, delta, yangDelta, range));

            // Drop Item Group (mob_drop_item.txt)
            drops.AddRange(_dropProvider.CalculateDropItemGroupItems(this, delta, yangDelta, range));

            // Mob Drop Item Group (mob_drop_item.txt)
            drops.AddRange(_dropProvider.CalculateMobDropItemGroupItems(roller, this, delta, range));

            // Level drops (mob_drop_item.txt)
            drops.AddRange(_dropProvider.CalculateLevelDropItems(roller, this, delta, range));

            // Etc item drops (etc_drop_item.txt)
            drops.AddRange(_dropProvider.CalculateEtcDropItems(this, delta, yangDelta, range));

            if (IsStone)
            {
                // Spirit stone drops
                drops.AddRange(_dropProvider.CalculateMetinDropItems(this, delta, range));
            }
        }

        // the quests of the biggest damager (QM-05): they keep their own rule, never in the turns of the others
        var plain = drops.Count;
        if (owner?.RollQuestDrops(this) is { } questDrops) drops.AddRange(questDrops);

        // todo:
        // - horse riding skill drops

        // Who owns each: the biggest damager when one item falls; with two or more, in turns to those with a tenth of the damage
        // (yang is nobody's, and the quest items are the biggest damager's)
        string?[]? owners = null; // only when items go in turns: with one, they are all the biggest damager's, and no array is made
        var items = 0;
        for (var i = 0; i < plain; i++)
        {
            if (drops[i].ItemId != 1) items++;
        }

        if (items >= 2 && LastAttacker is { } killer)
        {
            owners = new string?[drops.Count];
            for (var i = 0; i < owners.Length; i++) owners[i] = owner?.Name;
            Lines<PlayerEntity?> line = default;
            Span<PlayerEntity?> order = line;
            var inLine = ItemTurnOrder(killer, order);
            var turn = 0;
            for (var i = plain - 1; i >= 0; i--) // from the last item made to the first
            {
                if (drops[i].ItemId == 1) continue;
                owners[i] = inLine == 0 ? null : PartyTurn(order[turn++ % inLine]!).Name;
            }
        }

        // Finally, drop the items
        for (var d = 0; d < drops.Count; d++)
        {
            var drop = drops[d];
            // An item number 1 is yang: its amount is the count the table gave (the pickup credits the amount of the ground item)
            // Like the original: the owner has the item drops for a while; monster gold has no owner.
            var isYang = drop.ItemId == 1;
            var yang = isYang ? _dropProvider.TableYangAmount(drop.Count) : 0u; // the server's yang rate
            if (isYang && yang == 0) continue; // a yang rate of 0: nothing on the ground, nothing counted
            _map.AddGroundItem(drop, PositionX, PositionY, isYang ? yang : 1u, isYang ? null : owners is null ? owner?.Name : owners[d]);
            if (isYang) EconomyMeter.Yang(MoveReason.MobDrop, yang); // made here: the ground is in the supply
            else EconomyMeter.Items(MoveReason.MobDrop, drop.Count);
        }

        // Gold (the original's gold reward): piles around the monster without an owner, like the original
        var gold = GivesNothing ? default : _dropProvider.CalculateGoldDrops(roller, this);
        if (gold.IsDefault) return;
        long total = 0;
        foreach (var pile in gold)
        {
            EconomyMeter.Yang(MoveReason.MobDrop, pile.Amount); // made here, wherever it goes
            total += pile.Amount;
        }

        // the third hand takes all the piles of the kill at once; what is refused falls to the ground as one pile, and when it does not fit they fall as usual
        // asked first, so a player without it makes no closure
        if (owner is { HasThirdHand: true })
        {
            var (map, x, y) = (_map, PositionX, PositionY);
            if (owner.TryTakeYangAtOnce((uint)Math.Min(total, uint.MaxValue), yang => map.AddGroundItem(gold[0].Item, x, y, yang))) return;
        }

        DropGold(_map, PositionX, PositionY, gold);
    }

    private static void DropGold(IMap map, int x, int y, ImmutableArray<GoldDrop> gold)
    {
        foreach (var pile in gold) map.AddGroundItem(pile.Item, x + pile.OffsetX, y + pile.OffsetY, pile.Amount);
    }

    /// <summary>
    /// A monster with no experience gives nothing (no table drops, no yang, no alignment) when <c>Game:Drops:NothingWithoutExperience</c> is on;
    /// the quest items and a dungeon's copies keep their own rules
    /// </summary>
    internal bool GivesNothing => _nothingWithoutExperience && Proto.Experience == 0 && _map is not Map { IsCopy: true };

    /// <summary>A player moved or came back to life in its view: a monster standing still would not notice</summary>
    internal void LookAt(IEntity player) => (_behaviour as SimpleBehaviour)?.LookAt(player);

    /// <summary>It could take a player who comes near: aggressive and with nobody to fight (asleep or awake)</summary>
    internal bool MightTakeSomebody => _behaviour is SimpleBehaviour { IsAggressive: true, Target: null };

    protected override void OnNewNearbyEntity(IEntity entity)
    {
        _behaviour?.OnNewNearbyEntity(entity);
    }

    protected override void OnRemoveNearbyEntity(IEntity entity)
    {
    }

    public override void OnDespawn()
    {
        _damagers.Release();
        if (CampfireOf is { Campfire: { } own } owner && ReferenceEquals(own.Fire, this)) owner.Campfire = null; // taken from the map by anything: the owner has no fire either
        if (Group is not null)
        {
            Group.Monsters.Remove(this);
            if (ReferenceEquals(this, Group.Leader)) Group.LeaderGone = true;
            if (Group.Monsters.Count == 0)
            {
                (Map as Map)?.Left(Group); // the whole group leaves the count now, before its respawn is set
                // the classic clock of its place fills it at a turn; a place with no time of its own comes back as always
                if ((Map as Map)?.UsesClassicClock(Group.SpawnPoint) != true) (Map as Map)?.EnqueueGroupRespawn(Group);
            }
        }
    }

    private protected override bool ShowsStatusFlags => true;

    private bool _born, _beingBorn;

    /// <summary>
    /// A monster or a stone comes into the world (<c>true</c>) and those in view have been told (<c>false</c>). Only they get the spawn state
    /// of the appear packet; the affect mark stays on it for its whole life, and the client plays its end by it
    /// </summary>
    internal void Birth(bool now) => (_born, _beingBorn) = (true, now);

    private ulong ShownFlags => StatusFlags | (_born ? (ulong)EAffectFlags.SPAWN : 0);

    /// <summary>A poison, a stun or a slow began or ended: the players in view are told with the flags (a character update), as for a player</summary>
    private protected override void StatusFlagsChanged()
    {
        CharacterUpdate? update = null;
        foreach (var nearby in NearbyEntities)
        {
            if (nearby is not IPlayerEntity player) continue;
            update ??= new CharacterUpdate
            {
                Vid = Vid, MoveSpeed = MovementSpeed, AttackSpeed = AttackSpeed, Affects = ShownFlags, Level = Proto.Level
            };
            player.Connection.Send(update);
        }
    }

    public override void ShowEntity(IConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (Dead)
        {
            return; // no need to send dead entities to new players
        }

        connection.Send(new SpawnCharacter
        {
            Vid = Vid,
            Level = Proto.Level,
            AiFlag = (uint)Proto.AiFlag,
            CharacterType = (EEntityType)Proto.Type,
            Angle = Rotation,
            PositionX = PositionX,
            PositionY = PositionY,
            Class = (ushort)Proto.Id,
            MoveSpeed = LimitPoint(Proto.MoveSpeed, MONSTER_SPEED_LIMIT),
            AttackSpeed = LimitPoint(Proto.AttackSpeed, MONSTER_SPEED_LIMIT),
            State = _beingBorn ? ESpawnStateFlags.SPAWNING : 0,
            Affects = ShownFlags // one that comes into view in the middle of a poison or a stun sees it
        });

        if (Proto.Type == EEntityType.NPC)
        {
            var locale = (connection as IGameConnection)?.Locale ?? "en";
            var name = _npcTranslations?.GetName(Proto.Id, locale) ?? Proto.TranslatedName;

            connection.Send(new CharacterInfo
            {
                Vid = Vid, Empire = Proto.Empire, Level = 0, Name = name
            });
        }
    }

    public override void HideEntity(IConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        connection.Send(new RemoveCharacter { Vid = Vid });
    }


    public override string ToString()
    {
        return $"{Proto.TranslatedName.Trim((char)0x00)} ({Proto.Id})";
    }
}
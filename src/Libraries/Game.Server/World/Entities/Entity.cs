using Pallasite.API;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Core.Utils;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Core.Constants;
using Pallasite.Core.Utils;
using Pallasite.Game.Extensions;


// the DI's Random: SecureRandom (crypto) in production, a seeded one in tests (S1-81)
#pragma warning disable CA5394
namespace Pallasite.Game.World.Entities;

public abstract partial class Entity : IEntity
{
    private protected readonly IAnimationManager _animationManager;
    public uint Vid { get; }
    public EEmpire Empire { get; internal set; }
    public abstract EEntityType Type { get; }
    public uint EntityClass { get; protected set; }
    public EEntityState State { get; protected set; }
    public virtual IEntity? Target { get; set; }

    public int PositionX
    {
        get => _positionX;
        set
        {
            AssertTheTick();
            if (_positionX == value) return;
            _positionX = value;
            PositionChanged = true;
        }
    }

    public int PositionY
    {
        get => _positionY;
        set
        {
            AssertTheTick();
            if (_positionY == value) return;
            _positionY = value;
            PositionChanged = true;
        }
    }

    public float Rotation
    {
        get => _rotation;
        set => _rotation = value;
    }

    public bool PositionChanged
    {
        get => _positionChanged;
        set
        {
            _positionChanged = value;
            if (value) NeedTick(); // the map follows it to its new place, asleep or not
        }
    }

    /// <summary>In the list of what the tick of its map visits (<see cref="Map.Visit"/>)</summary>
    internal bool Visited { get; set; }

    /// <summary>The number of its entry on the map: the visits of a tick go in this order. 0: it is not in a map</summary>
    internal long EntryNumber { get; set; }

    /// <summary>
    /// A visit of the tick would do nothing, now and until <see cref="NeedTick"/>: the map stops visiting it. Whoever gives such an
    /// entity something to do on the tick (a move, a goal, a death) must call <see cref="NeedTick"/>
    /// </summary>
    internal virtual bool AtRest => false;

    /// <summary>False: not at rest for sure, so a monster in a fight costs the tick this one read. True: worth asking <see cref="AtRest"/></summary>
    internal bool MayRest { get; private protected set; }

    /// <summary>The tick visits it again, from this tick or the next one</summary>
    private protected void NeedTick()
    {
        if (!Visited) (Map as Map)?.Visit(this); // not on a map yet: its entry lists it
    }

    /// <summary>Where the view of this player was last worked out (<see cref="Map"/>): a walker's is again 100 units on</summary>
    internal int ViewX, ViewY;

    /// <summary>The map's mark of the last view work that met this entity (found, or found and already in view)</summary>
    internal long ViewMark;

    private long _health;

    public long Health
    {
        get => _health;
        set
        {
            AssertTheTick();
            _health = value;
        }
    }

    /// <summary>In the world, the position, movement, HP, mana and affects are the tick's (S1-60): debug builds check it</summary>
    [System.Diagnostics.Conditional("DEBUG")]
    protected void AssertTheTick([System.Runtime.CompilerServices.CallerMemberName] string what = "") =>
        (Map as Map)?.Simulation?.AssertTick(what);
    private long _mana;

    public long Mana
    {
        get => _mana;
        set
        {
            AssertTheTick();
            _mana = value;
        }
    }

    public abstract byte HealthPercentage { get; }
    public bool Dead { get; protected set; }

    public IMap? Map { get; set; }

    // QuadTree cache
    public int LastPositionX { get; set; }
    public int LastPositionY { get; set; }
    public IQuadTree? LastQuadTree { get; set; }

    // Movement related
    public ServerTimestamp MovementStart { get; private set; }
    public int TargetPositionX { get; private set; }
    public int StartPositionX { get; private set; }
    public int TargetPositionY { get; private set; }
    public int StartPositionY { get; private set; }
    public uint MovementDuration { get; protected set; }
    /// <summary>Limited as the original limits the points (<see cref="LimitPoint"/>): what the packets, the movement and
    /// the attack interval read</summary>
    public byte MovementSpeed { get; set; }
    /// <inheritdoc cref="MovementSpeed"/>
    public byte AttackSpeed { get; set; }

    // the original's limits: a player's attack speed up to 170 and movement speed up to 200, a monster's up to
    // 250, and never below 0, so a sum of bonuses never overflows the byte of the packets
    internal const int PLAYER_ATTACK_SPEED_LIMIT = 170, PLAYER_MOVEMENT_SPEED_LIMIT = 200, MONSTER_SPEED_LIMIT = 250;

    internal static byte LimitPoint(int value, int limit) => (byte)Math.Clamp(value, 0, limit);

    public NearbyEntityList NearbyEntities => new(_nearbyEntities);
    private readonly List<IEntity> _nearbyEntities = new();
    public List<IPlayerEntity> TargetedBy { get; } = new();
    public const int VIEW_DISTANCE = 10000;

    private int _positionX;
    private int _positionY;
    private float _rotation;
    private bool _positionChanged;
    protected internal PlayerEntity? LastAttacker { get; private set; }

    /// <summary>The player whose hit killed it. Null when something else did (a monster, a command), whoever had hit it before</summary>
    internal PlayerEntity? Slayer { get; private protected set; }

    /// <summary>Nobody hurt it any more: a monster back at full life (see <see cref="MonsterEntity.RegenTick"/>)</summary>
    protected void ForgetAttacker() => LastAttacker = null;

    /// <summary>It lost life to a hit (not dead yet or dead); a monster starts counting its time out of combat</summary>
    internal virtual void OnHurt()
    {
    }

    /// <summary>When <see cref="LastAttacker"/> last hit this entity, on its <see cref="PlayerEntity.HitClock"/></summary>
    internal TimeSpan? LastHitAt { get; private set; }

    /// <summary>S2-08: the knockback of that hit may still be synced (once). Tick only.</summary>
    internal bool KnockbackPending { get; set; }

    /// <summary>The dice of this entity's combat rolls: the DI's one for monsters and players (S1-81).</summary>
    internal Random Random { get; set; } = SecureRandom.Instance;

    protected Entity(IAnimationManager animationManager, uint vid)
    {
        _animationManager = animationManager;
        Vid = vid;
    }

    protected abstract void OnNewNearbyEntity(IEntity entity);
    protected abstract void OnRemoveNearbyEntity(IEntity entity);
    public abstract void OnDespawn();
    public abstract void ShowEntity(IConnection connection);
    public abstract void HideEntity(IConnection connection);

    public virtual void Update(TickContext ctx)
    {
        if (State == EEntityState.MOVING) MoveAlong(ctx.ElapsedSince(MovementStart));
    }

    private void MoveAlong(TimeSpan elapsed)
    {
        // never below 0: a packet of this tick started the move after the tick's own timestamp
        var rate = MovementDuration == 0 ? 1 : Math.Clamp(elapsed.TotalMilliseconds / MovementDuration, 0, 1);

        PositionX = (int)((TargetPositionX - StartPositionX) * rate + StartPositionX);
        PositionY = (int)((TargetPositionY - StartPositionY) * rate + StartPositionY);

        if (rate >= 1)
        {
            State = EEntityState.IDLE;
            PositionChanged = true; // a walker who stops has his view worked out exactly (Map.UpdateView)
        }
    }

    /// <summary>The race whose run motion a step takes: a player in a form runs with the monster's</summary>
    protected virtual uint StepRace => EntityClass;

    /// <summary>The movement speed a step is told with</summary>
    protected virtual byte StepMovementSpeed => MovementSpeed;

    /// <summary>The saddle's speed in percent of the step's own (100 is none), so the time told is the time it takes</summary>
    protected virtual int StepSpeedPercent => 100;

    /// <summary>The motion a step is made with: a player may walk</summary>
    protected virtual AnimationType StepMotion => AnimationType.RUN;

    public virtual void Move(int x, int y)
    {
        if (PositionX == x && PositionY == y) return;

        PositionX = x;
        PositionY = y;
        PositionChanged = true;
    }

    public void Goto(Coordinates position, ServerTimestamp startAt) =>
        Goto((int)position.X, (int)position.Y, startAt);

    public virtual void Goto(int x, int y, ServerTimestamp startAt)
    {
        AssertTheTick();
        if (PositionX == x && PositionY == y) return;
        if (TargetPositionX == x && TargetPositionY == y) return;

        var animation =
            _animationManager.GetAnimation(StepRace, StepMotion, AnimationSubType.GENERAL) ??
            _animationManager.GetAnimation(EntityClass, StepMotion, AnimationSubType.GENERAL) ?? // a form without a motion walks as the race
            _animationManager.GetAnimation(EntityClass, AnimationType.RUN, AnimationSubType.GENERAL);

        // a new goal on the way to another: from where it is at that moment, not where the last tick left it. Each new
        // goal cost up to a tick of the walk, so whoever chases (or walks: a goal every 300 ms) fell behind, the more
        // the slower the tick
        if (State == EEntityState.MOVING && Map is Map map)
        {
            MoveAlong(map.Clock.ElapsedBetween(MovementStart, startAt));
        }

        State = EEntityState.MOVING;
        NeedTick();
        TargetPositionX = x;
        TargetPositionY = y;
        StartPositionX = PositionX;
        StartPositionY = PositionY;
        MovementStart = startAt;

        var distance = MathUtils.Distance(StartPositionX, StartPositionY, TargetPositionX, TargetPositionY);
        if (animation is null)
        {
            MovementDuration = 0;
        }
        else
        {
            var animationSpeed = -animation.AccumulationY / animation.MotionDuration;
            var i = MovementDurationPercent(StepMovementSpeed);

            var duration = (int)((distance / animationSpeed) * 1000) * i / 100;
            if (StepSpeedPercent != 100) duration = duration * 100 / StepSpeedPercent;
            MovementDuration = (uint)duration;
        }
    }

    /// <summary>
    /// Run speed at the current <see cref="MovementSpeed"/>, in map units per ms, the same speed
    /// <see cref="Goto(int,int,ServerTimestamp)"/> moves with; null without animation data (S1-05)
    /// </summary>
    internal double? GetRunSpeedPerMs() => GetRunSpeedPerMs(MovementSpeed);

    internal double? GetRunSpeedPerMs(byte movementSpeed) => GetSpeedPerMs(AnimationType.RUN, movementSpeed);

    protected double? GetSpeedPerMs(AnimationType motion, byte movementSpeed)
    {
        var animation =
            _animationManager.GetAnimation(StepRace, motion, AnimationSubType.GENERAL);
        if (animation is null || animation.MotionDuration <= 0) return null;

        var animationSpeed = -animation.AccumulationY / animation.MotionDuration;
        return RunSpeedPerMs(animationSpeed, movementSpeed);
    }

    /// <summary>Speed in map units per ms for a run animation speed (map units per s) and a movement speed</summary>
    internal static double RunSpeedPerMs(double animationSpeed, byte movementSpeed) =>
        animationSpeed / 1000 * 100 / MovementDurationPercent(movementSpeed);

    /// <summary>Movement duration in percent of the animation's for a movement speed (100 is the animation's)</summary>
    private static int MovementDurationPercent(byte movementSpeed)
    {
        var i = 100 - movementSpeed;
        if (i > 0)
        {
            return 100 + i;
        }

        if (i < 0)
        {
            return 10000 / (100 - i);
        }

        return 100;
    }

    public virtual void Wait(int x, int y)
    {
        // todo: Verify position possibility
        PositionX = x;
        PositionY = y;
    }

    public void Stop()
    {
        AssertTheTick();
        if (State == EEntityState.MOVING) PositionChanged = true; // as an arrival: the view is worked out exactly
        State = EEntityState.IDLE;
        MovementDuration = 0;
    }

    // S2-08, as the original: the player whose client syncs this entity's position (knockback), since
    // when, and the last sync it sent. Tick only.
    internal uint SyncOwnerVid { get; set; }
    internal TimeSpan? SyncOwnerAt { get; set; }
    internal TimeSpan? LastSyncAt { get; set; }

    /// <summary>A hit of <paramref name="attacker"/> that landed (damage dealt), now. Tick only.</summary>
    internal void RecordHit(PlayerEntity attacker) => RecordHit(attacker, attacker.HitClock);

    internal void RecordHit(PlayerEntity attacker, TimeSpan now)
    {
        LastAttacker = attacker;
        LastHitAt = now;
        attacker.NoteHitDealt();
        if (this is MonsterEntity) attacker.NoteMonsterFight();
        KnockbackPending = true;
    }

    /// <summary>A player took <paramref name="dealt"/> points of health from this entity (the damage split of a monster). Tick only.</summary>
    internal virtual void OnDamageDealt(PlayerEntity attacker, long dealt, bool lethal)
    {
    }

    /// <summary>Puts the entity where a client synced it (the original's position sync). Tick only.</summary>
    internal virtual void Sync(int x, int y)
    {
        Stop();
        PositionX = x;
        PositionY = y;
    }

    public abstract EBattleType GetBattleType();
    public abstract int GetMinDamage();
    public abstract int GetMaxDamage();
    public abstract int GetBonusDamage();
    public abstract void AddPoint(EPoint point, int value);
    public abstract void SetPoint(EPoint point, uint value);
    public abstract uint GetPoint(EPoint point);

    /// <summary>
    /// The one check of the zones without PvP (the map attribute NON_PVP): a hit stays out when the attacker or the
    /// victim stands in one. A player who hits another is told, at most once every <see cref="PlayerEntity.SafeZoneNoticeInterval"/>.
    /// </summary>
    internal static bool InSafeZone(IEntity attacker, IEntity victim)
    {
        if (!attacker.PositionIsAttr(EMapAttributes.NON_PVP) && !victim.PositionIsAttr(EMapAttributes.NON_PVP))
        {
            return false;
        }

        if (attacker is PlayerEntity player && victim is IPlayerEntity) player.NoticeSafeZone();
        return true;
    }

    public void Attack(IEntity victim)
    {
        ArgumentNullException.ThrowIfNull(victim);
        // as the original: the dead neither attack nor get attacked
        if (Dead || victim.Dead)
        {
            return;
        }

        if (InSafeZone(this, victim))
        {
            return;
        }

        switch (GetBattleType())
        {
            case EBattleType.MELEE:
            case EBattleType.POWER:
            case EBattleType.TANKER:
            case EBattleType.SUPER_POWER:
            case EBattleType.SUPER_TANKER:
                // melee sort attack
                MeleeAttack(victim);
                break;
            case EBattleType.RANGE:

                RangeAttack(victim);
                break;
            case EBattleType.MAGIC:
                MagicAttack(victim);
                break;
        }
    }

    /// <summary>
    /// Hit rate of a normal hit, 0.7 to 1.0 for the attacker minus the victim's evasion. Like the original
    /// (the attack rating), the victim's part uses the victim's DX with the attacker's level: the victim's own level
    /// does not count. Kept on purpose, so the balance is the original's (docs/design/game-loop-and-balance.md).
    /// </summary>
    internal double AttackRating(IEntity victim, bool ignoreTargetRating = false)
    {
        var level = GetPoint(EPoint.LEVEL);
        var attackerRating = Math.Min(90, (GetPoint(EPoint.DX) * 4 + level * 2) / 6);
        if (ignoreTargetRating) return (attackerRating + 210.0) / 300.0;
        var victimRating = Math.Min(90, (victim.GetPoint(EPoint.DX) * 4 + level * 2) / 6);
        return (attackerRating + 210.0) / 300.0 - (victimRating * 2 + 5f) / (victimRating + 95) * 3.0 / 10.0;
    }

    /// <summary>
    /// The attack a melee skill's formula calls <c>atk</c>: the normal melee hit without the victim's defence (the
    /// skill's own table says what the defence does), less than 3 turned into 1 to 5 as every hit. The same steps
    /// as <see cref="MeleeAttack"/>, so the two stay the same hit.
    /// </summary>
    internal int MeleeSkillBase(IEntity victim, bool ignoreTargetRating)
    {
        var attack = MeleeAttackValue(victim, ignoreTargetRating);
        return attack < 3 ? Random.Next(1, 6) : attack;
    }

    /// <summary>The flat damage the party's attacker role adds to a physical hit (docs/design/game-loop-and-balance.md 4.5); players override it</summary>
    protected virtual int PartyAttackBonus() => 0;

    /// <summary>
    /// The part of a hit that comes before the victim: the attack grade and twice the weapon's roll, the hit rate (truncated toward zero, BAL-13), then once
    /// the level, the weapon's bonus and the party's attacker bonus, then the percentages of the attacker. A melee hit, an arrow and the attack
    /// the character window shows (at a rate of 1 and the lowest and the highest roll) are all this one function, so they cannot drift apart
    /// </summary>
    internal int AttackBeforeVictim(int weaponRoll, double attackRating)
    {
        var damage = weaponRoll * 2;
        var attack = (int)(GetPoint(EPoint.ATTACK_GRADE) + damage - GetPoint(EPoint.LEVEL) * 2);
        attack = (int)(attack * attackRating);
        attack += (int)GetPoint(EPoint.LEVEL) * 2 + GetBonusDamage() * 2 + PartyAttackBonus();
        return (int)(attack * (100 + GetPoint(EPoint.ATTACK_BONUS) + GetPoint(EPoint.MAGIC_ATTACK_BONUS)) / 100);
    }

    private int MeleeAttackValue(IEntity victim, bool ignoreTargetRating = false)
    {
        var attackRating = AttackRating(victim, ignoreTargetRating);
        var attack = AttackBeforeVictim(Random.Next(GetMinDamage(), GetMaxDamage() + 1), attackRating);
        attack = CalculateAttackBonus(victim, attack);
        if (this is MonsterEntity monster) attack = (int)(attack * monster.DamageMultiplier);
        return attack;
    }

    /// <summary>
    /// The point that resists this attacker's normal hits by the weapon it holds (sword, two-handed, dagger, bell, fan; the bow for
    /// arrows); none for a monster, which holds no weapon, and for bare hands
    /// </summary>
    internal virtual EPoint? WeaponResistPoint => null;

    /// <summary>The plain hit; <paramref name="type"/> NORMAL_RANGE for the shot of a form whose monster is ranged (it rolls the block and the dodge as an arrow)</summary>
    internal void MeleeAttack(IEntity victim, EDamageType type = EDamageType.NORMAL)
    {
        // todo verify victim is in range

        var attack = MeleeAttackValue(victim);
        if (TracesDamage(victim)) SendDebugDamage(victim, $"{this}->{victim} With bonus and level {attack}");

        var defence = DefenceOf(victim, this);
        if (TracesDamage(victim)) SendDebugDamage(victim, $"{this}->{victim} Base defence: {defence}");

        var damage = Math.Max(0, attack - defence);
        if (TracesDamage(victim)) SendDebugDamage(victim, $"{this}->{victim} Melee damage: {damage}");
        if (damage < 3)
        {
            damage = Random.Next(1, 6);
        }

        // the victim's resistance to the weapon comes last: after the defence and the floor (a melee skill takes it before its defence, see SkillDamage.Mitigate); none is no cap
        if (WeaponResistPoint is { } resist) damage = Pallasite.Game.Skills.SkillDamage.Resisted(damage, Resist(victim, resist));

        victim.Damage(this, type, damage);
    }

    /// <summary>The defence of <paramref name="victim"/> against a plain hit, a shot or a bolt, with what a lovers' item adds against a monster</summary>
    private static int DefenceOf(IEntity victim, IEntity attacker) =>
        (int)(victim.GetPoint(EPoint.DEFENCE_GRADE) * (100 + victim.GetPoint(EPoint.DEFENCE_BONUS)) / 100) +
        (victim is PlayerEntity { Marriage: not null } lover && attacker is MonsterEntity ? lover.Lovers.Defence : 0);

    private void RangeAttack(IEntity victim)
    {
        // todo verify victim is in range

        var attackRating = AttackRating(victim);

        var minDamage = GetMinDamage();
        var maxDamage = GetMaxDamage();

        var attack = AttackBeforeVictim(Random.Next(minDamage, maxDamage + 1), attackRating);
        attack = CalculateAttackBonus(victim, attack);

        var defence = DefenceOf(victim, this);
        if (this is MonsterEntity thisMonster)
        {
            attack = (int)(attack * thisMonster.DamageMultiplier);
        }

        var damage = Math.Max(0, attack - defence);
        if (damage < 3)
        {
            damage = Random.Next(1, 6);
        }

        // todo reduce damage by weapon type resist

        SendProjectile(victim);

        // the victim may dodge it (S2-37): its Damage rolls
        victim.Damage(this, EDamageType.NORMAL_RANGE, damage);
    }

    /// <summary>The targeting packet of a shot or a bolt, to the players in view: the client draws the flight, the hit follows at once</summary>
    private void SendProjectile(IEntity victim)
    {
        var projectile = new ProjectilePacket
        {
            TargetX = victim.PositionX, TargetY = victim.PositionY, Target = victim.Vid, Shooter = Vid
        };
        var hidden = victim is PlayerEntity { Hidden: true }; // one read of a flag before the loop
        foreach (var nearby in NearbyEntities)
        {
            if (nearby is IPlayerEntity player && (!hidden || ((PlayerEntity)victim).IsSeenBy(player)))
            {
                player.Connection.Send(projectile);
            }
        }
    }

    /// <summary>
    /// The magic hit of a monster: the value of its melee hit (<see cref="MeleeAttackValue"/>: the event rate, the element and the multiplier
    /// included), the defence off in full, under 3 turned into 1 to 5, then the victim's resistance to magic, from 0 at 100 on up. It goes as a
    /// skill's hit (<see cref="EDamageType.MAGIC"/>): the victim's defence against skills counts, and no block or dodge, which are
    /// only for the normal hits. The resistances to sword or arrow play no part
    /// </summary>
    private void MagicAttack(IEntity victim)
    {
        var attack = MeleeAttackValue(victim);
        var defence = DefenceOf(victim, this);
        var damage = Math.Max(0, attack - defence);
        if (damage < 3) damage = Random.Next(1, 6);

        var resist = Resist(victim, EPoint.RESIST_MAGIC);
        damage = resist >= 100 ? 0 : (int)Math.Max(0L, (long)damage * (100 - resist) / 100);

        SendProjectile(victim);
        // a monster's bolt is its plain hit, though it is dealt as a skill's damage: what a plain hit leaves goes with it
        var monster = this as MonsterEntity;
        if (monster is not null) monster.Bolting = true;
        try
        {
            victim.Damage(this, EDamageType.MAGIC, damage);
        }
        finally
        {
            // left on, its skills and its poison would count as plain hits
            if (monster is not null) monster.Bolting = false;
        }
    }

    /// <summary>
    /// The original's chance of a skill's critical or piercing hit from the point: from 10 up 5 % plus 1 % for every 4
    /// more, below it half (so 10 is 5 %, 50 is 15 %)
    /// </summary>
    internal static int SoftCap(int percentage) => percentage >= 10 ? 5 + (percentage - 10) / 4 : percentage / 2;

    /// <summary>The monster's race flags (<c>mob_proto</c>); null for a player or anything that is not a monster</summary>
    public virtual ERaceFlags? MonsterRace => null;

    /// <summary>A metin stone (only monsters)</summary>
    public virtual bool IsStone => false;

    /// <summary>A boss or king (only monsters, as the original: rank BOSS or above)</summary>
    public virtual bool IsBoss => false;

    /// <summary>The player's job; null for anything that is not a player</summary>
    public virtual EPlayerClass? Job => null;

    /// <summary>
    /// Percent of this monster's hit on a player (as the original: the <c>mob_dam</c> event rate, no
    /// level or group rule); 100 for anything that is not a monster
    /// </summary>
    public virtual int GetMobDamageRate() => 100;

    // the elements of a monster's attack, in the original's order (lightning, fire, ice, wind, earth,
    // dark): what a player resists from it
    private static readonly (ERaceFlags Flag, EPoint Resist)[] Elements =
    [
        (ERaceFlags.ATTACK_ELEC, EPoint.RESIST_ELECTRIC), (ERaceFlags.ATTACK_FIRE, EPoint.RESIST_FIRE),
        (ERaceFlags.ATTACK_ICE, EPoint.RESIST_ICE), (ERaceFlags.ATTACK_WIND, EPoint.RESIST_WIND),
        (ERaceFlags.ATTACK_EARTH, EPoint.RESIST_EARTH), (ERaceFlags.ATTACK_DARK, EPoint.RESIST_DARK),
    ];

    // what a player gains against a monster: one chain of "else" in the original's order, four elements and then the
    // races; a monster counts only as its first flag here. No fire or ice element: they go by the old race flags.
    private static readonly (ERaceFlags Flag, EPoint Bonus)[] MonsterBonuses =
    [
        (ERaceFlags.ATTACK_ELEC, EPoint.ATTACK_BONUS_ELEC), (ERaceFlags.ATTACK_WIND, EPoint.ATTACK_BONUS_WIND),
        (ERaceFlags.ATTACK_EARTH, EPoint.ATTACK_BONUS_EARTH), (ERaceFlags.ATTACK_DARK, EPoint.ATTACK_BONUS_DARK),
        (ERaceFlags.ANIMAL, EPoint.ATTACK_BONUS_ANIMAL), (ERaceFlags.UNDEAD, EPoint.ATTACK_BONUS_UNDEAD),
        (ERaceFlags.DEVIL, EPoint.ATTACK_BONUS_DEVIL), (ERaceFlags.HUMAN, EPoint.ATTACK_BONUS_HUMAN),
        (ERaceFlags.ORC, EPoint.ATTACK_BONUS_ORC), (ERaceFlags.MILGYO, EPoint.ATTACK_BONUS_ESOTERICS),
        (ERaceFlags.INSECT, EPoint.ATTACK_BONUS_INSECT), (ERaceFlags.FIRE, EPoint.ATTACK_BONUS_FIRE),
        (ERaceFlags.ICE, EPoint.ATTACK_BONUS_ICE), (ERaceFlags.DESERT, EPoint.ATTACK_BONUS_DESERT),
        (ERaceFlags.TREE, EPoint.ATTACK_BONUS_TREE),
    ];

    /// <summary>
    /// The chance of a penetrating hit after the victim's resistance: the attacker's percentage (raw on a normal hit, the
    /// soft cap on a skill), less the resistance, never below zero
    /// </summary>
    internal static uint PenetrateChance(uint percentage, uint resist, bool skill)
    {
        if (skill) percentage = (uint)SoftCap((int)percentage);
        return resist > percentage ? 0 : percentage - resist;
    }

    /// <summary>
    /// A resistance of <paramref name="victim"/> as a signed percent, the one place where the damage reads them. A point is unsigned: one that wrapped
    /// (or a plugin's entity that gives a huge one) would read as a negative resistance and raise the damage, so below 0 is 0. A monster's is
    /// signed on purpose (the mob_proto's: −30 is 30 % more damage), so it keeps its sign.
    /// </summary>
    internal static int Resist(IEntity victim, EPoint point)
    {
        var value = (int)victim.GetPoint(point);
        return victim is MonsterEntity ? value : Math.Max(0, value);
    }

    /// <summary>
    /// The race, class and element bonuses of a hit, as the original's attack bonus, every step in integers
    /// on the value so far (<c>attack += attack × bonus / 100</c>, truncated as C):
    /// <list type="bullet">
    /// <item>against a monster: the first of <see cref="MonsterBonuses"/> it has (an element or else a race, never
    /// both), then the bonus against monsters, against metin stones or else against bosses;</item>
    /// <item>against a player: the bonus against humans, then against the victim's job;</item>
    /// <item>a player's hit: less the victim's resistance to the attacker's job;</item>
    /// <item>a monster's hit on a player: first its event rate (<see cref="GetMobDamageRate"/>, as the original before
    /// the bonuses), at the end less 0.3 % per point of the player's resistance to the monster's element.</item>
    /// </list>
    /// As the original in everything (Hélder's decision, docs/design/client-systems.md, F2-03): an element
    /// monster that is also an animal gets only the element; the fire and ice elements give no attack bonus; no limit on any
    /// point; no elements in PvP. A lovers' item adds its attack first, against monsters only (docs/design/marriage.md).
    /// </summary>
    internal int CalculateAttackBonus(IEntity victim, int attack)
    {
        long value = attack;
        var target = victim as Entity;
        if (this is PlayerEntity { Marriage: not null } lover && target?.MonsterRace is not null) value += lover.Lovers.Attack;
        if (MonsterRace is not null && target?.Job is not null)
        {
            value = value * GetMobDamageRate() / 100;
        }

        if (target?.MonsterRace is { } race)
        {
            // bitwise: unoptimized (Debug, tier-0 JIT) Enum flag checks box both enums, ~800 B a hit
            foreach (var (flag, bonus) in MonsterBonuses)
            {
                if ((race & flag) != flag) continue;
                value += value * GetPoint(bonus) / 100;
                break;
            }

            value += value * GetPoint(EPoint.ATTACK_BONUS_MONSTER) / 100;
            if (target.IsStone)
            {
                value += value * GetPoint(EPoint.ATTACK_BONUS_STONE) / 100;
            }
            else if (target.IsBoss)
            {
                value += value * GetPoint(EPoint.ATTACK_BONUS_BOSS) / 100;
            }
        }
        else if (target?.Job is { } victimJob)
        {
            value += value * GetPoint(EPoint.ATTACK_BONUS_HUMAN) / 100;
            value += value * GetPoint(victimJob switch
            {
                EPlayerClass.WARRIOR => EPoint.ATTACK_BONUS_WARRIOR,
                EPlayerClass.NINJA => EPoint.ATTACK_BONUS_ASSASSIN,
                EPlayerClass.SURA => EPoint.ATTACK_BONUS_SURA,
                _ => EPoint.ATTACK_BONUS_SHAMAN,
            }) / 100;
        }

        if (Job is { } job)
        {
            value -= value * Resist(victim, job switch
            {
                EPlayerClass.WARRIOR => EPoint.RESIST_WARRIOR,
                EPlayerClass.NINJA => EPoint.RESIST_ASSASSIN,
                EPlayerClass.SURA => EPoint.RESIST_SURA,
                _ => EPoint.RESIST_SHAMAN,
            }) / 100;
        }

        if (MonsterRace is { } attackerRace && target?.Job is not null)
        {
            foreach (var (flag, resist) in Elements)
            {
                if ((attackerRace & flag) != flag) continue;
                value -= value * 30 * Resist(victim, resist) / 10000;
                break;
            }
        }

        value += value * GetPoint(EPoint.MALL_ATT_BONUS) / 100; // the potions of the shop (item_proto 510): a share of the whole hit
        return (int)Math.Clamp(value, int.MinValue, int.MaxValue);
    }

    /// <summary>
    /// A wind, lightning or fire skill against a monster loses the monster's resistance to that element in percent
    /// (in this order, each step truncated); nothing against a player. A negative resistance (signed,
    /// as the mob_proto) adds damage: −30 makes 1000 into 1300.
    /// </summary>
    internal static int SkillElementResist(int damage, ESkillFlags flags, IEntity victim)
    {
        if ((victim as Entity)?.MonsterRace is null) return damage;

        long value = damage; // bitwise: see CalculateAttackBonus
        if ((flags & ESkillFlags.WIND) != 0) value = value * (100 - Resist(victim, EPoint.RESIST_WIND)) / 100;
        if ((flags & ESkillFlags.ELEC) != 0) value = value * (100 - Resist(victim, EPoint.RESIST_ELECTRIC)) / 100;
        if ((flags & ESkillFlags.FIRE) != 0) value = value * (100 - Resist(victim, EPoint.RESIST_FIRE)) / 100;
        return (int)Math.Max(0, value);
    }

    /// <summary>The kill's experience: the killer's, or shared by the party members near (docs/design/party-experience.md)</summary>
    internal void GiveKillExperience(PlayerEntity killer)
    {
        var experience = this is MonsterEntity called ? called.ExperienceForPlayers() : (int)Math.Min(int.MaxValue, GetPoint(EPoint.EXPERIENCE));
        if (this is MonsterEntity mob && mob.GiveSplitExperience(killer, experience)) return;
        GiveShare(killer, experience, alone: false);
    }

    /// <summary>
    /// Gives <paramref name="experience"/> (the part of this kill that is due) to <paramref name="killer"/> and, unless
    /// <paramref name="alone"/>, to the members of his party near it (<see cref="KillShares"/>).
    /// </summary>
    internal void GiveShare(PlayerEntity killer, int experience, bool alone)
    {
        Span<int> shares = stackalloc int[PartyData.MaxMembers];
        var count = KillShares(killer, shares, experience, alone);
        var members = killer.NearBuffer;
        for (var i = 0; i < count; i++)
        {
            var member = members[i]!;
            var (level, before) = (member.GetPoint(EPoint.LEVEL), member.GetPoint(EPoint.EXPERIENCE));
            var gained = member.ScaleAndCapExperience(shares[i], this);
            member.AddPoint(EPoint.EXPERIENCE, gained);
            member.FoughtBesideThePartner(gained, (int)level);
            var after = member.GetPoint(EPoint.EXPERIENCE);
            // a level: its CheckLevelUp sent all the points. A quarter of one moved the life, the SP and the status
            // points: all of them. Otherwise only the experience moved: its own packet, not 1 KB of points
            if (member.GetPoint(EPoint.LEVEL) == level)
            {
                if (PlayerEntity.CalcPartialLevelUps(before, after, member.GetPoint(EPoint.NEEDED_EXPERIENCE)) > 0)
                    member.SendPoints();
                else if (after != before) member.SendPointChange(EPoint.EXPERIENCE, (long)after - before);
            }

            members[i] = null; // the buffer keeps no player
        }
    }

    /// <summary>
    /// Who shares this kill and how much each gets, before the server rate: the members go to <c>killer.NearBuffer</c>, their
    /// experience to <paramref name="shares"/> (no allocation: rule 5). Returns how many.
    /// </summary>
    internal int KillShares(PlayerEntity killer, Span<int> shares) =>
        KillShares(killer, shares, (int)Math.Min(int.MaxValue, GetPoint(EPoint.EXPERIENCE)), alone: false);

    /// <summary>The points of party experience the book of the leader gives: only when he shares this kill (the effect LeaderBook)</summary>
    internal static int LeaderBookPoints(PlayerEntity?[] members, int count, PartyData? party)
    {
        if (party is null) return 0;
        for (var i = 0; i < count; i++)
        {
            if (members[i] is { } member && member.Player.Id == party.LeaderId) return ((IHasSpecialGains)member).SpecialGains.LeaderBook;
        }

        return 0;
    }

    /// <summary>The same for a part of the monster's experience; <paramref name="alone"/>: the killer shares with nobody</summary>
    internal int KillShares(PlayerEntity killer, Span<int> shares, int experience, bool alone)
    {
        var members = killer.NearBuffer;
        var count = 1;
        if (alone) members[0] = killer;
        else count = killer.NearPartyMembers(this, members);
        Span<uint> levels = stackalloc uint[PartyData.MaxMembers];
        for (var i = 0; i < count; i++) levels[i] = members[i]!.GetPoint(EPoint.LEVEL);
        var party = alone ? null : killer.Party;
        var bonus = count < 2 ? 0 : killer.PartyBonusPercent(count, party) + LeaderBookPoints(members, count, party);
        var byLevel = party is not null && party.DistributeMode != PartyExperience.EqualParts;
        PartyExperience.Split(experience, GetPoint(EPoint.LEVEL), levels[..count], bonus, byLevel,
            shares[..count]);
        return count;
    }

    /// <summary>
    /// A player in this fight asked for the damage trace (<c>/debug_damage</c>). Checked before the trace's text is
    /// built: it was built, and sent as chat to both players, on every hit (rule 5).
    /// </summary>
    private bool TracesDamage(IEntity other) =>
        this is PlayerEntity { DebugDamage: true } || other is PlayerEntity { DebugDamage: true };

    private void SendDebugDamage(IEntity other, string text)
    {
        if (this is PlayerEntity { DebugDamage: true } thisPlayer)
        {
            thisPlayer.SendChatInfo(text);
        }

        if (other is PlayerEntity { DebugDamage: true } otherPlayer)
        {
            otherPlayer.SendChatInfo(text);
        }
    }

    // signed, unlike a point: the average and the skill damage of a weapon may be negative
    private static long DamageBonus(IEntity attacker, EPoint point, EApplyType apply) =>
        attacker is PlayerEntity player ? player.GetBonus(apply) : attacker.GetPoint(point);

    /// <summary>A plain hit on a player after Berserk (more) and Fear (less), in percent; whole numbers, never wrapping, and a hit of 1 or more stays one</summary>
    internal static int StanceDamage(int damage, int berserkPercent, int fearPercent) =>
        (int)Math.Clamp(damage * (100L + berserkPercent) / 100 * (100 - fearPercent) / 100, Math.Min(damage, 1), int.MaxValue);

    public virtual int Damage(IEntity? attacker, EDamageType damageType, int damage)
    {
        // only a tick of poison or fire can have nobody behind it (its giver is gone)
        if (attacker is null && damageType is not (EDamageType.POISON or EDamageType.FIRE)) throw new ArgumentNullException(nameof(attacker));
        // the death (drops, XP) runs once: a corpse takes no more damage until it is despawned or respawns
        if (Dead)
        {
            return -1;
        }

        if (attacker is PlayerEntity { HitsNothing: true }) return -1;

        // one who gave poison or fire may be on another map by now: then only where the victim stands counts
        if (InSafeZone(attacker?.Map == Map ? attacker! : this, this))
        {
            if (attacker is not null && TracesDamage(attacker)) SendDebugDamage(attacker,
                $"{attacker}->{this} Ignoring damage inside NoPvP zone -> {damage} (should never happen)");
            return -1;
        }

        // a tick of poison or fire is no blow. One whose giver is on another map renews nothing of his: not the fight that holds him at a way out, nor
        // the end of his protection. A blow always counts, also on one spawned just now that is on no map yet
        var blow = damageType is not (EDamageType.POISON or EDamageType.FIRE);
        if (attacker is PlayerEntity striker && (blow || striker.Map == Map))
        {
            striker.NoteFight(blow);
            striker.EndReviveProtection(); // his own hit, also one that was blocked
        }

        (this as PlayerEntity)?.NoteFight(blow);
        if (damageType == EDamageType.NORMAL)
        {
            // a plain close-range hit ends the wait to leave of who gives it and of who takes it; arrows and skills do not
            (attacker as PlayerEntity)?.CancelLeavingForAHit();
            (this as PlayerEntity)?.CancelLeavingForAHit();
        }

        // one reading of the clock for the whole hit: the player's (the attacker's, else the victim's), for the pvp mark, the recovery state and the record of the hit
        var clock = attacker is PlayerEntity clockOf ? clockOf.HitClock : (this as PlayerEntity)?.HitClock ?? default;
        if (attacker is PlayerEntity pvpHitter && this is PlayerEntity pvpStruck)
        {
            var there = blow || pvpHitter.Map == Map; // as above
            if (there) pvpHitter.NotePlayerFight();
            pvpStruck.NotePlayerFight();
            if (there) pvpHitter.NotePvpHit(clock);
            pvpStruck.NotePvpHit(clock);
        }

        (this as PlayerEntity)?.NoteAct(clock); // being hit counts as moving
        // S2-68: a hit given to a monster or a stone, or taken from one (also a blocked or dodged one), is taking part in a fight
        if (attacker is PlayerEntity hitter && this is MonsterEntity)
        {
            hitter.TookPart();
        }
        else if (this is PlayerEntity struck && attacker is MonsterEntity) struck.TookPart();

        var normal = damageType is EDamageType.NORMAL or EDamageType.NORMAL_RANGE;
        // a skill's hit (melee, range or magic) rolls the critical and the piercing hit at a lower rate than a normal one
        var skill = damageType is EDamageType.MELEE or EDamageType.RANGE or EDamageType.MAGIC;
        // the blow itself, also one that is blocked or dodged: he is not resting
        if ((normal || skill) && attacker is PlayerEntity swinger) swinger.NoteAttack(clock);
        if (damageType == EDamageType.MAGIC)
        {
            damage = (int)(damage * (100 + attacker!.GetPoint(EPoint.MAGIC_ATTACK_BONUS)) / 100f + 0.5f);
        }

        // the bonuses of the worn items that poison, stun or slow roll here: at a plain hit that has damage and at each shot, before a block or a dodge is known, and
        // a block does not cancel them. A hidden player is not afflicted; a dead one, one in a safe place and one who may not be hit were refused above
        if (normal && attacker is PlayerEntity afflicter && (damage > 0 || damageType == EDamageType.NORMAL_RANGE) && this is not PlayerEntity { Hidden: true })
        {
            (afflicter.Skills as Pallasite.Game.Skills.PlayerSkills)?.AfflictByBonus(this);
        }

        // S2-37: a normal melee hit can be blocked and a normal ranged one dodged, by the victim's point, before
        // anything else of the hit (docs/design/dodge-and-block.md). Rolled only with a point: no draw otherwise.
        var missFlag = damageType switch
        {
            EDamageType.NORMAL => EDamageFlags.BLOCKED,
            EDamageType.NORMAL_RANGE => EDamageFlags.DODGE,
            _ => default,
        };
        if (missFlag != default)
        {
            var chance = GetPoint(missFlag == EDamageFlags.BLOCKED ? EPoint.BLOCK : EPoint.DODGE);
            if (chance > 0 && Random.Next(1, 101) <= chance)
            {
                SendDamageInfo(attacker as PlayerEntity, 0, missFlag);
                return 0;
            }
        }

        // Fear (docs/design/berserk-fear.md): arrows miss the one who holds it; it and Berserk change the plain hits and arrows below
        var fear = normal && this is PlayerEntity fearful ? fearful.FearPercentNow() : 0;
        if (damageType == EDamageType.NORMAL_RANGE && fear > 0 && Random.Next(1, 101) <= fear)
        {
            SendDamageInfo(attacker as PlayerEntity, 0, EDamageFlags.DODGE);
            return 0;
        }

        // a boss that others hold up (docs/design/dungeon-pieces.md, P15), asked at this blow: it reads as a block, and it still turns on who hit
        if (this is MonsterEntity { AidedBy: { } held } && held.Shielded())
        {
            SendDamageInfo(attacker as PlayerEntity, 0, EDamageFlags.BLOCKED);
            return 0;
        }

        // a hit that lands (not one blocked or dodged) on a hidden player shows him before the damage goes out: an area, or a monster that strikes
        // around itself. Poison and burning go on without it
        if (this is PlayerEntity { Hidden: true } found && damageType is not (EDamageType.POISON or EDamageType.FIRE)) found.EndStealth();

        if (attacker is not null && TracesDamage(attacker)) SendDebugDamage(attacker, $"{attacker}->{this} Base Damage: {damage}");

        var isCritical = false;
        var isPenetrate = false;
        var reflectFrom = damage; // a plain melee hit is reflected from the damage so far, before the critical

        // a monster is critical, piercing and leaves something only with its plain hit (melee, arrow, bolt), never with its skills; its chances are not capped
        var monsterAttacker = attacker as MonsterEntity;
        var monsterStrikes = monsterAttacker is not null && (normal || monsterAttacker.Bolting);
        var rolls = monsterAttacker is null ? normal || skill : monsterStrikes;
        var capped = skill && !monsterStrikes;

        // the lovers' items work against monsters only; a hit of one with no pair reads nothing of them
        var lover = attacker is PlayerEntity { Marriage: not null } paired && this is MonsterEntity ? paired : null;
        var criticalPercentage = rolls ? (int)attacker!.GetPoint(EPoint.CRITICAL_PERCENTAGE) + (lover?.Lovers.Critical ?? 0) : 0;
        if (criticalPercentage > 0)
        {
            // Normal hits use the raw percentage, like the original; a skill's the soft cap
            if (capped) criticalPercentage = SoftCap(criticalPercentage);
            var resist = Resist(this, EPoint.RESIST_CRITICAL);
            criticalPercentage = Math.Max(0, criticalPercentage - resist);
            if (criticalPercentage > 0 && Random.Next(1, 101) <= (uint)criticalPercentage)
            {
                isCritical = true;
                damage *= 2;
                if (TracesDamage(attacker!)) SendDebugDamage(attacker!,
                    $"{attacker}->{this} Critical hit -> {damage} (effective% was {criticalPercentage})");
            }
        }

        var penetratePercentage = rolls ? attacker!.GetPoint(EPoint.PENETRATE_PERCENTAGE) + (uint)(lover?.Lovers.Pierce ?? 0) : 0;
        if (penetratePercentage > 0)
        {
            // BAL-14: the victim's resistance (items and the penetration resistance passive, one point) lowers a normal
            // hit's chance as it lowers a skill's
            penetratePercentage = PenetrateChance(penetratePercentage, GetPoint(EPoint.RESIST_PENETRATE), capped);
            if (Random.Next(1, 101) <= penetratePercentage)
            {
                isPenetrate = true;
                damage += DefenceOf(this, attacker!) / ((attacker as PlayerEntity)?.HitShares ?? 1);
                if (TracesDamage(attacker!)) SendDebugDamage(attacker!,
                    $"{attacker}->{this} Penetrate hit -> {damage} (percentage was {penetratePercentage})");
            }
        }

        // the steal takes its share of the damage after the critical and the piercing and before the percent steps below; the victim loses it on top of the damage
        long stolenLife = 0;
        long stolenSpirit = 0;
        if (normal && damage > 0 && attacker is PlayerEntity thief) thief.StealOfAHit(this, damage, out stolenLife, out stolenSpirit);

        if (normal)
        {
            // the bonuses of the plain hit and the shot, as the skills' (below): the attacker's after the critical and the piercing, the victim's cap at 99
            long plain = DamageBonus(attacker!, EPoint.NORMAL_HIT_DAMAGE_BONUS, EApplyType.NORMAL_HIT_DAMAGE_BONUS);
            if (plain != 0) damage = (int)Math.Clamp(damage * (100 + plain) / 100, 0, int.MaxValue); // no caps on bonuses: a large sum is real, and must not wrap
            var defend = GetPoint(EPoint.NORMAL_HIT_DEFEND_BONUS);
            if (defend != 0) damage = (int)(damage * (100 - Math.Min(99, (long)defend)) / 100);
        }

        if (skill)
        {
            // the bonus of the attacker's skills and the victim's defence against them
            long bonus = DamageBonus(attacker!, EPoint.SKILL_DAMAGE_BONUS, EApplyType.SKILL_DAMAGE_BONUS);
            if (bonus != 0) damage = (int)Math.Clamp(damage * (100 + bonus) / 100, 0, int.MaxValue);
            damage = (int)(damage * (100 - Math.Min(99, (long)GetPoint(EPoint.SKILL_DEFEND_BONUS))) / 100);
        }

        if (this is PlayerEntity { Marriage: not null } guarded && attacker is MonsterEntity && guarded.Lovers.Guard > 0) damage = (int)((long)damage * (100 - guarded.Lovers.Guard) / 100);

        // a hit from a skill can leave less than nothing (the defence of a melee skill): no healing from it
        damage = Math.Max(0, damage);

        if (this is MonsterEntity { AidedBy: { } aided }) damage = aided.Taken(damage, (MonsterEntity)this);
        if (monsterAttacker?.AidedBy is { } striking) damage = striking.Dealt(damage, monsterAttacker);

        // the states of a monster short of life and its death blow (docs/design/monster-states.md)
        if (damage > 1 && this is MonsterEntity { StoneSkinned: true }) damage /= 2; // a hit that did damage still does 1
        if (monsterAttacker is not null && this is PlayerEntity blown && damageType is not (EDamageType.POISON or EDamageType.FIRE))
        {
            damage = monsterAttacker.DeathBlow(blown, damage);
        }

        // Fear and Berserk, with the other percent steps: after the critical, the piercing and the steal (which take their share of the hit
        // itself), and before the mana shield, so the spirit takes its share of what really arrives. Only plain hits and arrows: not skills,
        // nor a monster's bolt (dealt as magic), poison or fire. Blessing is not here: its table row gives the defence against plain hits
        if (normal && this is PlayerEntity stance)
        {
            damage = StanceDamage(damage, stance.BerserkTakenNow(), fear);
        }

        var damageFlags = damageType is EDamageType.POISON ? EDamageFlags.POISON : EDamageFlags.NORMAL; // 1 = normal
        if (isCritical)
        {
            damageFlags |= EDamageFlags.CRITICAL;
        }

        if (isPenetrate)
        {
            damageFlags |= EDamageFlags.PIERCING;
        }

        var victimPlayer = this as PlayerEntity;
        var attackerPlayer = attacker as PlayerEntity;
        if (damage > 0 && victimPlayer is not null) damage -= victimPlayer.ShieldedByMana(damage); // the spirit takes its share (dark protection)
        if (attackerPlayer is not null) damage = attackerPlayer.ForeignMapDamage(damage, Map); // a player on a map of another kingdom does less, after the shield
        if (damage > 0 && victimPlayer is not null && attacker is MonsterEntity) victimPlayer.Worked(Math.Min(damage, Health)); // who holds the blows takes part: at most the life he had
        SendDamageInfo(attackerPlayer, damage, damageFlags);
        if (attackerPlayer is not null)
        {
            RecordHit(attackerPlayer, clock);
            if (damage > 0 && this is MonsterEntity)
            {
                attackerPlayer.Acted(); // a hit that did damage: not a miss, a block or a 0
                attackerPlayer.Worked(Math.Min(damage, Health));
                if (normal || skill) ((MonsterEntity)this).DrainSpiritOf(attackerPlayer); // a hit, not a tick of poison or what is reflected
            }

            // the damage and the life the steal takes on top are one tally, up to the life he had: a steal that makes the kill is the killing hit
            OnDamageDealt(attackerPlayer, Math.Min(damage + stolenLife, Health), damage + stolenLife >= Health);
        }

        if (isCritical) SendSpecialEffect(ESpecialEffect.CRITICAL);
        if (isPenetrate) SendSpecialEffect(ESpecialEffect.PENETRATE);

        // The life stops at 0: the client reads it unsigned (-15 showed as 4,294,967,281). What the overkill was is
        // not needed after this: the shares count the hit up to the life it had (OnDamageDealt, above)
        var before = Health;
        Health = Math.Max(0, before - damage - stolenLife);
        if (stolenSpirit > 0 && victimPlayer is not null && victimPlayer.Mana > 0)
        {
            var lost = Math.Min(stolenSpirit, victimPlayer.Mana);
            victimPlayer.Mana -= lost;
            victimPlayer.SendPointChange(EPoint.SP, -lost);
        }

        (attacker as MonsterEntity)?.NoteFight();
        if (Health > 0 && this is MonsterEntity { Watch: { } watch } watched) watch.Hurt(watched);
        if (damage > 0) OnHurt();
        // only the life moved: its own packet, not all the points (1 KB on each hit)
        victimPlayer?.SendPointChange(EPoint.HP, Health - before);

        // what comes after the damage, in this order (docs/design/item-bonuses.md, "One plain hit"): the attacker's steal and mana burn on the life the hit took, the spirit
        // the victim gets back, the afflictions of the attacker's bonuses, the reflection (last, so a reflected kill finds everything of this hit done)
        // steal, burn and the spirit when hit come from plain hits and shots only: not from skills, from the ticks of poison and fire, nor from a reflected hit
        if (normal && damage > 0 && attackerPlayer is not null) attackerPlayer.BonusesOfAHit(this, (int)Math.Min(damage, before)); // the burn is of the damage, not of what the steal took on top
        if (normal && damage > 0 && Health > 0) victimPlayer?.BonusesOfBeingHit();
        // only a hit that landed comes this far (a block or a dodge returned above)
        if (monsterStrikes && Health > 0 && victimPlayer is not null) monsterAttacker!.LeaveOnVictim(victimPlayer, (int)Math.Min(damage, before));
        // a plain melee hit reflects from the damage so far (before the critical); a magic one (reflect curse, ours) from the final damage
        var reflectBase = damageType == EDamageType.NORMAL ? reflectFrom : damage;
        if (damage > 0 && reflectBase > 0 && Health > 0 && victimPlayer is not null && attacker is Entity hitBy) victimPlayer.BonusesOfReflect(hitBy, damageType, reflectBase);

        foreach (var playerEntity in TargetedBy)
        {
            playerEntity.SendTarget();
        }

        if (Health <= 0)
        {
            // with nobody behind the last bite, a monster's kill is paid by its tally, to who is still there (our choice)
            var killer = attacker is null ? (this as MonsterEntity)?.DropOwner() : attackerPlayer;
            // with nobody there to pay it is still a death by a player's hand, so it may stand again
            Slayer = killer ?? (attacker is null && this is MonsterEntity ? LastAttacker : null);
            Die();
            if (Type != EEntityType.PLAYER && killer is not null && this is not MonsterEntity { NoKill: true })
            {
                // the alignment of a kill is the biggest damager's alone, not the killer's (read before the experience frees the table)
                var aligned = (this as MonsterEntity) is { } killed ? killed.KillOwner ?? killed.DropOwner() ?? killer : killer;
                killer.BonusesOfAKill();
                // a stone is hit by several groups at once: the kill is told to each of them (before the damage table is freed)
                var told = this is MonsterEntity { IsStone: true } stone && stone.RaiseKillToDamagers(killer, aligned);
                GiveKillExperience(killer);
                if (!IsStone) told = killer.RaiseKillToQuests(this, aligned);
                if (!told) aligned.RaiseOwnKillToQuests(this);
                if (this is not MonsterEntity { GivesNothing: true }) aligned.AddAlignment(AlignmentRules.MonsterKill((int)GetPoint(EPoint.LEVEL),
                    (int)aligned.GetPoint(EPoint.LEVEL), aligned.Alignment,
                    aligned.WearsTheFasterByKillItem));
                killer.FeatureEvents.MonsterKilled.Raise(new(killer, this));
            }
        }

        return damage;
    }

    /// <summary>The hit's <see cref="DamageInfo"/>, to the victim and the attacker when they are players</summary>
    private void SendDamageInfo(PlayerEntity? attacker, int damage, EDamageFlags flags)
    {
        var victim = this as PlayerEntity;
        if (victim is null && attacker is null) return;

        var damageInfo = new DamageInfo { Vid = Vid, Damage = damage, DamageFlags = flags };
        victim?.Connection.Send(damageInfo);
        // the number of a hit on a hidden player is not for the one who may not see him (poison he gave goes on counting)
        if (attacker is not null && attacker.Map == Map && (victim is null || victim.IsSeenBy(attacker))) attacker.Connection.Send(damageInfo);
    }

    /// <summary>
    /// S2-37: the effect of a critical or a penetration on this victim, to it (a player) and to the players in view.
    /// One packet object for all of them, as the attack broadcast.
    /// </summary>
    internal void SendSpecialEffect(ESpecialEffect effect) => SendToSight(new SpecialEffect { Effect = effect, Vid = Vid });

    /// <summary>One packet object to this entity (a player) and to the players who have it in view and may see it</summary>
    private protected void SendToSight<T>(T packet) where T : Pallasite.Networking.IPacketSerializable
    {
        (this as PlayerEntity)?.Connection.Send(packet);
        var owner = this as PlayerEntity ?? (this as HorseEntity)?.Owner; // a called horse is seen by who sees its owner
        var hidden = owner is { Hidden: true }; // one read of a flag before the loop
        foreach (var nearby in NearbyEntities)
        {
            if (nearby is IPlayerEntity player && (!hidden || owner!.IsSeenBy(player))) player.Connection.Send(packet);
        }
    }

    public virtual void Die()
    {
        Dead = true;
        ClearStatus();
    }

    public void AddNearbyEntity(IEntity entity)
    {
        _nearbyEntities.Add(entity);
        OnNewNearbyEntity(entity);
    }

    public void RemoveNearbyEntity(IEntity entity)
    {
        if (_nearbyEntities.Remove(entity))
        {
            OnRemoveNearbyEntity(entity);
        }
    }

    public void ForEachNearbyEntity(Action<IEntity> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        foreach (var entity in _nearbyEntities)
        {
            action(entity);
        }
    }
}
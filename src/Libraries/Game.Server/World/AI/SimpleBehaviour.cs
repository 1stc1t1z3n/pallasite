using System.Numerics;
using EnumsNET;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Game.World.AI;
using Pallasite.API.Packets;
using Pallasite.Core.Utils;
using Pallasite.Game.Extensions;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;


// the DI's Random: SecureRandom (crypto) in production, a seeded one in tests (S1-81)
#pragma warning disable CA5394
namespace Pallasite.Game.World.AI;

public class SimpleBehaviour : IBehaviour
{
    private readonly IMonsterManager _monsterManager;
    private readonly Random _random;
    private MonsterData? _proto;
    private IEntity? _entity;
    private MonsterEntity? _monster; // the same one, cast once
    private TimeSpan _nextMovementIn;
    private ServerTimestamp? _asleepSince;

    private int _spawnX;
    private int _spawnY;

    // when the next normal blow may land, on the world's clock: the wait runs by it, in a stun, on the way and with no target
    private TimeSpan _nextBlowAt;
    private int _lastAttackX;
    private int _lastAttackY;
    private ServerTimestamp? _lastAttackTime;
    private ServerTimestamp? _lastChangeAttackPositionTime;

    /// <summary>
    /// The target always has a line in the weights, 0 when it never hit (seen, given by a metin stone, a command), so a
    /// hit compares with the target's whoever set it. A line of 0 goes with the target it was made for: the next one is
    /// chosen by the weight, and a monster that forgot it sees whoever comes again. Setting a target (the same one too)
    /// holds the monster for <see cref="AggroOptions.HoldMs"/>
    /// </summary>
    public IEntity? Target
    {
        get => _target;
        set
        {
            if (_target is { } old && !ReferenceEquals(old, value) && _weights.TryGetValue(old.Vid, out var had) &&
                had == 0)
            {
                Forget(old.Vid);
            }

            if (value is not null)
            {
                _weights.TryAdd(value.Vid, 0);
                if (_entity?.Map is Map map) _heldUntil = map.Clock.Advance(TimeSpan.FromMilliseconds(_aggro.HoldMs));
            }

            _target = value;
            _monster?.Wake();
        }
    }

    private IEntity? _target;

    // walking home after giving up a target that was too long without a hit or too far from where it started: whoever
    // is in sight is not a target until it gets there or is hit, or the same player brings it back at once and the
    // two rules (the time and the distance from the last hit) start over
    private bool _returning;
    // the weight of each one who fought it (AggroOptions), apart from the damage that shares the drops and the experience
    private readonly Dictionary<uint, double> _weights = new();
    private readonly AggroOptions _aggro;
    private static readonly AggroOptions DefaultAggro = new();
    private ServerTimestamp? _heldUntil;
    // the highest weight anyone of this fight reached: another takes the target only by going over it
    private double _peak;
    private uint _peakVid; // who reached it, 0 when nobody
    private TimeSpan _stepIn;

    public bool IsAggressive { get; set; }
    public bool IsCoward { get; set; }

    private IEntity? _fleeTarget;
    private ServerTimestamp? _fleeUntil;
    private const long FLEE_DURATION_MS = 5000;
    private const int FLEE_DISTANCE = 1500;

    // mob idle wander
    private const int WANDER_MIN_MS = 10000, WANDER_MAX_MS = 20000, WANDER_MEAN_MS = (WANDER_MIN_MS + WANDER_MAX_MS) / 2;
    private const int MOVE_MIN_DISTANCE = 300;
    private const int MOVE_MAX_DISTANCE = 700;

    private const int MAX_POSITION_ATTEMPTS = 16;

    private const long RETURN_TIMEOUT_MS = 15000;
    private const double RETURN_DISTANCE = 5000; // return to spawn if last attack >50m away
    private const double FOLLOW_DISTANCE = 1000; // a follower further than 10 m from its leader goes to it
    private const double GIVE_UP_DISTANCE = 4000; // stop chase if target >40m away

    private const long CHANGE_ATTACK_POSITION_TIME_NEAR_MS = 10000;
    private const long CHANGE_ATTACK_POSITION_TIME_FAR_MS = 1000;
    private const double CHANGE_ATTACK_POSITION_DISTANCE = 100;

    private const double PREFERRED_ATTACK_RANGE_PERCENTAGE_RANGED = 0.8;
    private const double MAGIC_HIT_RANGE_PERCENTAGE = 1.15;
    private const double PREFERRED_ATTACK_RANGE_PERCENTAGE = 0.9;

    public SimpleBehaviour(IMonsterManager monsterManager, Random? random = null, AggroOptions? aggro = null)
    {
        _monsterManager = monsterManager;
        _random = random ?? SecureRandom.Instance;
        _aggro = aggro?.Snapshot() ?? DefaultAggro;
        _stepIn = TimeSpan.FromMilliseconds(_aggro.StepMs);
        CalculateNextMovement();
    }

    public void Init(IEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        _entity = entity;
        _monster = entity as MonsterEntity;

        _proto = _monsterManager.GetMonster(_entity.EntityClass);

        _spawnX = entity.PositionX;
        _spawnY = entity.PositionY;
        IsAggressive = _monster?.Proto.AiFlag.HasAnyFlags(EAiFlags.AGGRESSIVE) == true;
        IsCoward = _monster?.Proto.AiFlag.HasAnyFlags(EAiFlags.COWARD) == true;
        _lastAttackTime = null;
        _lastChangeAttackPositionTime = null;
    }

    private void CalculateNextMovement()
    {
        var delayMs = _random.Next(WANDER_MIN_MS, WANDER_MAX_MS);
        _nextMovementIn = TimeSpan.FromMilliseconds(delayMs);
    }

    private void MoveToRandomLocation(ServerTimestamp startAt)
    {
        if (_entity is null) return;

        var leash = _aggro.WanderRadius;
        for (var attempt = 0; attempt < MAX_POSITION_ATTEMPTS; attempt++)
        {
            var distance = _random.Next(MOVE_MIN_DISTANCE, MOVE_MAX_DISTANCE + 1);
            var (angleDx, angleDy) = MathUtils.GetDeltaByDegree(_random.Next(0, 360));

            var delta = new Vector2((float)(distance * angleDx), (float)(distance * angleDy));
            var to = _entity.Position() + delta;
            if (leash > 0 && Vector2.DistanceSquared(to, new Vector2(_spawnX, _spawnY)) > (double)leash * leash) continue; // round the place where it was put

            if (TryGoto(to, startAt))
            {
                return;
            }
        }

        if (leash <= 0 || Vector2.DistanceSquared(_entity.Position(), new Vector2(_spawnX, _spawnY)) <= (double)leash * leash / 4) return; // inside the half: it stays
        // none of the steps fits (it stands at the edge of the circle, or outside it): a place inside, round where it was put
        for (var attempt = 0; attempt < MAX_POSITION_ATTEMPTS; attempt++)
        {
            var distance = _random.Next(0, leash / 2 + 1);
            var (angleDx, angleDy) = MathUtils.GetDeltaByDegree(_random.Next(0, 360));
            if (TryGoto(new Vector2((float)(_spawnX + distance * angleDx), (float)(_spawnY + distance * angleDy)), startAt)) return;
        }
    }

    /// <summary>
    /// Moves the monster in attack range to the given target
    /// </summary>
    /// <param name="target"></param>
    /// <param name="ctx"></param>
    private void MoveTo(IEntity target, TickContext ctx)
    {
        if (_entity is null || _proto is null) return;

        // We're moving to a distance of half of our attack range so we do not have to directly move again
        // TODO: predict target movement (speed/heading) before selecting the approach point
        double directionX = target.PositionX - _entity.PositionX;
        double directionY = target.PositionY - _entity.PositionY;
        var directionLength = Math.Sqrt(directionX * directionX + directionY * directionY);

        var minDistance = GetPreferredApproachDistance();
        if (directionLength <= minDistance) return;

        directionX /= directionLength;
        directionY /= directionLength;

        if (_monster is { Rank: < EMonsterLevel.BOSS } &&
            ShouldChangeAttackPosition(directionLength, ctx))
        {
            if (TryChangeAttackPosition(target, directionLength, minDistance, ctx.Timestamp))
            {
                return;
            }
        }

        var baseRange = Math.Max(_proto.AttackRange * 0.75, 50);

        var targetDelta = new Vector2((float)(directionX * baseRange), (float)(directionY * baseRange));
        if (TryGoto(target.Position() + targetDelta, ctx.Timestamp))
        {
            return;
        }

        var stepDelta = new Vector2((float)(directionX * (directionLength - minDistance)),
            (float)(directionY * (directionLength - minDistance)));
        TryGoto(target.Position() + stepDelta, ctx.Timestamp);
    }

    private void FleeFrom(IEntity threat, TickContext ctx)
    {
        if (_entity is null) return;

        double dx = _entity.PositionX - threat.PositionX;
        double dy = _entity.PositionY - threat.PositionY;
        var dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist < 1) { dx = 1; dist = 1; }

        dx /= dist;
        dy /= dist;

        TryGoto(_entity.Position() + new Vector2((float)(dx * FLEE_DISTANCE), (float)(dy * FLEE_DISTANCE)),
            ctx.Timestamp);
    }

    /// <summary>
    /// S2-02: when an idle monster has something to do again, if nothing happens to it before: its next random step.
    /// Null while it is in a fight, runs away or still remembers who hit it. The next <see cref="Update"/> counts the
    /// time in between, so the step comes when it would have come with an update on every tick.
    /// </summary>
    internal ServerTimestamp? SleepUntil(TickContext ctx)
    {
        if (_entity?.State != EEntityState.MOVING) _returning = false; // it got there
        if (Target is not null || _fleeTarget is not null || _weights.Count > 0) return null;
        if (IsAggressive && FindAggroTarget() is not null) return null; // the next Update takes it
        _asleepSince = ctx.Timestamp;
        return ctx.Advance(_nextMovementIn);
    }

    /// <summary>Its random steps do not have to bring it back: it stands round the place where it was put (<see cref="AggroOptions.WanderRadius"/>)</summary>
    internal bool InsideLeash => _entity is not null && (_aggro.WanderRadius <= 0 ||
        Vector2.DistanceSquared(_entity.Position(), new Vector2(_spawnX, _spawnY)) <= (double)_aggro.WanderRadius * _aggro.WanderRadius);

    /// <summary>The steps nobody saw are not made up for: the next one is anywhere in the time between two, as it is for a monster met by chance</summary>
    internal ServerTimestamp WanderAgain(TickContext ctx)
    {
        _nextMovementIn = TimeSpan.FromMilliseconds(_random.Next(0, WANDER_MEAN_MS));
        _asleepSince = ctx.Timestamp;
        return ctx.Advance(_nextMovementIn);
    }

    public void Update(TickContext ctx)
    {
        if (_entity is null || _proto is null)
        {
            return;
        }

        if (_asleepSince is { } since)
        {
            _nextMovementIn -= ctx.ElapsedSince(since) - ctx.Delta; // this tick's own is counted below, as always
            _asleepSince = null;
        }

        if (_returning && _entity.State != EEntityState.MOVING) _returning = false; // it got there

        // Coward flee takes priority over normal combat
        if (_fleeTarget is not null)
        {
            var fleeDone = _fleeUntil.HasValue && ctx.ElapsedSince(_fleeUntil.Value) > TimeSpan.FromMilliseconds(FLEE_DURATION_MS);
            var threatGone = _fleeTarget.Dead || _fleeTarget.Map != _entity.Map;
            if (fleeDone || threatGone)
            {
                _fleeTarget = null;
                _fleeUntil = null;
                TryGoto(new Vector2(_spawnX, _spawnY), ctx.Timestamp);
            }
            else if (_entity.State == EEntityState.IDLE)
            {
                FleeFrom(_fleeTarget, ctx);
            }
            return;
        }

        if (Target is not null && _monster is { FightsSpecially: true, Proto.SummonId: not 0, Dead: false } caller) caller.TryCallHelper(ctx, Target);

        if (Target is not null)
        {
            var targetLost = Gone(Target);
            var tooLong = false; // gave up by the time rule: it walks back to where it was last hit
            var follower = FollowedLeader();

            if (follower is not null)
            {
                // in a group only the leader decides: a follower lets go of its target when the leader has none
                if (!targetLost && follower.Behaviour is SimpleBehaviour { Target: null }) targetLost = true;
            }
            else
            {
                if (!targetLost && TooFar(Target))
                {
                    targetLost = true; // too far: it forgets the target and stays where it is
                }

                if (!targetLost && _lastAttackTime.HasValue &&
                    ctx.ElapsedSince(_lastAttackTime.Value) > TimeSpan.FromMilliseconds(RETURN_TIMEOUT_MS))
                {
                    // 15 s without being hit: it gives up when it is far from where it was last hit; one that cannot
                    // move gives up when the target is out of its reach
                    var far = RETURN_DISTANCE <= MathUtils.Distance(_entity.PositionX, _entity.PositionY, _lastAttackX, _lastAttackY);
                    if (far || (_proto.MoveSpeed == 0 && HitRange < _entity.DistanceTo(Target)))
                    {
                        targetLost = true;
                        tooLong = true;
                    }
                }
            }

            if (targetLost)
            {
                // TODO: (but not here) restore aggro if mob is from metin stone and stone is attacked again
                // Switch to next target if available
                Forget(Target.Vid);
                Target = NextTarget();
                // given up by time: a next one it would drop at once is dropped here, or the walk back would be lost with it
                while (tooLong && Target is { } next && (Gone(next) || TooFar(next)))
                {
                    Forget(next.Vid);
                    Target = NextTarget();
                }

                if (Target is null) EndTheFight();

                if (Target is null)
                {
                    _lastAttackTime = null;
                    ResetChangeAttackPositionTimer(ctx);
                    // only for the time rule, back to the place of the last hit (the birth place when never hit); a target
                    // that died, left or was too far is just forgotten. The followers of a group go to their leader
                    if (tooLong)
                    {
                        _returning = TryGoto(new Vector2(_lastAttackX, _lastAttackY), ctx.Timestamp) && _entity.State == EEntityState.MOVING;
                    }
                    else if (follower is not null && MathUtils.Distance(_entity.PositionX, _entity.PositionY, follower.PositionX, follower.PositionY) > FOLLOW_DISTANCE)
                    {
                        TryGoto(follower.Position(), ctx.Timestamp);
                    }
                }
            }

            // a skill (docs/design/monsters/monster-skills.md): while it runs the monster stands; else it is tried at an attack's moment
            if (_monster?.Moves is { Holding: true }) { } // a boss's move (P17): it stands
            else if (Target is not null && _monster is { FightsSpecially: true, Skills: { } skills, Moves: not { PlainBlows: false } } && SkillHolds(skills, Target, ctx)) { }
            // the target's weight falls only while the monster goes after it (or wants to and cannot: no way to it):
            // the step is in those two branches only, and a monster that stands in reach goes the way it always did
            else if (Target is not null)
            {
                if (_entity.State == EEntityState.MOVING)
                {
                    Chase(ctx);
                    // Check if current movement goal is in attack range of our target
                    var movementDistance = MathUtils.Distance(_entity.TargetPositionX, _entity.TargetPositionY,
                        Target.PositionX, Target.PositionY);
                    if (movementDistance > _proto.AttackRange)
                    {
                        MoveTo(Target, ctx);
                    }
                }
                else
                {
                    // Check if we can potentially attack or not; the step may give the monster to one in reach
                    var outOfReach = HitRange < _entity.DistanceTo(Target);
                    if (outOfReach && Chase(ctx)) outOfReach = HitRange < _entity.DistanceTo(Target);
                    // in reach and about to hit: what its life has come to begins (before a skill or the hit)
                    if (!outOfReach && _monster is { FightsSpecially: true } && _nextBlowAt <= ctx.TotalElapsed) _monster.EnterStates();
                    if (outOfReach)
                    {
                        MoveTo(Target, ctx);
                    }
                    else
                    {
                        var now = ctx.TotalElapsed;
                        if (_nextBlowAt <= now && _monster?.Moves is not { PlainBlows: false })
                        {
                            Attack(Target, ctx);
                            var interval = _monster?.AttackInterval ?? MonsterEntity.DefaultAttackInterval;
                            // a late tick keeps the pace; a stall longer than a whole interval gives one hit, not a burst
                            _nextBlowAt += interval;
                            if (_nextBlowAt <= now) _nextBlowAt = now + interval;
                        }
                    }
                }
            }
        }

        // the random step only with no target, as the original's idle state: in a fight it walked off from the one
        // hitting it every 10-20 s, out of the reach of the hits
        if (Target is null && _entity.State == EEntityState.IDLE)
        {
            _nextMovementIn -= ctx.Delta;

            if (_nextMovementIn <= TimeSpan.Zero)
            {
                // Move to random location
                MoveToRandomLocation(ctx.Timestamp);
                CalculateNextMovement();
            }
        }

        // the end of every update that runs, as a monster that is not asleep (Map.UpdateView does it for the ones
        // that are): the player that came near, or the monster that walked to it. One it just gave up on is not
        // taken again at once: it is out of the sight, or the monster is going home (_returning)
        if (Target is null && IsAggressive)
        {
            var seen = FindAggroTarget();
            if (seen is not null) Aggro(seen);
        }
    }

    // a hidden one is lost, as when he is out of sight
    private bool Gone(IEntity target) => target.Dead || target.Map != _entity!.Map || target is PlayerEntity { Hidden: true };

    private bool TooFar(IEntity target) =>
        GIVE_UP_DISTANCE <= MathUtils.Distance(_entity!.PositionX, _entity.PositionY, target.PositionX, target.PositionY);

    /// <summary>Called from afar (the Bravery Cape): only one with nothing to do comes; a fight, a flight or a coward's way stays as it is</summary>
    internal void Lure(IEntity player)
    {
        if (IsCoward || Target is not null || _fleeTarget is not null || _weights.Count > 0) return;
        _returning = false;
        Aggro(player);
    }

    /// <summary>
    /// A target taken by sight, with no hit before: the time and the place the two rules of Update (15 s without a
    /// hit with the target out of reach, 5000 from where the last one was) count from
    /// </summary>
    private void Aggro(IEntity player)
    {
        if (_entity?.Map is not Map map) return;
        _lastAttackTime = map.Clock.Now;
        _lastAttackX = _spawnX; // never hit: the place it was born
        _lastAttackY = _spawnY;
        Target = player;
        // the group attacks as one: a follower that sees a player the leader does not gives him to the leader, who decides for the group
        // (or the follower would let go of him at its next update, and take him again, over and over); not while the leader walks home
        if (FollowedLeader()?.Behaviour is SimpleBehaviour { Target: null, _returning: false, _fleeTarget: null } leader) leader.Aggro(player);
    }

    /// <summary>
    /// Sends the entity to <paramref name="destination"/> when it is a place it can walk to. A destination off the
    /// map (negative included) is refused like a blocked one, as the original does.
    /// </summary>
    private bool TryGoto(Vector2 destination, ServerTimestamp startAt)
    {
        if (_entity is null)
        {
            return false;
        }

        // checked before any uint conversion: Coordinates throws on a negative value
        if (!(destination.X >= 0 && destination.Y >= 0 && destination.X <= int.MaxValue && destination.Y <= int.MaxValue))
        {
            return false;
        }

        var target = new Coordinates((uint)destination.X, (uint)destination.Y);

        if (_entity.Map is { } map && !map.IsPositionInside((int)target.X, (int)target.Y))
        {
            return false;
        }

        if (_entity.Map is not Map localMap)
        {
            _entity.Goto((int)target.X, (int)target.Y, startAt);
            return true;
        }

        if (localMap.IsAttr(target, EMapAttributes.BLOCK | EMapAttributes.OBJECT))
        {
            return false;
        }

        if (_entity.IsAttrOnStraightPathTo(target, EMapAttributes.BLOCK | EMapAttributes.OBJECT))
        {
            return false;
        }

        _entity.Goto((int)target.X, (int)target.Y, startAt);
        return true;
    }

    private bool TryChangeAttackPosition(IEntity target, double currentDistance, double approachDistance,
        ServerTimestamp now)
    {
        if (_entity is null)
        {
            return false;
        }

        _lastChangeAttackPositionTime = now;

        var rotationFromTarget = MathUtils.Rotation(_entity.PositionX - target.PositionX,
            _entity.PositionY - target.PositionY);

        for (var attempt = 0; attempt < MAX_POSITION_ATTEMPTS; attempt++)
        {
            double angle;
            if (currentDistance < 500.0)
            {
                // apply a slight rotation by summing two random numbers (statistically they should be close)
                angle = rotationFromTarget + _random.Next(-90, 91) +
                        _random.Next(-90, 91);
            }
            else
            {
                angle = _random.Next(0, 360);
            }

            var (angleDx, angleDy) = MathUtils.GetDeltaByDegree(angle);
            var delta = new Vector2((float)(approachDistance * angleDx), (float)(approachDistance * angleDy));

            if (TryGoto(target.Position() + delta, now))
            {
                return true;
            }
        }

        return false;
    }

    private bool ShouldChangeAttackPosition(double currentDistance, TickContext ctx)
    {
        if (_monster is not { } mob)
        {
            return true;
        }

        TimeSpan changeInterval;
        if (currentDistance > CHANGE_ATTACK_POSITION_DISTANCE + mob.Proto.AttackRange)
        {
            changeInterval = TimeSpan.FromMilliseconds(CHANGE_ATTACK_POSITION_TIME_FAR_MS);
        }
        else
        {
            changeInterval = TimeSpan.FromMilliseconds(CHANGE_ATTACK_POSITION_TIME_NEAR_MS);
        }

        return ctx.ElapsedSince(_lastChangeAttackPositionTime) > changeInterval;
    }

    /// <summary>
    /// How far from its target the monster hits: its range, and for a magic one 115 % of it (it walks in to 80 %, <see cref="GetPreferredApproachDistance"/>,
    /// and hits from where it stands up to this). The other battle types hit at their range as before
    /// </summary>
    private double HitRange => _proto is { BattleType: EBattleType.MAGIC } p ? p.AttackRange * MAGIC_HIT_RANGE_PERCENTAGE : _proto?.AttackRange ?? 0;

    private double GetPreferredApproachDistance()
    {
        if (_proto is null)
        {
            return 0;
        }

        var multiplier = _proto.BattleType switch
        {
            EBattleType.RANGE
                or EBattleType.MAGIC =>
                PREFERRED_ATTACK_RANGE_PERCENTAGE_RANGED, // archers and wizards attack from 80% of their range
            _ => PREFERRED_ATTACK_RANGE_PERCENTAGE
        };
        return _proto.AttackRange * multiplier;
    }

    private void ResetChangeAttackPositionTimer(TickContext ctx)
    {
        _lastChangeAttackPositionTime =
            ctx.Rewind(TimeSpan.FromMilliseconds(CHANGE_ATTACK_POSITION_TIME_NEAR_MS));
    }

    // the moment of an attack reaches this much further for a skill than for the plain hit
    private const double SkillReach = 1.15;
    private TimeSpan _triedFor = TimeSpan.MinValue; // the moment the skills were last asked for: one draw for each attack

    private bool SkillHolds(MonsterSkillCaster skills, IEntity target, TickContext ctx)
    {
        if (!skills.Casting)
        {
            if (_nextBlowAt > ctx.TotalElapsed || _triedFor == _nextBlowAt || HitRange * SkillReach < _entity!.DistanceTo(target)) return false;
            _triedFor = _nextBlowAt;
            _monster!.EnterStates(); // an attack's moment: what its life has come to begins before the skill
            if (!skills.TryStart(ctx)) return false;
            _entity!.Stop();
        }

        // the next attack waits a whole interval after the skill's last hit
        _nextBlowAt = ctx.TotalElapsed + _monster!.AttackInterval;
        return true;
    }

    private void Attack(IEntity victim, TickContext ctx)
    {
        if (_monster is not { } monster)
        {
            return;
        }

        monster.Rotation =
            (float)MathUtils.Rotation(victim.PositionX - monster.PositionX, victim.PositionY - monster.PositionY);

        monster.Attack(victim);

        // Send attack packet
        var packet = new CharacterMoveOut
        {
            MovementType = CharacterMovementType.ATTACK,
            Rotation = (byte)(monster.Rotation / 5),
            Vid = monster.Vid,
            PositionX = monster.PositionX,
            PositionY = monster.PositionY,
            Time = ServerClock.WireMilliseconds(ctx.TotalElapsed)
        };
        foreach (var entity in monster.NearbyEntities)
        {
            if (entity is PlayerEntity player)
            {
                player.Connection.Send(packet);
            }
        }
    }

    /// <summary>The leader of this monster's group when it is a follower (the first of the group that is alive), else null</summary>
    private MonsterEntity? FollowedLeader()
    {
        if (_monster is not { Group: { } group } self) return null;
        foreach (var member in group.Monsters)
        {
            if (member.Dead) continue;
            return ReferenceEquals(member, self) ? null : member;
        }

        return null;
    }

    /// <summary>Walking back after giving up a fight: it, or the leader of its group, which the followers wait for</summary>
    private bool Returning => _returning || FollowedLeader()?.Behaviour is SimpleBehaviour { _returning: true };

    private IEntity? NextTarget()
    {
        if (_entity is null) return null;

        IEntity? target = null;
        double maxDamage = 0;
        foreach (var (vid, damage) in _weights)
        {
            if (damage > maxDamage)
            {
                var attacker = _entity.Map?.GetEntity(vid);
                if (attacker is null)
                {
                    Forget(vid); // gone from the map
                    continue;
                }

                if (attacker is PlayerEntity { ReviveProtected: true } or PlayerEntity { Hidden: true }) continue; // just up on the spot, or hidden: kept, not taken

                target = attacker;
                maxDamage = damage;
            }
        }

        return target;
    }

    public void TookDamage(IEntity? attacker, uint damage) => TookDamage(attacker, EDamageType.NONE, damage);

    public void TookDamage(IEntity? attacker, EDamageType damageType, uint damage)
    {
        if (attacker is null) return; // nobody to turn on
        Hurt(attacker, damage * FactorOf(damageType));
    }

    /// <summary>Another of its group was hit: a share of that weight, not passed on again</summary>
    internal void TookShare(IEntity attacker, EDamageType damageType, uint damage, bool leaderHit)
    {
        ArgumentNullException.ThrowIfNull(attacker);
        Hurt(attacker, damage * FactorOf(damageType) / (leaderHit ? _aggro.LeaderShareDivisor : _aggro.MemberShareDivisor));
    }

    private double FactorOf(EDamageType damageType) => damageType switch
    {
        EDamageType.NORMAL_RANGE => _aggro.RangedHitFactor,
        EDamageType.MAGIC => _aggro.MagicFactor,
        EDamageType.RANGE => _aggro.RangedSkillFactor,
        _ => 1,
    };

    /// <summary>Removes the line of <paramref name="vid"/>; when it held the highest, the highest is of those left</summary>
    internal void Forget(uint vid)
    {
        if (!_weights.Remove(vid) || vid != _peakVid) return;
        (_peak, _peakVid) = (0, 0);
        foreach (var (other, weight) in _weights)
        {
            if (weight > _peak) (_peak, _peakVid) = (weight, other);
        }
    }

    /// <summary>No target and nobody to follow: the fight is over, nothing of it stays (the monster can sleep again)</summary>
    private void EndTheFight()
    {
        _weights.Clear();
        (_peak, _peakVid) = (0, 0);
        _monster?.EndHelperFight();
        _monster?.EndStates();
    }

    /// <summary>The weight of <paramref name="vid"/> in this fight, for the tests</summary>
    internal double WeightOf(uint vid) => _weights.GetValueOrDefault(vid);

    private bool Held => _heldUntil is { } until && _entity?.Map is Map map && map.Clock.Now < until;

    private void Hurt(IEntity attacker, double weight)
    {
        if (_entity is null) return;

        if (IsCoward)
        {
            _fleeTarget = attacker;
            _fleeUntil = (_entity.Map as Map)!.Clock.Now;
            Target = null; // which also wakes it, to run
            return;
        }

        _returning = false;
        _lastAttackTime = (_entity.Map as Map)!.Clock.Now;
        _lastAttackX = _entity.PositionX;
        _lastAttackY = _entity.PositionY;

        var isTarget = ReferenceEquals(attacker, _target);
        if (isTarget) weight *= _aggro.TargetFactor;
        // the one who reached the highest left the map: the highest is of those who are left (before this hit)
        if (_peakVid != 0 && _peakVid != attacker.Vid && _entity.Map?.GetEntity(_peakVid) is null) Forget(_peakVid);
        var now = _weights.GetValueOrDefault(attacker.Vid) + weight;
        _weights[attacker.Vid] = now;
        var over = now > _peak;
        if (over) (_peak, _peakVid) = (now, attacker.Vid);

        if (_target?.Map != _entity.Map)
        {
            Target = attacker;
            return;
        }

        // the one place a hit takes the monster from its target
        if (!isTarget && over && !Held) Target = attacker;
    }

    /// <summary>
    /// The clock of the chase: the steps of the time that passed at once, whatever the tick rate, then one look for the
    /// heaviest. True when it gave the monster to another
    /// </summary>
    private bool Chase(TickContext ctx)
    {
        _stepIn -= ctx.Delta;
        if (_stepIn > TimeSpan.Zero) return false;
        var step = TimeSpan.FromMilliseconds(_aggro.StepMs);
        var steps = 1 + (-_stepIn).Ticks / step.Ticks;
        _stepIn += step * steps;
        return Step(steps);
    }

    /// <summary>
    /// Steps of a chase: at each the target's weight falls by its level / <see cref="AggroOptions.DecayLevelDivisor"/> +
    /// <see cref="AggroOptions.DecayFlat"/>, never under 0; when it fell under another's who is alive and near, the
    /// heaviest of them takes the monster
    /// </summary>
    private bool Step(long steps)
    {
        if (_target is not { } target || _entity?.Map is not Map map) return false;
        var weight = Math.Max(0, _weights.GetValueOrDefault(target.Vid) -
                                 steps * ((int)target.GetPoint(EPoint.LEVEL) / _aggro.DecayLevelDivisor + _aggro.DecayFlat));
        _weights[target.Vid] = weight;
        if (Held) return false;

        IEntity? heaviest = null;
        foreach (var (vid, other) in _weights)
        {
            if (other <= weight || vid == target.Vid) continue;
            var found = map.GetEntity(vid);
            if (found is null)
            {
                Forget(vid); // gone from the map
                continue;
            }

            if (found is not { Dead: false } entity || entity is PlayerEntity { ReviveProtected: true } or PlayerEntity { Hidden: true } ||
                MathUtils.Distance(_entity.PositionX, _entity.PositionY, entity.PositionX, entity.PositionY) > _aggro.SwitchRange)
            {
                continue;
            }

            heaviest = entity;
            weight = other;
        }

        if (heaviest is null) return false;
        Target = heaviest;
        return true;
    }

    /// <summary>
    /// The first living player of its view inside the aggressive sight of the mob_proto, when it has nobody to fight.
    /// The sight stays under the distance a chase is given up at, or it would take the target back and give it up
    /// again on every tick.
    /// </summary>
    private IEntity? FindAggroTarget()
    {
        if (_entity is null || _proto is null || Target is not null || _fleeTarget is not null || Returning)
        {
            return null;
        }

        foreach (var candidate in _entity.NearbyEntities)
        {
            if (IsInAggressiveSight(candidate)) return candidate;
        }

        return null;
    }

    /// <summary>From how far an aggressive monster sees a player, in game units</summary>
    internal static int SightOf(MonsterData monster) =>
        (int)Math.Min(monster.AggressiveSight, GIVE_UP_DISTANCE - 1); // 0 sees nobody: it never attacks first, as the classic

    private bool IsInAggressiveSight(IEntity entity)
    {
        if (_entity is null || _proto is null || entity is not IPlayerEntity || entity.Dead) return false;
        if (entity is PlayerEntity { ReviveProtected: true } or PlayerEntity { Hidden: true }) return false; // just up on the spot (S1-145), or hidden: not noticed
        if (entity is PlayerEntity fearful && fearful.Frightens(_proto)) return false; // Fear (docs/design/combat/berserk-fear.md)
        if (entity is PlayerEntity { UnseenByMonsters: true }) return false; // they do not start on him; one he strikes still strikes back

        var sight = SightOf(_proto);
        if (sight == 0) return false;
        long dx = entity.PositionX - _entity.PositionX, dy = entity.PositionY - _entity.PositionY;
        return dx * dx + dy * dy <= (long)sight * sight;
    }

    public void OnNewNearbyEntity(IEntity entity) => LookAt(entity);

    /// <summary>A player appeared or moved in its view</summary>
    internal void LookAt(IEntity player)
    {
        if (IsAggressive && Target is null && _fleeTarget is null && !Returning && IsInAggressiveSight(player))
        {
            Aggro(player);
        }
    }
}

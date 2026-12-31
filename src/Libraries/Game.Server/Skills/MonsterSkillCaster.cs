using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Core.Utils;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

#pragma warning disable CA5394 // the DI's Random: SecureRandom (crypto) in production, a fixed one in tests

namespace Pallasite.Game.Skills;

/// <summary>
/// The skills of one monster (docs/design/monsters/monster-skills.md), one or two, tried in their order at the moment of an attack. A use shows the motion to the players
/// in view; its hits land later, each at a point fixed at the start, straight ahead of the monster: whoever has stepped aside is not hit. Each skill has its own
/// cooldown and a new monster has all ready. All on the tick, no I/O, no draw but from the monster's (the map's) random.
/// </summary>
internal sealed class MonsterSkillCaster
{
    private readonly record struct Blow(TimeSpan At, int Distance, int Radius);

    private sealed class Ready(SkillData skill, int level, MonsterSkillRow row)
    {
        public readonly SkillData Skill = skill;
        public readonly SkillProgram Program = SkillProgram.For(skill);
        public readonly MonsterSkillRow Row = row;
        public readonly int Level = level, Slot = Math.Clamp(row.Slot, 0, 4), Chance = Math.Clamp(row.ChancePercent, 0, 100);
        public readonly double Stun = MonsterSkillsOptions.Bounded(row.StunSeconds, 0, 10, 0);
        public TimeSpan Cooldown;
        public Blow[] Blows = [];
        public ServerTimestamp? UsedAt;
    }

    private readonly MonsterEntity _boss;
    private readonly MonsterSkillsOptions _options;
    private readonly TimeSpan _pushCooldown;
    private readonly List<Ready> _skills = [];
    private readonly List<PlayerEntity> _victims = [];
    private Ready? _casting; // a skill with hits still to land
    private ServerTimestamp _castAt;
    private int _next; // the next of its hits
    private int _originX, _originY;
    private double _aheadX, _aheadY;

    internal MonsterSkillCaster(MonsterEntity boss, SkillData skill, int level, MonsterSkillRow row, MonsterSkillsOptions options,
        TimeSpan? motionHit)
    {
        (_boss, _options) = (boss, options);
        _pushCooldown = TimeSpan.FromSeconds(Math.Clamp(options.PushCooldownSeconds, 0, 60));
        Add(skill, level, row, motionHit);
    }

    /// <summary>One more skill, tried after those it has</summary>
    internal void Add(SkillData skill, int level, MonsterSkillRow row, TimeSpan? motionHit)
    {
        var ready = new Ready(skill, level, row);
        var at = new SkillFormulaVariables { K = Power(skill, level), Lv = level };
        // what comes from the data (a formula, a motion file) is kept inside the bounds, and a NaN or an infinity takes the fallback
        double? seconds = row.CooldownSeconds > 0 ? row.CooldownSeconds
            : CompiledFormula.TryCompile(skill.CooldownPoly) is { } poly && poly.TryEvaluate(at, _boss.Random, out var value) && value > 0 ? value : null;
        ready.Cooldown = TimeSpan.FromSeconds(MonsterSkillsOptions.Bounded(seconds, MonsterSkillsOptions.MinCooldownSeconds, MonsterSkillsOptions.MaxCooldownSeconds,
            Math.Clamp(_options.FallbackCooldownSeconds, MonsterSkillsOptions.MinCooldownSeconds, MonsterSkillsOptions.MaxCooldownSeconds)));
        var warning = TimeSpan.FromSeconds(MonsterSkillsOptions.Bounded(row.WarningSeconds, 0, MonsterSkillsOptions.MaxWarningSeconds, 0));
        var fallback = Math.Clamp(_options.FallbackWarningSeconds, MonsterSkillsOptions.MinWarningSeconds, MonsterSkillsOptions.MaxWarningSeconds);
        ready.Blows = row.Hits.Count > 0
            ? [.. row.Hits.Select(h => new Blow(warning + TimeSpan.FromSeconds(h.DelaySeconds), h.Distance, h.Radius)).OrderBy(b => b.At)]
            :
            [
                new Blow(warning + TimeSpan.FromSeconds(MonsterSkillsOptions.Bounded(motionHit?.TotalSeconds,
                    MonsterSkillsOptions.MinWarningSeconds, MonsterSkillsOptions.MaxWarningSeconds, fallback)), 0, (int)skill.SplashRange)
            ];
        _skills.Add(ready);
    }

    /// <summary>The skill's power at a level: as a class skill's (<see cref="SkillFormula.ClassSkillK"/>)</summary>
    internal static double Power(SkillData skill, int level) => SkillFormula.ClassSkillK(level, Math.Max(1, (int)skill.MaxLevel));

    internal TimeSpan CooldownOf(int index) => _skills[index].Cooldown;
    internal TimeSpan HitAfter(int index, int hit) => _skills[index].Blows[hit].At;

    /// <summary>Whether a skill has hits still to land</summary>
    internal bool Casting => _casting is not null;

    /// <summary>
    /// Asked at a moment of attack: the first skill that is ready and wins its draw starts. True when one did, or one is still running
    /// </summary>
    internal bool TryStart(TickContext ctx)
    {
        if (_casting is not null) return true;
        if (_boss.Dead || _boss.IsStunned) return false;
        foreach (var skill in _skills)
        {
            if (skill.UsedAt is { } used && ctx.ElapsedSince(used) < skill.Cooldown) continue;
            if (skill.Chance < 100 && _boss.Random.Next(1, 101) > skill.Chance) continue;
            (_casting, _castAt, _next, skill.UsedAt) = (skill, ctx.Timestamp, 0, ctx.Timestamp);
            Announce(skill, ctx);
            return true;
        }

        return false;
    }

    /// <summary>Once a tick for the monster: the hits whose time has come. One that finds it stunned or dead is lost</summary>
    internal void Tick(TickContext ctx)
    {
        while (_casting is { } skill && ctx.ElapsedSince(_castAt) >= skill.Blows[_next].At)
        {
            if (!_boss.Dead && !_boss.IsStunned && _boss.Map is not null) Land(skill, skill.Blows[_next], ctx);
            if (++_next >= skill.Blows.Length) _casting = null;
        }
    }

    private bool Victim(IEntity other, int x, int y, int radius) =>
        other is PlayerEntity { Dead: false, Invisible: false } player && player.Map == _boss.Map && !Entity.InSafeZone(_boss, player) &&
        MathUtils.DistanceApprox(player.PositionX - x, player.PositionY - y) <= radius;

    /// <summary>The motion of the skill to the players in view, before the blow: the client plays it (the slot is its argument)</summary>
    private void Announce(Ready skill, TickContext ctx)
    {
        var target = _boss.Target;
        (_originX, _originY, _aheadX, _aheadY) = (_boss.PositionX, _boss.PositionY, 0, 0);
        if (target is not null)
        {
            double dx = target.PositionX - _originX, dy = target.PositionY - _originY, length = Math.Sqrt(dx * dx + dy * dy);
            if (length > 0) (_aheadX, _aheadY) = (dx / length, dy / length);
            _boss.Rotation = (float)MathUtils.Rotation(target.PositionX - _boss.PositionX, target.PositionY - _boss.PositionY);
        }

        var packet = new CharacterMoveOut
        {
            MovementType = CharacterMovementType.MOB_SKILL, Argument = (byte)skill.Slot, Rotation = (byte)(_boss.Rotation / 5), Vid = _boss.Vid,
            PositionX = _boss.PositionX, PositionY = _boss.PositionY, Time = ServerClock.WireMilliseconds(ctx.TotalElapsed),
            Duration = (uint)skill.Blows[0].At.TotalMilliseconds
        };
        foreach (var entity in _boss.NearbyEntities)
        {
            if (entity is PlayerEntity player) player.Connection.Send(packet);
        }
    }

    /// <summary>One hit: everyone at the point now (not in a safe zone) takes the skill's damage, as a hit of the skill on a player</summary>
    private void Land(Ready skill, Blow blow, TickContext ctx)
    {
        int x = _originX + (int)(_aheadX * blow.Distance), y = _originY + (int)(_aheadY * blow.Distance);
        _victims.Clear();
        foreach (var other in _boss.NearbyEntities)
        {
            if (Victim(other, x, y, blow.Radius)) _victims.Add((PlayerEntity)other);
        }

        // the main victim (the full damage, the stun) is the boss's target if it is in the radius, else the nearest one
        var mainIndex = 0;
        var best = double.MaxValue;
        for (var i = 0; i < _victims.Count; i++)
        {
            if (ReferenceEquals(_victims[i], _boss.Target))
            {
                mainIndex = i;
                break;
            }

            var distance = MathUtils.DistanceApprox(_victims[i].PositionX - x, _victims[i].PositionY - y);
            if (distance < best) (best, mainIndex) = (distance, i);
        }

        for (var i = 0; i < _victims.Count && !_boss.Dead; i++)
        {
            Hit(skill, _victims[i], main: i == mainIndex, ctx);
        }

        _victims.Clear();
    }

    /// <summary>What the victim's defence or resistance leaves of a skill of a monster, by its type</summary>
    internal static int Resisted(ESkillType type, MonsterEntity boss, PlayerEntity victim, int damage) => type switch
    {
        ESkillType.MELEE => SkillDamage.Mitigate(damage, ESkillType.MELEE, 0, (int)victim.GetPoint(EPoint.DEFENCE_GRADE) + victim.Lovers.Defence, false),
        ESkillType.RANGE => SkillDamage.Mitigate(damage, ESkillType.RANGE, Entity.Resist(victim, EPoint.RESIST_BOW), 0, true),
        ESkillType.MAGIC => SkillDamage.Mitigate(boss.CalculateAttackBonus(victim, damage), ESkillType.MAGIC,
            Entity.Resist(victim, EPoint.RESIST_MAGIC), 0, true),
        _ => damage
    };

    private void Hit(Ready skill, PlayerEntity victim, bool main, TickContext ctx)
    {
        if (victim.Dead || skill.Program.Point is not { } formula) return;
        var random = _boss.Random;
        var melee = skill.Skill.SkillType == ESkillType.MELEE;
        var variables = new SkillFormulaVariables
        {
            K = Power(skill.Skill, skill.Level), Lv = _boss.GetPoint(EPoint.LEVEL), Str = _boss.GetPoint(EPoint.ST), Dex = _boss.GetPoint(EPoint.DX),
            Con = _boss.GetPoint(EPoint.HT), Iq = _boss.GetPoint(EPoint.IQ), Ar = _boss.AttackRating(victim),
            MaxHp = victim.GetPoint(EPoint.MAX_HP), MaxSp = victim.GetPoint(EPoint.MAX_SP),
            Atk = melee ? _boss.MeleeSkillBase(victim, false) : 0,
        };
        if (!formula.TryEvaluate(variables, random, out var amount)) return;

        var damage = SkillDamage.BattleDamage(-(int)amount, random);
        if (skill.Program.SplashAdjust is { } adjust && adjust.TryEvaluate(variables, random, out var share))
        {
            damage = SkillDamage.Around(damage, main, share);
        }

        damage = Resisted(skill.Skill.SkillType, _boss, victim, damage);
        damage = Entity.SkillElementResist(damage, skill.Skill.Flags, victim);

        var type = skill.Skill.SkillType switch
        {
            ESkillType.MELEE => EDamageType.MELEE,
            ESkillType.RANGE => EDamageType.RANGE,
            ESkillType.MAGIC => EDamageType.MAGIC,
            _ => EDamageType.NONE
        };
        var dealt = victim.Damage(_boss, type, damage);
        if (main && skill.Stun > 0 && dealt >= 0 && !victim.Dead && !victim.IsStunned && !victim.IsImmune(Entity.ImmuneStun))
        {
            victim.StartStun(TimeSpan.FromSeconds(skill.Stun), _boss);
        }

        // only a hit that did damage throws, and nobody who is dead or stunned
        if (skill.Row.PushUnits > 0 && dealt > 0 && !victim.Dead && !victim.IsStunned)
        {
            victim.Push(_boss.PositionX, _boss.PositionY, skill.Row.PushUnits, cooldown: _pushCooldown, now: ctx.Timestamp);
        }
    }
}

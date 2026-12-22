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
/// One skill of one monster (docs/design/monster-skills.md): which skill and its level come from the monster's slot, the radius, the damage
/// formula and the cooldown from the skill's row of <c>skilltable.txt</c>, the rest (the first use, the chance, the warning) from our
/// <see cref="MonsterSkillRow"/>. A cast is a warning (the client plays the motion) and then the blow, and whoever has left the radius by the blow is not hit.
/// All on the tick, no I/O.
/// </summary>
internal sealed class MonsterSkillCaster
{
    private readonly MonsterEntity _boss;
    private readonly SkillData _skill;
    private readonly SkillProgram _program;
    private readonly MonsterSkillRow _row;
    private readonly int _level, _slot;
    private readonly TimeSpan _cooldown, _warning;
    private static readonly TimeSpan FightPause = TimeSpan.FromSeconds(10);
    private readonly List<PlayerEntity> _victims = [];
    private ServerTimestamp? _armedAt; // the fight began, or the last cast began: the wait counts from here
    private TimeSpan _wait;
    private ServerTimestamp? _castAt; // a cast whose blow has not landed
    private ServerTimestamp _lastAsked; // the last time the fight asked for a cast

    internal MonsterSkillCaster(MonsterEntity boss, SkillData skill, int level, MonsterSkillRow row, MonsterSkillsOptions options,
        TimeSpan? motionHit)
    {
        (_boss, _skill, _level, _row, _slot) = (boss, skill, level, row, row.Slot);
        _program = SkillProgram.For(skill);
        var at = new SkillFormulaVariables { K = Power(skill, level), Lv = level };
        var seconds = CompiledFormula.TryCompile(skill.CooldownPoly) is { } poly && poly.TryEvaluate(at, boss.Random, out var value) ? value : 0;
        _cooldown = TimeSpan.FromSeconds(seconds > 0 ? seconds : options.FallbackCooldownSeconds);
        _warning = TimeSpan.FromSeconds(row.WarningSeconds > 0 ? row.WarningSeconds : motionHit?.TotalSeconds ?? options.FallbackWarningSeconds);
    }

    /// <summary>The skill's power at a level: as a class skill's (<see cref="SkillFormula.ClassSkillK"/>)</summary>
    internal static double Power(SkillData skill, int level) => SkillFormula.ClassSkillK(level, Math.Max(1, (int)skill.MaxLevel));

    internal TimeSpan Cooldown => _cooldown;
    internal TimeSpan Warning => _warning;

    /// <summary>Whether a cast is in its warning</summary>
    internal bool Casting => _castAt is not null;

    /// <summary>
    /// Asked every tick while the monster has a target in reach of its normal hit. Starts a cast when the first use or the cooldown is over,
    /// somebody is in the radius and the chance says so. True when it casts or is casting: the normal hit waits.
    /// </summary>
    internal bool TryStart(TickContext ctx)
    {
        _lastAsked = ctx.Timestamp;
        if (_castAt is not null) return true;
        if (_boss.Dead || _boss.IsStunned) return false;
        if (_armedAt is null)
        {
            _armedAt = ctx.Timestamp;
            var min = Math.Max(0, _row.FirstUseMinSeconds);
            _wait = TimeSpan.FromSeconds(min + _boss.Random.Next(0, 1001) / 1000.0 * Math.Max(0, _row.FirstUseMaxSeconds - min));
        }

        if (ctx.ElapsedSince(_armedAt.Value) < _wait || !AnyoneInReach()) return false;
        if (_row.ChancePercent < 100 && _boss.Random.Next(1, 101) > _row.ChancePercent)
        {
            (_armedAt, _wait) = (ctx.Timestamp, TimeSpan.FromSeconds(1)); // one roll a second
            return false;
        }

        _castAt = _armedAt = ctx.Timestamp;
        _wait = _cooldown;
        Announce(ctx);
        return true;
    }

    /// <summary>Once a tick for the monster: the blow when the warning is over, and a new fight when the old one ended</summary>
    internal void Tick(TickContext ctx)
    {
        if (_castAt is not { } at)
        {
            // nothing asked for a cast for a while: the fight is over, and the next one waits its first use again
            if (_armedAt is not null && ctx.ElapsedSince(_lastAsked) > FightPause) _armedAt = null;
            return;
        }

        if (_boss.Dead || _boss.IsStunned || _boss.Map is null)
        {
            _castAt = null; // interrupted
            return;
        }

        if (ctx.ElapsedSince(at) < _warning) return;
        _castAt = null;
        Land();
    }

    private bool AnyoneInReach()
    {
        foreach (var other in _boss.NearbyEntities)
        {
            if (Victim(other)) return true;
        }

        return false;
    }

    private bool Victim(IEntity other) =>
        other is PlayerEntity { Dead: false } player && player.Map == _boss.Map && !Entity.InSafeZone(_boss, player) &&
        MathUtils.DistanceApprox(player.PositionX - _boss.PositionX, player.PositionY - _boss.PositionY) <= _skill.SplashRange;

    /// <summary>The motion of the skill to the players in view, before the blow: the client plays it (the slot is its argument)</summary>
    private void Announce(TickContext ctx)
    {
        var target = _boss.Target;
        if (target is not null)
        {
            _boss.Rotation = (float)MathUtils.Rotation(target.PositionX - _boss.PositionX, target.PositionY - _boss.PositionY);
        }

        var packet = new CharacterMoveOut
        {
            MovementType = CharacterMovementType.MOB_SKILL, Argument = (byte)_slot, Rotation = (byte)(_boss.Rotation / 5), Vid = _boss.Vid,
            PositionX = _boss.PositionX, PositionY = _boss.PositionY, Time = (uint)ctx.TotalElapsed.TotalMilliseconds,
            Duration = (uint)_warning.TotalMilliseconds
        };
        foreach (var entity in _boss.NearbyEntities)
        {
            if (entity is PlayerEntity player) player.Connection.Send(packet);
        }
    }

    /// <summary>The blow: everyone in the radius now (not in a safe zone) takes the skill's damage, as a hit of the skill on a player</summary>
    private void Land()
    {
        _victims.Clear();
        foreach (var other in _boss.NearbyEntities)
        {
            if (Victim(other)) _victims.Add((PlayerEntity)other);
        }

        for (var i = 0; i < _victims.Count && !_boss.Dead; i++)
        {
            Hit(_victims[i], main: i == 0);
        }

        _victims.Clear();
    }

    private void Hit(PlayerEntity victim, bool main)
    {
        if (victim.Dead || _program.Point is not { } formula) return;
        var random = _boss.Random;
        var melee = _skill.SkillType == ESkillType.MELEE;
        var variables = new SkillFormulaVariables
        {
            K = Power(_skill, _level), Lv = _boss.GetPoint(EPoint.LEVEL), Str = _boss.GetPoint(EPoint.ST), Dex = _boss.GetPoint(EPoint.DX),
            Con = _boss.GetPoint(EPoint.HT), Iq = _boss.GetPoint(EPoint.IQ), Ar = _boss.AttackRating(victim),
            MaxHp = victim.GetPoint(EPoint.MAX_HP), MaxSp = victim.GetPoint(EPoint.MAX_SP),
            Atk = melee ? _boss.MeleeSkillBase(victim, false) : 0,
        };
        if (!formula.TryEvaluate(variables, random, out var amount)) return;

        var damage = SkillDamage.BattleDamage(-(int)amount, random);
        if (_program.SplashAdjust is { } adjust && adjust.TryEvaluate(variables, random, out var share))
        {
            damage = SkillDamage.Around(damage, main, share);
        }

        damage = _skill.SkillType switch
        {
            ESkillType.MELEE => SkillDamage.Mitigate(damage, ESkillType.MELEE, 0, (int)victim.GetPoint(EPoint.DEFENCE_GRADE), false),
            ESkillType.RANGE => SkillDamage.Mitigate(damage, ESkillType.RANGE, Entity.Resist(victim, EPoint.RESIST_BOW), 0, true),
            ESkillType.MAGIC => SkillDamage.Mitigate(_boss.CalculateAttackBonus(victim, damage), ESkillType.MAGIC,
                Entity.Resist(victim, EPoint.RESIST_MAGIC), 0, true),
            _ => damage
        };
        damage = Entity.SkillElementResist(damage, _skill.Flags, victim);

        var type = _skill.SkillType switch
        {
            ESkillType.MELEE => EDamageType.MELEE,
            ESkillType.RANGE => EDamageType.RANGE,
            ESkillType.MAGIC => EDamageType.MAGIC,
            _ => EDamageType.NONE
        };
        var dealt = victim.Damage(_boss, type, damage);
        if (main && _row.StunSeconds > 0 && dealt >= 0 && !victim.Dead && !victim.IsStunned && !victim.IsImmune(Entity.ImmuneStun))
        {
            victim.StartStun(TimeSpan.FromSeconds(_row.StunSeconds));
        }
    }
}

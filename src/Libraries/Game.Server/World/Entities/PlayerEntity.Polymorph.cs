using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.World;
using Pallasite.Game.Persistence;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

// The polymorph balls (docs/design/characters/polymorph.md): the form is the affect 220 whose value is the monster's vnum. The monster gives the look, the motions and the
// speeds; everything else (level, life, defence, id, quests, the target window) stays the player's. His own attack value counts, with the form's percent on top
public partial class PlayerEntity
{
    private PolymorphOptions _polymorph = new();

    // the step under way when the form begins or ends was started at the old speed: the movement check allows it for a moment
    private double _formStepSpeed;
    internal double FormStepSpeed => _formStepSpeed;
    private TimeSpan _formStepUntil = TimeSpan.MinValue;

    /// <summary>The monster he is now, from the form's affect; null on his own form</summary>
    internal MonsterData? Form { get; private set; }

    /// <inheritdoc />
    public uint PolymorphVnum => Form?.Id ?? 0;

    private int SkillLevelOfPolymorph => (int)(Skills[ESkill.POLYMORPH]?.Level ?? ESkillLevel.UNLEARNED);

    /// <summary>The percent the form adds to his own attack: the base, and more by the skill's level</summary>
    internal int FormAttackPercent => Form is null ? 0 : _polymorph.BaseAttackPercent + _polymorph.AttackPercentPerSkillLevel * SkillLevelOfPolymorph;

    /// <summary>Why a ball of <paramref name="monster"/> cannot be used now; null: it can</summary>
    internal Text? WhyNotPolymorph(MonsterData? monster)
    {
        if (monster is null || monster.Type != EEntityType.MONSTER) return Texts.Polymorph.NoMonster;
        if (monster.Rank >= (byte)EMonsterLevel.BOSS) return Texts.Polymorph.NoBoss;
        if (IsPolymorphed) return Texts.Polymorph.AlreadyIn;
        if (Dead || MountVnum != 0 || InMatch) return Texts.Polymorph.NotHere;
        return monster.Level > _polymorph.MaxMonsterLevel((int)GetPoint(EPoint.LEVEL)) ? Texts.Polymorph.TooStrong : null;
    }

    /// <summary>The time of the form: a base and more by the skill's level</summary>
    internal int FormSeconds => _polymorph.BaseSeconds + _polymorph.SecondsPerSkillLevel * SkillLevelOfPolymorph;

    /// <summary>Uses the ball: the monster is in its first socket</summary>
    internal async Task UsePolymorphBallAsync(ItemInstance ball)
    {
        ArgumentNullException.ThrowIfNull(ball);
        AssertTheTick();
        if (!_polymorph.Enabled)
        {
            this.SendText(Texts.Items.NoEffectYet);
            return;
        }

        var monster = ball.Sockets[0] > 0 ? Services.GetService<IMonsterManager>()?.GetMonster((uint)ball.Sockets[0]) : null;
        if (WhyNotPolymorph(monster) is { } why)
        {
            this.SendText(why);
            return;
        }

        // one ball and its affect written together
        var seconds = FormSeconds;
        await UseOneAsync(ball, [.. AffectsToSave(), new AffectData(PolymorphAffect, (byte)EApplyType.NONE, (int)monster!.Id, 0, seconds, 0)]);
        AddAffect(PolymorphAffect, EApplyType.NONE, (int)monster.Id, 0, seconds, 0, evenIfZero: true);
    }

    /// <summary>
    /// The shot (kind 0) of a form: only a form whose monster is ranged shoots, with no bow and no arrow, from as far as that monster's attack
    /// range, and the damage is the plain hit with the form's bonus; the pace is the plain attack's. A form that is not ranged, a ninja's bow
    /// in the hand included, does not shoot. The target, the safe zone and the PvP are asked as for the plain hit
    /// </summary>
    internal void ShootAsForm(uint vid, PvpManager pvp)
    {
        if (Form is not { BattleType: EBattleType.RANGE, AttackRange: > 0 } form || vid == 0) return;
        var victim = Look(vid);
        if (victim is null || victim == this || victim.Dead || victim is HorseEntity or GroundItem or Lands.BuildingEntity) return;
        if (InSafeZone(this, victim)) return;
        if (victim is IPlayerEntity other && !pvp.CanAttack(this, other)) return;
        EndStealth(); // a shot at somebody shows him, whether it lands or not
        if (RiderCannotHit) return;
        var distance = DistanceTo(victim);
        if (distance > form.AttackRange)
        {
            OutOfReach(victim, distance, form.AttackRange);
            return;
        }

        if (IsSpeedHack(victim)) return;
        MeleeAttack(victim, EDamageType.NORMAL_RANGE);
    }

    /// <summary>Staff: turns him into a monster for the base time, with no ball and no level limit</summary>
    internal Text? StaffForm(uint vnum)
    {
        var monster = Services.GetService<IMonsterManager>()?.GetMonster(vnum);
        if (monster is null || monster.Type != EEntityType.MONSTER) return Texts.Polymorph.NoMonster;
        GetOffHorse(); // a form is not on a horse
        AddAffect(PolymorphAffect, EApplyType.NONE, (int)monster.Id, 0, FormSeconds, 0, evenIfZero: true);
        return null;
    }

    /// <summary>Ends the form (the staff's command, a match that takes him); nothing if he has none</summary>
    internal void EndForm()
    {
        if (_activeAffects.Find(a => a.Type == PolymorphAffect) is { } form) RemoveAffect(form);
    }

    /// <summary>
    /// The affect of the form came or went: the monster, the speeds and the look. The others see him drawn again (the character is sent as a
    /// monster-player, or as himself); so does he. The attack the window shows follows the form's percent
    /// </summary>
    private void FormChanged()
    {
        var oldSpeed = FootSpeed;
        var vnum = _activeAffects.Find(a => a.Type == PolymorphAffect)?.Value ?? 0;
        var before = Form;
        Form = vnum > 0 ? Services.GetService<IMonsterManager>()?.GetMonster((uint)vnum) : null;
        if (Form is not null) DismissHorse(); // a horse he called goes home: a monster has no saddle
        CalculateMovement();
        CalculateAttackSpeed();
        (_formStepSpeed, _formStepUntil) = (oldSpeed, HitClock + TimeSpan.FromMilliseconds(_horse.StepGraceMs));
        if (SpawnedOn is not null && !LeftTheGame && !Dead) ShowAgain(); // one place that redraws him for all, with a duel's state
        this.SendPoints();
        if (before is not null && Form is null) this.SendText(Texts.Polymorph.Ended);
    }
}

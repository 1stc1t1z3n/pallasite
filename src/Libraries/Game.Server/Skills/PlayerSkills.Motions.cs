using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Skills;

/// <summary>What the server does with the move packet of a cast</summary>
internal enum MotionVerdict
{
    /// <summary>Repeat it to the others</summary>
    Ok,

    /// <summary>Not repeated, and nothing else: the client may be a moment ahead of the server (a cooldown that is about to end)</summary>
    Drop,

    /// <summary>A motion the player cannot have (a skill he lacks, a grade he has not reached, a number no skill has): not repeated, counted and logged, the connection stays</summary>
    Refuse,

    /// <summary>A number outside 1 to 127, which no client sends: the connection is closed</summary>
    Close
}

public partial class PlayerSkills
{
    private readonly SkillMotions? _motions;

    /// <summary>
    /// Whether the move packet of a cast is a motion this player may announce, and the loops it may carry (<paramref name="argument"/>: the low
    /// four bits are the loops, bit 4 says the skill moves). Without the realm's <c>skill_motions.csv</c> the server cannot tell which skill a
    /// number belongs to: only the places of the guild, horse and class motions are checked (<see cref="PlayerEntity.CheckSkillMotion"/>).
    /// A motion is allowed when the player has a skill with that number, at a grade he has reached, and the skill may be used now.
    /// </summary>
    internal MotionVerdict CheckMotion(int motion, ref byte argument)
    {
        if (_motions is not { Loaded: true } || motion >= SkillMotions.FirstSharedMotion) return MotionVerdict.Ok;
        var number = (motion - 1) % SkillMotions.GradeStep + 1;
        var grade = (motion - 1) / SkillMotions.GradeStep;
        var skills = _motions.SkillsOf(number);
        // a number no listed skill has: the others would see a motion that does not exist, unless it is the motion of a skill the file forgot
        if (skills.Count == 0) return HasUnlistedSkill() ? MotionVerdict.Ok : MotionVerdict.Refuse;

        var owned = false;
        var verdict = MotionVerdict.Refuse;
        for (var i = 0; i < skills.Count; i++)
        {
            var id = skills[i];
            if (!_skills.TryGetValue(id, out var skill) || skill.Level == ESkillLevel.UNLEARNED || (int)skill.MasterType < grade) continue;
            owned = true;
            // the use that follows has its own checks; here only that it is not one the cooldown would refuse (a charge or a toggle has no wait)
            if (_cooldownExpiry.TryGetValue(id, out var expiry) && _player.ClockMs < expiry && !IsChargeSkill(id) &&
                (_skillManager.GetSkill(id)?.Flags & ESkillFlags.TOGGLE) == 0)
            {
                verdict = MotionVerdict.Drop;
                continue;
            }

            verdict = MotionVerdict.Ok;
            var loops = argument & 0x0F;
            if (_skillsOptions.MotionRepeats.TryGetValue((byte)id, out var formula) && _skillManager.GetSkill(id) is { } proto &&
                SkillFormula.TryEvaluate(formula, BuildVariables(SkillFormula.ClassSkillK((int)skill.Level, proto.MaxLevel)), out var most, _player.Random))
            {
                var cap = (int)Math.Clamp(Math.Floor(most), 0, 15);
                if (loops > cap) argument = (byte)((argument & ~0x0F) | cap); // the honest client never sends more: the others see the most the skill gives
            }

            break;
        }

        // the number may be one of a skill the file has no row for (the same number in another class): such a skill works as without the file
        return owned ? verdict : HasUnlistedSkill() ? MotionVerdict.Ok : MotionVerdict.Refuse;
    }

    /// <summary>The player has a class skill that the file has no row for</summary>
    private bool HasUnlistedSkill()
    {
        foreach (var (id, skill) in _skills)
        {
            if (skill.Level == ESkillLevel.UNLEARNED || _motions!.IsListed(id)) continue;
            if (_skillManager.GetSkill(id) is { Type: >= ESkillCategoryType.WARRIOR_SKILLS and <= ESkillCategoryType.SHAMAN_SKILLS or ESkillCategoryType.LYCAN_SKILLS }) return true;
        }

        return false;
    }

    /// <summary>The projectiles one cast of <paramref name="skill"/> fires at power <paramref name="k"/>: the loops its formula gives, no limit but the hits' budget when it has none</summary>
    private int ProjectilesAt(ESkill skill, double k)
    {
        // the double shot always has its count: the formula of the settings, or this one when the settings have none
        var formula = _skillsOptions.MotionRepeats.TryGetValue((byte)skill, out var set) ? set : SharesDamage(skill) ? DoubleShotArrows : null;
        return formula is not null && SkillFormula.TryEvaluate(formula, BuildVariables(k), out var most, _player.Random)
            ? (int)Math.Clamp(Math.Floor(most), 1, MaxLoops)
            : SharesDamage(skill) ? 2 : int.MaxValue; // a formula that does not evaluate leaves the double shot its two arrows
    }

    /// <summary>The most loops (projectiles) one use can have: the 4 bits of the move packet's argument that carry them</summary>
    internal const int MaxLoops = 15;

    /// <summary>The last cast of <paramref name="skill"/> may still shoot: used, inside its window, a projectile left</summary>
    internal bool CanShoot(ESkill skill)
    {
        if (!_casts.TryGetValue(skill, out var cast) || !cast.Used || cast.Shots >= cast.MaxShots || cast.HitsLeft <= 0) return false;
        var now = _player.ClockMs;
        return !(cast.WindowMs > 0 && now - cast.StartedMs > cast.WindowMs) && !(cast.ExpiresMs > 0 && now > cast.ExpiresMs);
    }

    /// <summary>
    /// One more Shoot packet of the last cast, counted only when a target was found and the cast can still shoot (a packet
    /// that names nobody or comes after the window costs no projectile). False: nothing to shoot.
    /// </summary>
    internal bool TakeShot(ESkill skill)
    {
        if (!CanShoot(skill)) return false;
        _casts[skill].Shots++;
        return true;
    }

    /// <summary>The extra targets one shot of <paramref name="skill"/> may take: what its formula gives, none when the skill has no formula</summary>
    internal int ExtraTargetsAllowed(ESkill skill)
    {
        if (!_skillsOptions.ExtraTargets.TryGetValue((byte)skill, out var formula) || !_casts.TryGetValue(skill, out var cast)) return 0;
        return SkillFormula.TryEvaluate(formula, BuildVariables(cast.K), out var most, _player.Random)
            ? (int)Math.Clamp(Math.Floor(most), 0, 32)
            : 0;
    }
}

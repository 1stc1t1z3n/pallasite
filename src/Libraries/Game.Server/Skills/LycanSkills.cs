using System.Collections.Immutable;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.Skills;

/// <summary>
/// The six skills of the Lycan's one path, as rows of the skill table that the server adds when the class is on (no client table has them). A row of
/// <c>skilltable.txt</c> with the same number takes the place of the one here.
/// <para>
/// Damage, SP, waits, targets and the values of the two souls are those of the public pages at https://de-wiki.metin2.gameforge.com (Zerreißen,
/// Atem_des_Wolfes, Wolfsklaue, Wolfssprung, Purpurwolfseele, Indigowolfseele), written as formulas of the skill's power that give the pages' tables. Our
/// choice: the numbers 170 to 175, the reach of each skill, the waits read as seconds, a wait of 2 for the crimson soul at its first level (the page has 48),
/// the chance and length of the faint, the length of the claw's effects (and that both always land), the chance of the bleeding and its rate on monsters.
/// </para>
/// </summary>
internal static class LycanSkills
{
    internal static readonly ImmutableArray<ESkill> Ids =
    [
        ESkill.SHRED, ESkill.WOLF_BREATH, ESkill.WOLF_CLAW, ESkill.WOLF_POUNCE, ESkill.CRIMSON_WOLF_SOUL, ESkill.INDIGO_WOLF_SOUL
    ];

    /// <summary>Critical chance, in points of percent, that Shred and the claw add to their own hits (public page)</summary>
    internal const int Critical = 20;

    /// <summary>Bleeding: ten bites, not on a monster more than 7 levels above (https://de-wiki.metin2.gameforge.com states page)</summary>
    internal const int BleedTicks = 10, BleedLevelsAbove = 7;

    /// <summary>
    /// One bite: on a monster our poison's rate of its rank (our choice; the page gives a flat 5 %), on a player our poison's rate of a player, with
    /// none of the reductions of poison
    /// </summary>
    internal static int Bite(long maxHp, int? rank, SkillsOptions options, int reduce = 0) =>
        SkillDamage.PoisonPerTick(maxHp, rank is { } of ? options.PoisonRateByRank.ElementAtOrDefault(of) : Math.Max(1, options.PoisonRatePlayer - reduce));

    internal static readonly TimeSpan ClawTime = TimeSpan.FromSeconds(10);

    /// <summary>Percent: our choice</summary>
    internal static int BleedChance(double k) => (int)(5 + 15 * k);

    /// <summary>What the claw takes of the defence and of the movement speed: the pages' tables (1, 15, 24, 37 and 1, 5, 8, 12)</summary>
    internal static (int Defence, int Speed) Claw(double k) => (Math.Max(1, (int)(30 * k)), Math.Max(1, (int)(10 * k)));

    private const string HitCost = "40+100*k";

    internal static readonly ImmutableArray<SkillData> Rows =
    [
        Attack(ESkill.SHRED, "Shred", "-(1.1*atk + (0.3*atk + 1.5*str)*k)", HitCost, wait: 12, targets: 5, range: 300),
        WithFaint(Attack(ESkill.WOLF_BREATH, "Wolf's Breath", "-(2*atk + (atk + 3*dex + 5*str + con)*k)", "40+120*k", wait: 20, targets: 10, range: 500)),
        Attack(ESkill.WOLF_CLAW, "Wolf's Claw", "-(3*atk + (0.8*atk + 6*str + 2*dex + con)*k)", HitCost, wait: 12, targets: 5, range: 300),
        Attack(ESkill.WOLF_POUNCE, "Wolf Pounce", "-(atk + (1.6*atk + 200 + 7*dex + 7*str)*k)", HitCost, wait: 12, targets: 5, range: 800),
        Soul(ESkill.CRIMSON_WOLF_SOUL, "Crimson Wolf Soul", EApplyType.ATT_GRADE_BONUS, "7+(4*iq+13)*k", EApplyType.PENETRATE_PCT,
            "1+0.4*iq*k*0.24", "45+60*k", drain: "2+22.4*k", cost: "20+240*k", wait: 2),
        Soul(ESkill.INDIGO_WOLF_SOUL, "Indigo Wolf Soul", EApplyType.ATTACK_SPEED, "20*k", EApplyType.DODGE, "1+10*k", "200", drain: "",
            cost: "80+220*k", wait: 300),
    ];

    private static SkillData Row(ESkill id, string name, ESkillFlags flags, string cost, int wait) => new()
    {
        Id = id, Number = (int)id, Name = name, Type = ESkillCategoryType.LYCAN_SKILLS, LevelStep = 1, MaxLevel = 1, Flags = flags, SpCostPoly = cost,
        CooldownPoly = wait.ToString(System.Globalization.CultureInfo.InvariantCulture), AffectFlag = default, AffectFlag2 = default,
    };

    private static SkillData Attack(ESkill id, string name, string damage, string cost, int wait, short targets, int range)
    {
        var row = Row(id, name, ESkillFlags.ATTACK | ESkillFlags.USE_MELEE_DAMAGE, cost, wait);
        (row.PointOn, row.PointPoly, row.MasterBonusPoly) = ("HP", damage, damage);
        (row.SkillType, row.MaxHit, row.TargetRange) = (ESkillType.MELEE, targets, range);
        return row;
    }

    /// <summary>5 + 10 x K percent (the table's chance is of a thousand) to faint for 2 seconds: our choice</summary>
    private static SkillData WithFaint(SkillData row)
    {
        row.Flags |= ESkillFlags.ATTACK_STUN;
        (row.PointPoly2, row.DurationPoly2) = ("50+100*k", "2");
        return row;
    }

    private static SkillData Soul(ESkill id, string name, EApplyType on, string value, EApplyType on2, string value2, string duration, string drain,
        string cost, int wait)
    {
        var row = Row(id, name, ESkillFlags.SELF_ONLY, cost, wait);
        (row.PointOnType, row.PointPoly, row.PointOnType2, row.PointPoly2) = (on, value, on2, value2);
        (row.DurationPoly, row.DurationSpCostPoly) = (duration, drain);
        return row;
    }
}

using Pallasite.API;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Extensions;
using Microsoft.Extensions.Options;

namespace Pallasite.Game.Skills;

/// <summary>
/// The seventh and eighth skills (docs/design/combat/ward-and-boost.md), from the public wiki: a ward takes a share off one skill's damage and a boost
/// adds one to the skill of the own path. Their numbers and the skills they are for are listed here and nowhere else
/// </summary>
internal static class WardAndBoost
{
    /// <summary>
    /// By class (warrior, ninja, sura, shaman) and path: the skill of the path that has a ward and a boost. A ward against any of them
    /// can be chosen by anybody; the boost is the one of his own path
    /// </summary>
    internal static readonly (ESkill Skill, ESkill Ward, ESkill Boost)[] All =
    [
        (ESkill.SWORD_SPIN, ESkill.WARD_SWORD_SPIN, ESkill.BOOST_SWORD_SPIN),
        (ESkill.SHOCKWAVE, ESkill.WARD_SPIRIT_STRIKE, ESkill.BOOST_SPIRIT_STRIKE),
        (ESkill.AMBUSH, ESkill.WARD_AMBUSH, ESkill.BOOST_AMBUSH),
        (ESkill.FIRE_ARROW, ESkill.WARD_FIRE_ARROW, ESkill.BOOST_FIRE_ARROW),
        (ESkill.FINGER_STRIKE, ESkill.WARD_FINGER_STRIKE, ESkill.BOOST_FINGER_STRIKE),
        (ESkill.DARK_STRIKE, ESkill.WARD_DARK_STRIKE, ESkill.BOOST_DARK_STRIKE),
        (ESkill.SHOOTING_DRAGON, ESkill.WARD_SHOOTING_DRAGON, ESkill.BOOST_SHOOTING_DRAGON),
        (ESkill.SUMMON_LIGHTNING, ESkill.WARD_SUMMON_LIGHTNING, ESkill.BOOST_SUMMON_LIGHTNING),
    ];

    internal static bool IsOurs(ESkill skill) => skill is >= ESkill.WARD_SWORD_SPIN and <= ESkill.WARD_SUMMON_LIGHTNING
        or >= ESkill.BOOST_SWORD_SPIN and <= ESkill.BOOST_SUMMON_LIGHTNING;

    /// <summary>
    /// A player's skill hit on a player, with the attacker's boost and then the victim's ward. Each is its maximum at P (power 125) and, below,
    /// linear in the skill power table: the published 1.2, 12, 19.7 and 30 % of a ward of 30, and 0.8, 8, 13.1 and 20 % of a boost of 20
    /// </summary>
    internal static int Damage(int damage, int boostLevel, int boostMax, int wardLevel, int wardMax)
    {
        if (damage <= 0) return damage;
        damage += Share(damage, boostLevel, boostMax);
        return damage - Share(damage, wardLevel, wardMax);
    }

    private static int Share(int damage, int level, int max) => (int)((long)damage * max * (int)SkillFormula.ClassSkillK(level, 100) / (125 * 100));
}

/// <summary>Stops the start when the realm's skill table has a row with one of the numbers of the wards and boosts</summary>
internal sealed class WardAndBoostNumbers(ISkillManager skills, IOptions<SkillsOptions> options) : ILoadable
{
    public async Task LoadAsync(CancellationToken token = default)
    {
        if (!options.Value.WardAndBoost.Enabled) return;
        if (skills is ILoadable table) await table.LoadAsync(token).ConfigureAwait(false); // the table first, whatever the order of the loadables
        foreach (var (_, ward, boost) in WardAndBoost.All)
        {
            foreach (var number in (ESkill[])[ward, boost])
            {
                if (skills.GetSkill(number) is { } taken)
                    throw new InvalidOperationException($"skilltable.txt has a skill {(int)number} ({taken.Name}): the number is of Game:Skills:WardAndBoost");
            }
        }
    }
}

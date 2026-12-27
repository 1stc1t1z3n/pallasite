using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Skills;

namespace Pallasite.Game.World.Entities;

// What Berserk and Fear do besides the points their table rows give (docs/design/berserk-fear.md). Asked at every plain hit on a player, and by an
// aggressive monster that looks at him: no allocation
public partial class PlayerEntity
{
    private int _berserkAtFullK, _fearAtFullK; // the options, read at login

    // the terror bit of a monster's immunity flags: the one that has it starts on a feared player all the same
    private const uint ImmuneTerror = 1 << 5;

    /// <summary>More would have every arrow miss at the highest levels</summary>
    private const int FearCeiling = 90;

    /// <summary>Fear's percent for a skill level: the option at skill power factor 1, scaled by the factor of the level, at most 90</summary>
    internal static int FearPercentAt(int atFullK, int level) => Math.Min(FearCeiling, (int)(atFullK * SkillFormula.ClassSkillK(level, 1)));

    /// <summary>Berserk's extra damage for a skill level: the option at skill power factor 1, scaled by the factor of the level, rounded down</summary>
    internal static int BerserkPercentAt(int atFullK, int level) => (int)(atFullK * SkillFormula.ClassSkillK(level, 1));

    internal int FearPercentNow() =>
        _fearAtFullK > 0 && HasSkillOn(ESkill.FEAR) ? FearPercentAt(_fearAtFullK, LevelOf(ESkill.FEAR)) : 0;

    internal int BerserkTakenNow() =>
        _berserkAtFullK > 0 && HasSkillOn(ESkill.BERSERKER_FURY) ? BerserkPercentAt(_berserkAtFullK, LevelOf(ESkill.BERSERKER_FURY)) : 0;

    /// <summary>With Fear on, an aggressive monster of his level or lower does not start on him, unless it is immune to terror</summary>
    internal bool Frightens(MonsterData monster) =>
        (monster.ImmuneFlag & ImmuneTerror) == 0 && monster.Level <= GetPoint(EPoint.LEVEL) && HasSkillOn(ESkill.FEAR);

    private int LevelOf(ESkill skill) => (int)(Skills[skill]?.Level ?? ESkillLevel.UNLEARNED);

    // not HasAffect: its predicate allocates. A passive affect has its flag as type, which can be the number of a skill
    private bool HasSkillOn(ESkill skill)
    {
        foreach (var affect in _activeAffects)
        {
            if (affect.Type == (uint)skill && !affect.IsPassive) return true;
        }

        return false;
    }
}

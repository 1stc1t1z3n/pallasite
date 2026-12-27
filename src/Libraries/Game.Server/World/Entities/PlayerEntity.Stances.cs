using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Skills;

namespace Pallasite.Game.World.Entities;

// What Berserk and Fear do besides the points their table rows give (docs/design/berserk-fear.md). Asked at every direct hit on a player: no allocation
public partial class PlayerEntity
{
    private int _berserkTaken, _fearAtFullK; // the options, read at login

    /// <summary>Fear's percent for a skill level: the option at skill power factor 1, scaled by the factor of the level</summary>
    internal static int FearPercentAt(int atFullK, int level) => (int)(atFullK * SkillFormula.ClassSkillK(level, 1));

    internal int FearPercentNow() =>
        _fearAtFullK > 0 && HasSkillOn(ESkill.FEAR) ? FearPercentAt(_fearAtFullK, (int)(Skills[ESkill.FEAR]?.Level ?? ESkillLevel.UNLEARNED)) : 0;

    internal int BerserkTakenNow() => _berserkTaken > 0 && HasSkillOn(ESkill.BERSERKER_FURY) ? _berserkTaken : 0;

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

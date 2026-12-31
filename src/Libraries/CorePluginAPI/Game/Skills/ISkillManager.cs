using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Skills;

namespace Pallasite.API;

public interface ISkillManager
{
    SkillData? GetSkill(ESkill id);
    SkillData? GetSkillByName(ReadOnlySpan<char> name);

    /// <summary>A skill of the monsters (a row of the table with a number above 255, which <see cref="ESkill"/> cannot hold); null if the table has none. An implementation that does not know them has none.</summary>
    SkillData? GetMonsterSkill(int number) => null;
    Task ReloadAsync(CancellationToken token = default);
}

using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Skills;

namespace Pallasite.API;

public interface ISkillManager
{
    SkillData? GetSkill(ESkill id);
    SkillData? GetSkillByName(ReadOnlySpan<char> name);
    Task ReloadAsync(CancellationToken token = default);
}

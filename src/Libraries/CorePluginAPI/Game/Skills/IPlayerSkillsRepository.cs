using Pallasite.API.Game.Skills;

namespace Pallasite.API;

public interface IPlayerSkillsRepository
{
    Task<Skill?> GetPlayerSkillAsync(uint playerId, uint skillId);
    Task<ICollection<Skill>> GetPlayerSkillsAsync(uint playerId);
}

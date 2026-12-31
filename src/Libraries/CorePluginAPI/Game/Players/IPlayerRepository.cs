using Pallasite.API.Core.Models;

namespace Pallasite.API;

public interface IPlayerRepository
{
    Task<PlayerData?> GetPlayerAsync(uint playerId);
}
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;

namespace Pallasite.Game;

public interface IPlayerFactory
{
    /// <summary>
    /// Creates a player entity and triggers the loads additional data before returning the entity itself.
    /// </summary>
    /// <param name="sessionNumber">The number <see cref="IPlayerManager.BeginSessionAsync"/> returned for this selection</param>
    Task<IPlayerEntity> CreatePlayerAsync(IGameConnection connection, PlayerData player, long sessionNumber = 0);
}
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;

namespace Game.Caching;

public interface ICachePlayerRepository : IPlayerRepository
{
    Task<PlayerData?> GetPlayerAsync(Guid accountId, byte slot);
    Task SetPlayerAsync(PlayerData player);
    Task CreateAsync(PlayerData player);
    Task DeletePlayerAsync(PlayerData player);

    /// <summary>
    /// Gets the selected empire by the user for creating and persisting the player character.
    /// </summary>
    Task<EEmpire?> GetTempEmpireAsync(Guid accountId);

    /// <summary>
    /// Cache the users selected empire for usage when creating and persisting the player character.
    /// </summary>
    Task SetTempEmpireAsync(Guid accountId, EEmpire empire);

    /// <summary>
    /// The kingdom of the account's last character, kept when it was deleted: unlike a choice on the select screen, which may change until
    /// the first character is made, it stays (<see cref="IsTempEmpireKeptAsync"/>)
    /// </summary>
    Task KeepTempEmpireAsync(Guid accountId, EEmpire empire);

    /// <summary>The kingdom in <see cref="GetTempEmpireAsync"/> came from a character (<see cref="KeepTempEmpireAsync"/>)</summary>
    Task<bool> IsTempEmpireKeptAsync(Guid accountId);
}

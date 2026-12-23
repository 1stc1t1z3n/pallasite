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
    /// The kingdom an account with no character creates in: the one kept from its last character (<see cref="KeepTempEmpireAsync"/>),
    /// else the one chosen on the select screen; null for none of the three.
    /// </summary>
    Task<EEmpire?> GetTempEmpireAsync(Guid accountId);

    /// <summary>
    /// Cache the users selected empire for usage when creating and persisting the player character.
    /// </summary>
    Task SetTempEmpireAsync(Guid accountId, EEmpire empire);

    /// <summary>
    /// The kingdom of the account's last character, kept when it was deleted: unlike a choice on the select screen, which may change until
    /// the first character is made, it stays. A key of its own, written once: it cannot be half lost
    /// </summary>
    Task KeepTempEmpireAsync(Guid accountId, EEmpire empire);

    /// <summary>The kingdom kept from the account's last character (<see cref="KeepTempEmpireAsync"/>), when it is one of the three</summary>
    Task<EEmpire?> GetKeptEmpireAsync(Guid accountId);
}

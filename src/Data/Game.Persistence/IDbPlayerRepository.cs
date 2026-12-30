using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;

namespace Pallasite.Game.Persistence;

public sealed record RenamedPlayer(string OldName, uint? GuildId);

public interface IDbPlayerRepository : IPlayerRepository
{
    Task<PlayerData[]> GetPlayersAsync(Guid accountId);
    /// <summary>A character has this name, or one had it until not long ago and it is still reserved (ignoring case)</summary>
    Task<bool> IsNameInUseAsync(string name);

    /// <summary>Marks the character with that name (any case) to get a new name; false when there is none</summary>
    Task<bool> MarkNameChangeAsync(string name);

    /// <summary>
    /// Gives a marked character its new name, in one transaction with the audit line, the reservation of the old name, the end
    /// of every friendship of the character and the seller's name of its market listings. Null: the character is not marked
    /// </summary>
    /// <exception cref="NameInUseException">The name is taken or reserved</exception>
    Task<RenamedPlayer?> RenameAsync(uint playerId, string newName, TimeSpan reservedFor);
    Task CreateAsync(PlayerData player);

    /// <summary>The character and the items it starts with, in one transaction: either both exist or neither does</summary>
    Task CreateAsync(PlayerData player, IReadOnlyList<StartingItem> items);
    /// <returns>false if a session of the character is alive in this core: nothing was deleted</returns>
    Task<bool> DeletePlayerAsync(PlayerData player);
    Task UpdateEmpireAsync(Guid accountId, uint playerId, EEmpire empire);

    /// <summary>Completes when the row, and every change queued before it, is committed; throws if it was refused</summary>
    Task SetPlayerAsync(PlayerData data);

    /// <summary>
    /// Raises the character's session number (flushing the queue first) and returns the new one: the number the
    /// session that selects it writes with. Only character select calls it.
    /// </summary>
    Task<long> BeginSessionAsync(uint playerId);

    /// <summary>The player's saved affects, as the database has them (flush the queue first)</summary>
    Task<AffectData[]> GetAffectsAsync(uint playerId);
}

/// <summary>An item row written together with a new character</summary>
public sealed record StartingItem(uint ItemId, byte Count, byte Window, uint Position, bool Bound = false,
    IReadOnlyList<ItemAttribute>? Attributes = null);

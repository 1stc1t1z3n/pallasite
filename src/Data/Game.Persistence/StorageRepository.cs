using Microsoft.EntityFrameworkCore;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;

namespace Pallasite.Game.Persistence;

/// <summary>The settings of the storage of an account (S2-60): what <c>AccountStorage</c> holds, or the defaults of a new one</summary>
public sealed record StorageSettingsData(string? PasswordHash, byte Pages, int FailedTries, DateTime? LockedUntil, bool Paid = true)
{
    public static StorageSettingsData Default { get; } = new(null, 1, 0, null, false);
}

/// <summary>The storage of an account as read from the database: settings and items (each item's <see cref="ItemInstance.Position"/> is its cell)</summary>
public sealed record StorageContent(StorageSettingsData Settings, IReadOnlyList<ItemInstance> Items);

/// <summary>Reads the storage of an account. Writing goes through <see cref="WriteBehindQueue"/>.</summary>
public interface IStorageRepository
{
    /// <summary>Completes after what was queued before has been committed (read your own writes)</summary>
    Task<StorageContent> GetAsync(Guid accountId);

    /// <summary>Only the settings (password hash, tries, lock): a locked or wrong-password attempt does not need the items</summary>
    Task<StorageSettingsData> GetSettingsAsync(Guid accountId);

    /// <summary>Only the items, for after the password was right</summary>
    Task<IReadOnlyList<ItemInstance>> GetItemsAsync(Guid accountId);
}

public sealed class StorageRepository(GameDbContext db, WriteBehindQueue writeBehind) : IStorageRepository
{
    public async Task<StorageContent> GetAsync(Guid accountId) =>
        new(await GetSettingsAsync(accountId), await GetItemsAsync(accountId));

    public async Task<StorageSettingsData> GetSettingsAsync(Guid accountId)
    {
        await writeBehind.FlushAsync();
        return await db.AccountStorages.AsNoTracking().Where(x => x.AccountId == accountId)
            .Select(x => new StorageSettingsData(x.PasswordHash, x.Pages, x.FailedTries, x.LockedUntil, x.Paid))
            .FirstOrDefaultAsync() ?? StorageSettingsData.Default;
    }

    public async Task<IReadOnlyList<ItemInstance>> GetItemsAsync(Guid accountId)
    {
        await writeBehind.FlushAsync();
        var rows = await db.StorageItems.AsNoTracking().Where(x => x.AccountId == accountId)
            .OrderBy(x => x.Position).ThenBy(x => x.CreatedAt).ToListAsync();
        var items = new List<ItemInstance>(rows.Count);
        foreach (var x in rows)
        {
            items.Add(new ItemInstance
            {
                Id = x.Id, PlayerId = 0, ItemId = x.ItemId, Window = WindowType.INVENTORY, Position = x.Position,
                Count = x.Count,
                Sockets = [x.Socket0, x.Socket1, x.Socket2],
                Attributes =
                [
                    new(x.AttrType0, x.AttrValue0), new(x.AttrType1, x.AttrValue1), new(x.AttrType2, x.AttrValue2),
                    new(x.AttrType3, x.AttrValue3), new(x.AttrType4, x.AttrValue4), new(x.AttrType5, x.AttrValue5),
                    new(x.AttrType6, x.AttrValue6),
                ],
            });
        }

        return items;
    }
}

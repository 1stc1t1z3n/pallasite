using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pallasite.Game.Persistence.Entities;

/// <summary>
/// The settings of the storage (safebox) of one ACCOUNT (S2-60). No row yet means a new storage: the default password
/// and one page. No foreign keys: the account lives in the auth database.
/// </summary>
public class AccountStorage
{
    public Guid AccountId { get; set; }

    /// <summary>Salted hash of the password; null: the default password of a new storage (never stored in clear)</summary>
    public string? PasswordHash { get; set; }

    /// <summary>Pages of 45 slots the account has (1 to 3)</summary>
    public byte Pages { get; set; } = 1;

    /// <summary>Wrong passwords since the last right one; kept here so that logging out does not reset them</summary>
    public int FailedTries { get; set; }

    /// <summary>The storage refuses every password until this moment (UTC)</summary>
    public DateTime? LockedUntil { get; set; }

    /// <summary>The fee of opening it the first time was paid (rows that existed before the fee count as paid)</summary>
    public bool Paid { get; set; }

    public DateTime UpdatedAt { get; set; }

    internal static void Configure(EntityTypeBuilder<AccountStorage> builder, DatabaseFacade database)
    {
        builder.HasKey(x => x.AccountId);
        builder.Property(x => x.PasswordHash).HasMaxLength(200);
    }
}

/// <summary>
/// An item in the storage of an account. The same <see cref="Id"/> as the item had in the bag: checking in and out
/// moves the row between <c>Items</c> and this table in one transaction, so the item is in exactly one of them.
/// </summary>
public class StorageItem
{
    public Guid Id { get; set; }
    public Guid AccountId { get; set; }

    /// <summary>Cell of the top left corner in the 5 wide grid (row times 5 plus column)</summary>
    public uint Position { get; set; }

    public uint ItemId { get; set; }
    public byte Count { get; set; }
    public int Socket0 { get; set; }
    public int Socket1 { get; set; }
    public int Socket2 { get; set; }
    public byte AttrType0 { get; set; }
    public short AttrValue0 { get; set; }
    public byte AttrType1 { get; set; }
    public short AttrValue1 { get; set; }
    public byte AttrType2 { get; set; }
    public short AttrValue2 { get; set; }
    public byte AttrType3 { get; set; }
    public short AttrValue3 { get; set; }
    public byte AttrType4 { get; set; }
    public short AttrValue4 { get; set; }
    public byte AttrType5 { get; set; }
    public short AttrValue5 { get; set; }
    public byte AttrType6 { get; set; }
    public short AttrValue6 { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    internal static void Configure(EntityTypeBuilder<StorageItem> builder, DatabaseFacade database)
    {
        builder.HasKey(x => x.Id);
        // Unique: one item per top cell, whatever the cache lock did. A write that would put two there is refused by the database and
        // becomes a StorageConflictException for the player (a unit never passes through a double cell: moves are one UPDATE, and the
        // cells a unit takes are checked free before it is written).
        builder.HasIndex(x => new { x.AccountId, x.Position }).IsUnique();
    }
}

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pallasite.Game.Persistence.Entities;

/// <summary>
/// What one piece of an item cost in the last shops of the character, for the next one (docs/design/economy/private-shops.md). Written whole through the
/// write-behind queue (<see cref="WriteBehindQueue.SaveShopPrices"/>)
/// </summary>
public class PlayerShopPrice
{
    public uint PlayerId { get; set; }
    public Player Player { get; set; } = null!;

    /// <summary>The number of the item</summary>
    public uint ItemId { get; set; }

    /// <summary>The place in the list: the last shop's first</summary>
    public byte Place { get; set; }

    /// <summary>The yang of one piece</summary>
    public uint Price { get; set; }

    internal static void Configure(EntityTypeBuilder<PlayerShopPrice> builder, DatabaseFacade database)
    {
        builder.HasKey(x => new { x.PlayerId, x.ItemId });
    }
}

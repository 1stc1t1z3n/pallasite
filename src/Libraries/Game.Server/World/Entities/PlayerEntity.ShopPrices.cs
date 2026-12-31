using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.Shops;

namespace Pallasite.Game.World.Entities;

// The prices of his last shops, which the silk bundle offers for the next one (docs/design/economy/private-shops.md). Only an offer: the packet that opens the
// shop says the prices, and is checked, as always
public partial class PlayerEntity
{
    internal const int MaxShopPrices = WriteBehindQueue.MostShopPrices;

    private ShopPriceData[] _shopPrices = [];
    private bool _shopPricesSent; // once for each entry into the game: the client keeps them

    private async Task LoadShopPricesAsync()
    {
        var db = _scope.ServiceProvider.GetService<GameDbContext>();
        _shopPrices = db is null ? [] : await db.PlayerShopPrices.AsNoTracking().Where(x => x.PlayerId == Player.Id).OrderBy(x => x.Place)
            .Select(x => new ShopPriceData(x.ItemId, x.Price)).ToArrayAsync();
    }

    /// <summary>A shop opened with the silk bundle in the bag: its prices come first. Queued, all of them in one write. On the tick</summary>
    internal void RememberShopPrices(IReadOnlyList<PrivateShop.Slot> slots)
    {
        var merged = MergeShopPrices(slots, _shopPrices);
        if (merged.AsSpan().SequenceEqual(_shopPrices)) return;
        _shopPrices = merged;
        _writeBehind?.SaveShopPrices(Player.Id, merged, _session);
    }

    /// <summary>
    /// The price of one piece (the price asked by the count, rounded down) of each item of the new shop, then what is known from older ones, at most
    /// <see cref="MaxShopPrices"/> in all. Of an item that is there twice the later place of the shop counts
    /// </summary>
    internal static ShopPriceData[] MergeShopPrices(IReadOnlyList<PrivateShop.Slot> slots, IReadOnlyList<ShopPriceData> older)
    {
        var prices = new OrderedDictionary<uint, uint>();
        foreach (var slot in slots.OrderBy(x => x.Position)) prices[slot.Vnum] = slot.Price / Math.Max(slot.Count, (byte)1);
        foreach (var (item, price) in older) prices.TryAdd(item, price);
        return [.. prices.Take(MaxShopPrices).Select(x => new ShopPriceData(x.Key, x.Value))];
    }

    /// <summary>The first use of the silk bundle after he entered the game: a command for each price, before the one that opens the window</summary>
    internal void SendShopPrices()
    {
        if (_shopPricesSent) return;
        _shopPricesSent = true;
        if (_shopPrices.Length == 0) this.SendChatCommand("MyShopPriceList 1 0"); // the client's "none"
        foreach (var (item, price) in _shopPrices) this.SendChatCommand($"MyShopPriceList {item} {price}");
    }
}

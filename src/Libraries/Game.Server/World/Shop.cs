using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Shop;
using Pallasite.Core.Utils;
using Pallasite.Game.Extensions;
using Pallasite.Game.Packets.General;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.Game.Quest;
using ShopItem = Pallasite.API.Core.Models.ShopItem;

namespace Pallasite.Game.World;

public class Shop : IShop
{
    // todo: implement player shop, this require to remove an item on purchase
    //       and we also have to make sure to only execute one buy at a time
    //       to prevent an item from getting sold multiple times

    private const int SHOP_MAX_DISTANCE = 1000; // same as the original
    private const int SHOP_TRADE_MAX_DISTANCE = 2000; // same as the original

    public uint Vid { get; set; }
    public string Name { get; set; } = "";

    public IReadOnlyList<ShopItem> Items => _items;

    // Locked: Open/Close run on the connection threads, despawn on the tick (ADR-001 not done yet).
    private readonly HashSet<IPlayerEntity> _visitors = [];

    public IReadOnlyCollection<IPlayerEntity> Visitors
    {
        get
        {
            lock (_visitors) return [.. _visitors];
        }
    }

    private Grid<ShopItem> _grid = new(5, 8);
    private readonly List<ShopItem> _items = new();
    private readonly IItemManager _itemManager;
    private readonly ILogger _logger;

    public Shop(IItemManager itemManager, ILogger logger)
    {
        _itemManager = itemManager;
        _logger = logger;
    }

    /// <summary>
    /// Puts <paramref name="count"/> of an item for sale, all of them for <paramref name="price"/>; 0 takes the price of
    /// the item data (<see cref="StackPrice"/>). An entry whose price cannot be right is left out, with a warning.
    /// </summary>
    public void AddItem(uint itemId, byte count, uint price = 0)
    {
        var proto = _itemManager.GetItem(itemId);
        if (proto is null)
        {
            return;
        }

        var total = price == 0 ? StackPrice(proto, count) : price;
        // per unit, over the biggest stack: the rounding of a small one hides the difference
        if (total > YangLimit.Max || SellPrice(proto, byte.MaxValue) * count > total * byte.MaxValue)
        {
            _logger.LogWarning("Shop {Shop}: {Count} of item {Item} for {Price} left out, check its prices", Name, count,
                itemId, total);
            return;
        }

        var (x, y) = _grid.GetFreePosition(1, proto.Size);
        if (x == -1)
        {
            return;
        }

        var position = (byte)(x + y * _grid.Width);
        var item = new ShopItem
        {
            ItemId = itemId, Count = count, Price = (uint)total, Position = position
        };
        _items.Add(item);
        _grid.SetBlock((uint)x, (uint)y, 1, proto.Size, item);
    }

    public void Open(IPlayerEntity player, uint npcVid)
    {
        if (player is not PlayerEntity p || p.RefuseInQuiz()) // no trade in a quiz hall: its persons may keep a shop
        {
            return;
        }

        var npc = p.Map?.GetEntity(npcVid);
        if (p.MountVnum != 0)
        {
            p.SendText(Texts.Horse.NotInTheSaddle); // the shop of an NPC is not opened from the saddle
            return;
        }

        p.Storage.EndQuestion(p); // a password asked and not answered is no reason
        if (p.Trade is not null || p.Storage.IsActive || npc is null || p.DistanceTo(npc) >= SHOP_MAX_DISTANCE) // not in a trade (docs/design/economy/trades.md)
        {
            if (npc is not null) p.SayWhy(p.Trade is not null ? Texts.Refusal.Trade : p.Storage.IsActive ? Texts.Refusal.Window : Texts.Refusal.TooFar);
            return;
        }

        if (p.Shop != this)
        {
            p.Shop?.Close(p); // opening another shop leaves the previous one
        }

        p.Shop = this;
        p.ShopKeeper = npc;
        lock (_visitors) _visitors.Add(p);

        var shopStart = new ShopOpen { Vid = npcVid };
        foreach (var item in _items)
        {
            // For some reason the item also contains the position while the client uses the array index as position
            shopStart.Items[item.Position] = new API.Packets.Shop.ShopItem
            {
                Position = item.Position, ItemId = item.ItemId, Count = item.Count, Price = item.Price
            };
        }

        // fill null values
        for (var i = 0; i < shopStart.Items.Length; i++)
        {
            // ReSharper disable once ConditionIsAlwaysTrueOrFalseAccordingToNullableAPIContract
            if (shopStart.Items[i] is null)
            {
                shopStart.Items[i] = new API.Packets.Shop.ShopItem();
            }

            for (var ii = 0; ii < shopStart.Items[i].Bonuses.Length; ii++)
            {
                shopStart.Items[i].Bonuses[ii] = new ItemBonus();
            }
        }

        p.Connection.Send(shopStart);
    }

    // The shop stays open until ShopClose/respawn, so buy and sell check the NPC again (also another map).
    private static bool IsNearShopKeeper(PlayerEntity p) =>
        p.ShopKeeper is { } npc && npc.Map == p.Map && p.DistanceTo(npc) <= SHOP_TRADE_MAX_DISTANCE;

    public async Task BuyAsync(IPlayerEntity player, byte position, byte count)
    {
        if (player is not PlayerEntity p) return;
        if (!IsNearShopKeeper(p))
        {
            p.SayWhy(Texts.Refusal.TooFar);
            return;
        }

        if (p.YangBusy) // a unit of the market that moves yang is in flight: one round trip
        {
            p.SendText(Texts.Market.Busy);
            return;
        }

        // Look up item the player wants to buy
        var item = _items.Find(item => item.Position == position);
        if (item is null)
        {
            _logger.LogInformation("{Player} tried to buy non existing item", player);
            p.Connection.Close();
            return;
        }

        var proto = _itemManager.GetItem(item.ItemId);

        if (proto is null)
        {
            _logger.LogError("Couldn't find item proto for ID {ProtoId}. This shouldn't happen", item.ItemId);
            return;
        }

        var gold = p.GetPoint(EPoint.GOLD);
        if (gold < item.Price)
        {
            p.Connection.Send(new ShopNotEnoughMoney());
            return;
        }

        // Create item instance
        var playerItem = _itemManager.CreateItem(proto, item.Count);

        // todo set bonuses and sockets

        // Gold follows the item: charged exactly when it is in the inventory (so in the database), also when a
        // cache step after the write threw. A failed database write leaves both as they were. One write-behind
        // unit: item and gold reach the database in the same transaction or not at all (ADR-003).
        using var move = MoveScope.Begin(MoveReason.ShopBought);
        var placed = false;
        // held until the cache step after the place is done too: inside the unit the place returns at once
        p.Bag.Mark(playerItem);
        try
        {
            using var unit = p.BeginWriteUnit();
            // the stacks of its kind first, then a slot; all of it or nothing (and then no charge)
            var wanted = playerItem.Count;
            PlayerEntity.StoreResult stored = default;
            try
            {
                stored = await p.StoreAsync(playerItem, allOrNothing: true);
            }
            catch (Exception e) when (e is not (DeadLetterException or WriteBehindStoppedException))
            {
                // a cache step after the write failed: the item is stored (in the unit), so it is paid, as before
                if (playerItem.Count < wanted || p.Inventory.Items.Contains(playerItem))
                {
                    p.AddPoint(EPoint.GOLD, -(int)item.Price);
                    p.SendPoints();
                    if (p.Inventory.Items.Contains(playerItem)) p.SendItem(playerItem);
                }

                throw;
            }

            placed = stored.Stored > 0;
            if (placed)
            {
                p.AddPoint(EPoint.GOLD, -(int)item.Price);
                p.SendPoints();
                if (stored.Placed) await p.ForgetCachedItemAsync(playerItem); // PlaceItemAsync cached it ahead of the commit
            }
        }
        finally
        {
            p.Bag.Unmark(playerItem);
        }

        if (!placed)
        {
            p.Connection.Send(new ShopNoSpaceLeft()); // no item, no charge
        }
        else
        {
            p.RaiseQuestEvent(new(QuestEventKind.ShopBuy, item.ItemId, item.Count));
        }
    }

    private const uint PRICE_IS_UNITS_PER_GOLD = 1 << 3; // item flag: the price is how many units cost 1 gold
    private const int SELL_PRICE_DIVISOR = 5;
    private const int SELL_TAX_PERCENT = 3;

    /// <summary>Whether the price of the item is how many units cost 1 gold</summary>
    internal static bool IsUnitsPerGold(ItemData proto) => (proto.Flags & PRICE_IS_UNITS_PER_GOLD) != 0;

    /// <summary>
    /// What a stack costs at the NPC: the price per unit (<c>item_proto</c> gold) times the count. Items with
    /// the units-per-gold flag cost 1 gold per that many units instead, at least 1.
    /// </summary>
    internal static long StackPrice(ItemData proto, byte count)
    {
        ArgumentNullException.ThrowIfNull(proto);
        return IsUnitsPerGold(proto)
            ? (proto.BuyPrice == 0 ? count : Math.Max(1, count / proto.BuyPrice))
            : (long)proto.BuyPrice * count;
    }

    /// <summary>
    /// What the NPC pays, like the original's shop sale: the price per unit (<c>item_proto</c>
    /// shop_buy_price) times the count, a fifth of it, less 3% tax. Items with the units-per-gold flag pay 1 gold per
    /// that many units instead.
    /// </summary>
    internal static long SellPrice(ItemData proto, byte count)
    {
        ArgumentNullException.ThrowIfNull(proto);
        long price = IsUnitsPerGold(proto)
            ? (proto.SellPrice == 0 ? count : count / proto.SellPrice)
            : (long)proto.SellPrice * count;
        price /= SELL_PRICE_DIVISOR;
        return price - price * SELL_TAX_PERCENT / 100;
    }

    public async Task SellAsync(IPlayerEntity player, byte position, byte count = 0)
    {
        if (player is not PlayerEntity p) return;
        if (!IsNearShopKeeper(p))
        {
            p.SayWhy(Texts.Refusal.TooFar);
            return;
        }

        if (p.YangBusy)
        {
            p.SendText(Texts.Market.Busy);
            return;
        }

        var item = p.Inventory.GetItem(position);
        if (item is null) return;
        if (p.IsHeld(item)) // expired (destroyed, not paid for) or in the sash window
        {
            p.SendText(Texts.Shops.SellItemInUse, Pallasite.Game.Shops.PrivateShop.ItemName(_itemManager, item.ItemId));
            return;
        }

        var proto = _itemManager.GetItem(item.ItemId);
        if (proto is null) return;
        if ((proto.AntiFlags & WayOut.Sale) != 0 || item.Bound)
        {
            p.SendText(Texts.Shops.CannotSell, Pallasite.Game.Shops.PrivateShop.ItemName(_itemManager, item.ItemId));
            return;
        }

        var stack = item.Count;
        var sold = count == 0 || count > stack ? stack : count;
        var price = SellPrice(proto, sold);
        if (YangLimit.RefusesAdding(p.GetPoint(EPoint.GOLD), price))
        {
            p.SendText(Texts.Shops.SellTooMuchYang);
            return;
        }

        // Gold follows the item: paid exactly when the sold units left the inventory (the row is gone or holds
        // the rest), also when the cache step after the database write threw. A failed database write leaves both
        // as they were. One write-behind unit, like BuyAsync.
        using var move = MoveScope.Begin(MoveReason.ShopSold);
        p.Bag.Mark(item); // the moves inside the unit return at once: held until the unit is closed
        try
        {
            using var unit = p.BeginWriteUnit();
            try
            {
                if (sold == stack)
                {
                    await p.DestroyItemAsync(item);
                }
                else
                {
                    await p.TakeFromStackAsync(item, sold);
                }
            }
            finally
            {
                var paid = sold == stack
                    ? !ReferenceEquals(p.Inventory.GetItem(position), item)
                    : item.Count == stack - sold;
                if (paid)
                {
                    p.AddPoint(EPoint.GOLD, (int)price); // below the limit, so it fits an int
                    p.SendPoints();
                }
            }
        }
        finally
        {
            p.Bag.Unmark(item);
        }
    }

    public void Close(IPlayerEntity player, bool sendClose = false)
    {
        if (player is not PlayerEntity p)
        {
            return;
        }

        p.Shop = null;
        p.ShopKeeper = null;
        lock (_visitors) _visitors.Remove(p);

        // todo send close if flag specified
    }
}
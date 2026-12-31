using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.Game.Packets.General;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.API.Packets.Shop;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Shops;

/// <summary>Why a private shop ends, for the texts</summary>
internal enum ShopEndReason
{
    ByOwner,
    Died,
    Left,
    SoldOut,
    Unsafe,
}

/// <summary>At most this many actions in a minute: for opening, closing and looking into shops (S2-62)</summary>
internal sealed class ShopPace
{
    private long _start;
    private int _count;

    public bool Allow(TimeProvider time, int perMinute)
    {
        var now = time.GetTimestamp();
        if (_count == 0 || time.GetElapsedTime(_start, now) >= TimeSpan.FromMinutes(1))
        {
            (_start, _count) = (now, 0);
        }

        return perMinute <= 0 || ++_count <= perMinute;
    }
}

/// <summary>
/// The stall of a player (S2-62, docs/design/economy/private-shops.md). The items never leave the seller's bag until they are
/// sold: they stay in it, held (<see cref="Holds"/>), so closing the shop gives nothing back because nothing was taken.
/// Everything here runs on the tick and never waits. A sale is one write unit with both characters (the item, the
/// yang of both, the movement log lines), made with the same steps as a trade (<see cref="Trade"/>): nothing of it is
/// partly done, and two buyers are served one after the other by the tick.
/// </summary>
internal sealed class PrivateShop
{
    internal const int Slots = MyShopBuild.MaxItems;
    internal const int MaxDistance = Trade.MaxDistance;
    internal const int MaxSignLength = 32;

    internal sealed record Slot(ItemInstance Item, uint Price, byte Position, uint Cell, uint Vnum, byte Count,
        int[] Sockets, ItemAttribute[] Attributes);

    private static long _openings;

    /// <summary>
    /// The number of this opening, on this core: a shop that closes and opens again is another opening, with another
    /// number. A buyer's window belongs to one opening; a purchase on a window of one that closed is refused
    /// (the packet of a purchase carries no price, so this is what keeps a buyer from paying a price never seen)
    /// </summary>
    public long Id { get; } = Interlocked.Increment(ref _openings);

    public PlayerEntity Owner { get; }
    public string Sign { get; }
    private readonly Slot?[] _slots = new Slot?[Slots];
    private readonly List<PlayerEntity> _visitors = [];
    private bool _ownerViewing; // the owner has the window of his own shop open: he sees every sale, but is no visitor
    private readonly IItemManager _items;
    private readonly ILogger _logger;
    private bool _closed;

    private PrivateShop(PlayerEntity owner, string sign, IEnumerable<Slot> slots)
    {
        (Owner, Sign) = (owner, sign);
        _items = owner.ItemManager;
        _logger = owner.PlayerLogger;
        foreach (var slot in slots) _slots[slot.Position] = slot;
    }

    internal bool Holds(ItemInstance item)
    {
        foreach (var slot in _slots)
        {
            if (slot is not null && ReferenceEquals(slot.Item, item)) return true;
        }

        return false;
    }

    internal int ItemsLeft => _slots.Count(s => s is not null);

    internal IReadOnlyList<PlayerEntity> Visitors => _visitors;

    // ---- opening -------------------------------------------------------------------------------------------

    /// <summary>
    /// Where a shop may open: level, the safe zone of a village, and a distance from NPCs and other shops. Null when it may.
    /// A shop that is open when the settings change goes on: this is asked only when one opens.
    /// </summary>
    internal static Action<PlayerEntity>? WhyNotHere(PlayerEntity owner, PrivateShopOptions options)
    {
        if (owner.Player.Level < options.MinLevel) return p => p.SendText(Texts.PrivateShops.Level, options.MinLevel);
        if (options.SafeZoneOnly && !owner.PositionIsAttr(EMapAttributes.NON_PVP)) return p => p.SendText(Texts.PrivateShops.NotHere);
        if (options.BodyArmourOff && owner.Inventory.EquipmentWindow.Body is not null) return p => p.SendText(Texts.PrivateShops.ArmourOn);
        if (options.MinDistance <= 0) return null;
        foreach (var near in owner.NearbyEntities)
        {
            var blocks = near is MonsterEntity { Proto.Type: EEntityType.NPC or EEntityType.WARP or EEntityType.GOTO } || near is PlayerEntity { OwnShop: not null } &&
                !ReferenceEquals(near, owner);
            if (blocks && owner.DistanceTo(near) < options.MinDistance) return p => p.SendText(Texts.PrivateShops.TooNear, (options.MinDistance + 99) / 100);
        }

        return null;
    }

    /// <summary>The name a player reads for an item, for the texts that name one</summary>
    internal static string ItemName(IItemManager items, uint vnum) =>
        items.GetItem(vnum) is { } p ? (p.TranslatedName.Length > 0 ? p.TranslatedName : p.Name) : "?";

    /// <summary>
    /// Opens the shop of the packet or says why not (a text for the owner, nothing changes). The packet is never
    /// trusted: its count, ids and counts of items are ignored (the items are the ones in the bag), every cell,
    /// position and price is checked, and the sum of the prices must leave the owner below the yang limit.
    /// </summary>
    internal static PrivateShop? TryOpen(PlayerEntity owner, MyShopBuild packet, PrivateShopOptions options)
    {
        // first: ending a dialog runs the rest of its script, which may change what is checked below (the bag, the yang, the place)
        owner.EndQuestions();
        var items = owner.ItemManager;
        if (WhyNotStart(owner, options) is { } why)
        {
            why(owner);
            return null;
        }

        if (packet.Days != 0)
        {
            owner.SendText(Texts.PrivateShops.DaysUnavailable);
            return null;
        }

        if (packet.Items.Length is 0 or > Slots)
        {
            owner.SendText(Texts.PrivateShops.BadItemCount, Slots);
            return null;
        }

        var sign = Sign_(packet.Sign);
        if (sign is null)
        {
            owner.SendText(Texts.PrivateShops.BadSign);
            return null;
        }

        var slots = new List<Slot>(packet.Items.Length);
        var positions = new bool[Slots];
        long total = 0;
        foreach (var entry in packet.Items)
        {
            if (entry.Cheque != 0)
            {
                owner.SendText(Texts.PrivateShops.ChequeUnavailable);
                return null;
            }

            if (entry.DisplayPosition >= Slots || positions[entry.DisplayPosition] ||
                entry.Window != WindowType.INVENTORY || entry.Position >= owner.Inventory.Size ||
                owner.Inventory.GetItem(entry.Position) is not { } item || item.Position != entry.Position ||
                item.PlayerId != owner.Player.Id || item.Window != WindowType.INVENTORY ||
                slots.Any(s => ReferenceEquals(s.Item, item)))
            {
                owner.SendText(Texts.PrivateShops.BadItem);
                return null;
            }

            if (owner.IsHeld(item))
            {
                owner.SendText(Texts.PrivateShops.ItemHeld, ItemName(items, item.ItemId));
                return null;
            }

            var proto = items.GetItem(item.ItemId);
            if (proto is null || (proto.AntiFlags & WayOut.PrivateShop) != 0 || item.Bound)
            {
                owner.SendText(Texts.PrivateShops.ItemNotAllowed, ItemName(items, item.ItemId));
                return null;
            }

            if (entry.Price == 0 || entry.Price >= YangLimit.Max)
            {
                owner.SendText(Texts.PrivateShops.BadPrice);
                return null;
            }

            total += entry.Price;
            if (YangLimit.RefusesAdding(owner.Player.Gold, total))
            {
                owner.SendText(Texts.PrivateShops.TooRich);
                return null;
            }

            positions[entry.DisplayPosition] = true;
            slots.Add(new Slot(item, entry.Price, entry.DisplayPosition, item.Position, item.ItemId, item.Count,
                [.. item.Sockets], [.. item.Attributes])); // what the shop shows is what is in the bag, not the packet
        }

        // the bundle: one that is not for sale in this shop; used up in the same write unit as the opening, and only now that nothing refused it.
        // The kept one (the silk bundle) takes its place and stays
        var kept = owner.Inventory.Items.Any(i => options.Keeps(i.ItemId) && Free(i));
        if (options.RequiredItem != 0 && !kept)
        {
            if (Carried(options.RequiredItem) is not { } bundle)
            {
                owner.SendText(Texts.PrivateShops.NeedsItem);
                return null;
            }

            UseUp(owner, bundle);
        }

        var shop = new PrivateShop(owner, sign, slots);
        owner.OwnShop = shop;
        shop.SendSign(null);
        if (kept) owner.RememberShopPrices(slots);
        return shop;

        // one of the number in the bag that is free and not for sale in this shop
        ItemInstance? Carried(uint vnum) => vnum == 0 ? null : owner.Inventory.Items.OfNumber(vnum).FirstOrDefault(Free);

        bool Free(ItemInstance i) => i.Count > 0 && !owner.IsHeld(i) && slots.All(s => !ReferenceEquals(s.Item, i));
    }

    /// <summary>What stops him from starting a shop at all: asked by the bundle's double-click and again by the opening</summary>
    internal static Action<PlayerEntity>? WhyNotStart(PlayerEntity owner, PrivateShopOptions options)
    {
        if (owner.IsPolymorphed) return p => p.SendText(Texts.Polymorph.NotNow);
        if (owner.WhyNot(Activity.OpenShop) is { } why)
        {
            return p => p.SendText(why.Reason is Reason.Hidden or Reason.Fight ? why.Text! : Texts.PrivateShops.CannotOpen);
        }

        return WhyNotHere(owner, options);
    }

    /// <summary>One of the stack goes: memory and the queued rows change in one step, with no wait, and the client is told</summary>
    private static void UseUp(PlayerEntity owner, ItemInstance bundle)
    {
        var rest = bundle.Count > 1;
        using (owner.BeginWriteUnit())
        {
            if (rest)
            {
                bundle.Count--;
                owner.QueueItem(bundle);
            }
            else
            {
                owner.QueueItemDelete(bundle);
            }
        }

        if (rest)
        {
            owner.SendItem(bundle);
            return;
        }

        var position = (ushort)bundle.Position;
        owner.RemoveItem(bundle);
        owner.SendRemoveItem(bundle.Window, position);
    }

    /// <summary>The sign as it will be shown, or null: empty, too long, with a control or a text tag (|)</summary>
    internal static string? Sign_(string raw)
    {
        var sign = PlayerText.Clean(raw ?? "").Trim();
        if (sign.Length is 0 or > MaxSignLength || sign.Contains('|') || sign.Any(char.IsControl)) return null;
        return sign;
    }

    /// <summary>The sign goes to the owner and to everyone who sees him (<paramref name="to"/> null), or to one player</summary>
    internal void SendSign(IConnection? to, bool taken = false)
    {
        var packet = new ShopSign { Vid = Owner.Vid, Sign = taken ? "" : Sign };
        if (to is not null)
        {
            to.Send(packet);
            return;
        }

        Owner.Connection.Send(packet);
        foreach (var entity in Owner.NearbyEntities)
        {
            if (entity is IPlayerEntity p) p.Connection.Send(packet);
        }
    }

    // ---- looking ------------------------------------------------------------------------------------------

    internal bool InRange(PlayerEntity visitor) =>
        !_closed && ReferenceEquals(visitor.Map, Owner.Map) && visitor.Map is not null &&
        visitor.DistanceTo(Owner) < MaxDistance;

    /// <summary>The visitor sees the shop window: the prices are as they are now and never change while the shop is open</summary>
    internal void Visit(PlayerEntity visitor)
    {
        if (_closed || ReferenceEquals(visitor, Owner)) return;
        visitor.EndQuestions(); // a password or a question of a dialog left unanswered is no reason
        if (visitor.Storage.IsActive)
        {
            visitor.SendText(Texts.PrivateShops.StorageOpen);
            return;
        }

        if (!InRange(visitor))
        {
            visitor.SendText(Texts.PrivateShops.TooFar);
            return;
        }

        visitor.Shop?.Close(visitor);
        visitor.Visiting?.Leave(visitor);
        visitor.Visiting = this;
        visitor.ClosedShop = 0;
        _visitors.Add(visitor);
        var open = new ShopOpen { Vid = Owner.Vid };
        for (var i = 0; i < Slots; i++) open.Items[i] = Show(_slots[i]);
        visitor.Connection.Send(open);
    }

    /// <summary>
    /// The owner clicked on his own shop: the shop as it is now, and from here each sale (the same update the visitors get). He is not a
    /// visitor (no distance, no count of visits) and cannot buy from it; closing the window is <see cref="ShopEndReason.ByOwner"/>.
    /// </summary>
    internal void ShowToOwner()
    {
        if (_closed) return;
        _ownerViewing = true;
        var open = new ShopOpen { Vid = Owner.Vid };
        for (var i = 0; i < Slots; i++) open.Items[i] = Show(_slots[i]);
        Owner.Connection.Send(open);
    }

    private static API.Packets.Shop.ShopItem Show(Slot? slot)
    {
        var shown = new API.Packets.Shop.ShopItem();
        for (var i = 0; i < shown.Bonuses.Length; i++) shown.Bonuses[i] = new ItemBonus();
        if (slot is null) return shown;
        shown.ItemId = slot.Vnum;
        shown.Price = slot.Price;
        shown.Count = slot.Count;
        shown.Position = slot.Position;
        slot.Sockets.AsSpan().CopyTo(shown.Sockets);
        for (var i = 0; i < ItemInstance.ATTRIBUTE_COUNT; i++)
        {
            (shown.Bonuses[i].BonusId, shown.Bonuses[i].Value) = (slot.Attributes[i].Type, slot.Attributes[i].Value);
        }

        return shown;
    }

    /// <summary>The visitor closed the window (or went away): nothing more is sent to him</summary>
    internal void Leave(PlayerEntity visitor)
    {
        if (ReferenceEquals(visitor.Visiting, this)) visitor.Visiting = null;
        _visitors.Remove(visitor);
    }

    // ---- buying -------------------------------------------------------------------------------------------

    /// <summary>
    /// The whole stack of one slot. From the first check to the last change there is no await: two buyers are
    /// served one after the other, the second one finds the slot empty. Anything wrong changes nothing.
    /// </summary>
    internal void Buy(PlayerEntity buyer, byte position)
    {
        if (_closed || ReferenceEquals(buyer, Owner) || !ReferenceEquals(buyer.Visiting, this)) return; // never from his own shop
        if (!InRange(buyer))
        {
            Leave(buyer);
            buyer.Connection.Send(new ShopEnd());
            return;
        }

        if (position >= Slots)
        {
            buyer.Connection.Send(new ShopInvalidPos());
            return;
        }

        if (_slots[position] is not { } slot)
        {
            buyer.Connection.Send(new ShopSoldOut());
            return;
        }

        if (_items.GetItem(slot.Vnum) is { } bound && (bound.AntiFlags & WayOut.PrivateShop) != 0)
        {
            buyer.Connection.Send(new ShopSoldOut()); // bound to its owner after it was put here: it is not sold
            return;
        }

        if (!buyer.CanKeepTrade || !Owner.CanKeepTrade || buyer.Trade is not null)
        {
            buyer.SendText(Texts.PrivateShops.CantBuyNow);
            return;
        }

        if (buyer.Player.Gold < slot.Price)
        {
            buyer.Connection.Send(new ShopNotEnoughMoney());
            return;
        }

        if (YangLimit.RefusesAdding(Owner.Player.Gold, slot.Price))
        {
            buyer.SendText(Texts.PrivateShops.CantBuyNow); // the seller could not hold the yang: not said, a shop is not a ledger
            return;
        }

        if (!StillThere(slot))
        {
            // the bag changed under the shop (never by a player: the item is held): the shop is not to be trusted
            _logger.LogWarning("The private shop of {Owner} has an item that is not where it was: closed", Owner.Player.Id);
            Close(ShopEndReason.Unsafe);
            return;
        }

        using var reason = MoveScope.Begin(MoveReason.PrivateShop); // both sides' lines share one operation
        Complete(buyer, slot, position);
    }

    private void Complete(PlayerEntity buyer, Slot slot, byte position)
    {
        var (seller, bag) = (Owner, (Inventory)Owner.Inventory);
        var oldCell = slot.Item.Position;
        bag.RemoveItem(slot.Item);
        if (!((Inventory)buyer.Inventory).TryPlaceFirstFree(slot.Item))
        {
            (slot.Item.PlayerId, slot.Item.Position) = (seller.Player.Id, oldCell);
            if (!bag.PutBack(slot.Item)) seller.AbortSession("a private shop could not give an item back its slot");
            buyer.Connection.Send(new ShopNoSpaceLeft());
            return;
        }

        seller.Player.Gold += slot.Price; // not SetPoint: that queues the row on its own, outside the unit
        buyer.Player.Gold -= slot.Price;
        _slots[position] = null;

        var unit = PlayerEntity.QueueTradeAsync(seller, buyer, [(slot.Item, buyer.Session)], SaleOf(seller, buyer, slot));
        // what came in is not the buyer's to drop, sell, give or use until the database has decided (a refused unit
        // would leave the thing twice); the same for the yang
        ((Inventory)buyer.Inventory).Mark(slot.Item);
        seller.PendingTrades++;
        buyer.PendingTrades++;
        try
        {
            seller.SendRemoveItem(WindowType.INVENTORY, (ushort)oldCell);
            buyer.SendItem(slot.Item);
            seller.SendPoints();
            buyer.SendPoints();
            buyer.Connection.Send(new ShopOk());
            var empty = new ShopUpdateItem { Position = position, Item = Show(null) };
            foreach (var visitor in _visitors) visitor.Connection.Send(empty);
            if (_ownerViewing) seller.Connection.Send(empty);
            seller.Connection.Send(new ShopUpdatePrice { Gold = (int)seller.Player.Gold });
            seller.SendText(Texts.PrivateShops.Sold, slot.Price);
            buyer.SendText(Texts.PrivateShops.Bought, slot.Price);
            if (_logger.IsEnabled(LogLevel.Information))
            {
                _logger.LogInformation("Private shop sale: item {ItemId} vnum {Vnum} x{Count} for {Price}: {From} to {To}",
                    slot.Item.Id, slot.Vnum, slot.Count, slot.Price, seller.Player.Id, buyer.Player.Id);
            }

            if (ItemsLeft == 0) Close(ShopEndReason.SoldOut);
        }
        finally
        {
            _ = ObserveAsync(unit, slot.Item, seller, buyer); // whatever happens above, the marks are released
        }
    }

    /// <summary>The line of the sale for <c>MarketSales</c>, written in the unit of the sale: prices have one source (no fee in a shop)</summary>
    private static Pallasite.Game.Persistence.Entities.MarketSale? SaleOf(PlayerEntity seller, PlayerEntity buyer, Slot slot) =>
        seller.Connection.AccountId is { } from && buyer.Connection.AccountId is { } to
            ? new Pallasite.Game.Persistence.Entities.MarketSale
            {
                Vnum = slot.Vnum, Count = slot.Count, Price = slot.Price, SellerAccountId = from, BuyerAccountId = to,
                Source = Pallasite.Game.Persistence.Entities.MarketSaleSource.PrivateShop,
            }
            : null;

    /// <summary>The item is still the one that was shown: in the seller's bag at its cell, as it was, not expired</summary>
    private bool StillThere(Slot slot)
    {
        var (item, player) = (slot.Item, Owner);
        return item.PlayerId == player.Player.Id && item.Window == WindowType.INVENTORY &&
               item.Position == slot.Cell && item.Position < player.Inventory.Size &&
               ReferenceEquals(player.Inventory.GetItem((ushort)item.Position), item) && !player.IsExpired(item) &&
               !player.Bag.IsBusy(item) && item.ItemId == slot.Vnum && item.Count == slot.Count && item.Count > 0 &&
               item.Sockets.AsSpan().SequenceEqual(slot.Sockets) &&
               item.Attributes.AsSpan().SequenceEqual(slot.Attributes);
    }

    /// <summary>
    /// What the database says about the sale, off the tick. Refused, or not known, or the queue stopped: memory has a
    /// sale the database may not have, so both sessions end and the next login reads the database.
    /// </summary>
    private async Task ObserveAsync(Task unit, ItemInstance item, PlayerEntity seller, PlayerEntity buyer)
    {
        try
        {
#pragma warning disable VSTHRD003, VSTHRD111 // started by the queue, below the tick
            await unit;
#pragma warning restore VSTHRD003, VSTHRD111
        }
        catch (Exception e)
        {
            _logger.LogError(e, "The sale of {Seller} to {Buyer} was not written; both sessions end",
                seller.Player.Id, buyer.Player.Id);
            seller.AbortSession("its private shop sale was not written");
            buyer.AbortSession("its private shop sale was not written");
        }
        finally
        {
            ((Inventory)buyer.Inventory).Unmark(item);
            seller.PendingTrades--;
            buyer.PendingTrades--;
        }
    }

    // ---- closing ------------------------------------------------------------------------------------------

    /// <summary>
    /// Ends the shop: the visitors' windows close and the sign comes down. Nothing goes back to the owner: the items
    /// never left his bag. Safe to call more than once.
    /// </summary>
    internal void Close(ShopEndReason why)
    {
        if (_closed) return;
        _closed = true;
        if (ReferenceEquals(Owner.OwnShop, this)) Owner.OwnShop = null;
        foreach (var visitor in _visitors.ToArray())
        {
            if (ReferenceEquals(visitor.Visiting, this)) visitor.Visiting = null;
            visitor.ClosedShop = Id; // a buy that comes from this window is refused with a text
            visitor.Connection.Send(new ShopEnd());
        }

        _visitors.Clear();
        if (_ownerViewing && why is not ShopEndReason.ByOwner) Owner.Connection.Send(new ShopEnd()); // his window ends with the shop
        _ownerViewing = false;
        SendSign(null, taken: true);
        if (why is ShopEndReason.SoldOut) Owner.SendText(Texts.PrivateShops.SoldOut);
        else if (why is ShopEndReason.Unsafe) Owner.SendText(Texts.PrivateShops.ClosedUnsafe);
    }
}

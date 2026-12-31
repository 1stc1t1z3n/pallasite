using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.Extensions;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Packets.Exchange;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PlayerUtils;

/// <summary>Why a trade ends without being done, for the player that did not cause it (docs/design/economy/trades.md)</summary>
internal enum TradeEnd
{
    Died,
    Left,
}

/// <summary>
/// One trade between two players, with the rules of the original's trade (4 x 3 window, 12 items at most, yang,
/// both accept) and the guarantees of docs/design/economy/trades.md. Everything here runs on the tick and never waits:
/// the window is only a proposal, and <see cref="Complete"/> looks at the real inventories again, changes the memory
/// of both players in one step and queues one write unit with both characters (ADR-004).
/// </summary>
internal sealed class Trade
{
    /// <summary>The original's longest distance between two players trading</summary>
    internal const int MaxDistance = 1000;

    internal const int Columns = 4, Rows = 3, Cells = Columns * Rows;


    private sealed record Offer(ItemInstance Item, int Slot, int Rows, uint Position, uint Vnum, byte Count,
        int[] Sockets, ItemAttribute[] Attributes);

    private sealed class Side(PlayerEntity player)
    {
        public readonly PlayerEntity Player = player;
        public readonly List<Offer> Offers = [];
        public readonly bool[] Used = new bool[Cells];
        public uint Gold;
        public bool Accepted;
        public bool TookPart; // he asked for it, put something in or accepted
    }

    private readonly Side _first, _second;
    private readonly IItemManager _items;
    private readonly ILogger _logger;
    private bool _over;

    private Trade(PlayerEntity first, PlayerEntity second)
    {
        (_first, _second) = (new Side(first), new Side(second));
        _items = first.ItemManager;
        _logger = first.PlayerLogger;
    }

    private Side SideOf(PlayerEntity player) => ReferenceEquals(_first.Player, player) ? _first : _second;

    private Side Other(Side side) => ReferenceEquals(side, _first) ? _second : _first;

    /// <summary>The item is in this player's window: the handlers that move, use, drop, sell or equip refuse it</summary>
    internal bool Holds(PlayerEntity player, ItemInstance item)
    {
        foreach (var offer in SideOf(player).Offers)
        {
            if (ReferenceEquals(offer.Item, item)) return true;
        }

        return false;
    }

    /// <summary>
    /// The click on another player. Like the original it opens the window on both sides at once (there is no
    /// request to answer); the checks are the original's plus the ones of our windows.
    /// </summary>
    internal static void Start(PlayerEntity me, PlayerEntity other)
    {
        if (ReferenceEquals(me, other) || me.Trade is not null || me.Map is null)
        {
            return;
        }

        // first: ending a dialog runs the rest of its script, which may change what is checked below, on both sides
        me.EndQuestions();
        if (me.WhyNot(Activity.Trade) is { } mine)
        {
            me.SendText(mine.Reason is Reason.Hidden or Reason.Fight ? mine.Text! : Texts.Trade.CannotTradeNow);
            return;
        }

        if (other.RefusesTrades || other.RefusesFrom(me, Friends.BlockMode.Exchange))
        {
            me.SendText(Texts.Trade.RefusedBy, other.Name);
            return;
        }

        if (other.WhyNot(Activity.Trade) is { } why && why.Reason != Reason.Trade) // one already in a trade is told so below (the client has its own reply)
        {
            me.SendText(Texts.Trade.OtherCannotTradeNow, other.Name);
            if (why.Reason == Reason.Hidden) other.SendText(Texts.Refusal.Hidden); // asked by a party mate: he reads why nothing happens
            return;
        }

        if (!ReferenceEquals(me.Map, other.Map) || me.DistanceTo(other) >= MaxDistance)
        {
            me.SendText(Texts.Trade.TooFar);
            return;
        }

        if (!me.TryOpenTrade())
        {
            me.SendText(Texts.Trade.WaitBeforeNext);
            return;
        }

        if (other.Trade is not null || other.IsOnTheWayOut)
        {
            me.Connection.Send(Reply(ExchangeEvent.Already, false));
            me.SendText(Texts.Trade.OtherBusy, other.Name); // the client shows nothing for it
            return;
        }

        if (me.FeatureEvents.TradeStart.Refusal(new(me, other)) is { } refusal)
        {
            me.SendText(refusal);
            return;
        }

        me.Trade = other.Trade = new Trade(me, other);
        me.Trade._first.TookPart = true;
        other.Connection.Send(Reply(ExchangeEvent.Start, false, me.Vid));
        me.Connection.Send(Reply(ExchangeEvent.Start, false, other.Vid));
    }

    /// <summary>An item of the bag goes to the window slot; refused (nothing changes) if it can't be traded or does not fit</summary>
    internal void Add(PlayerEntity who, WindowType window, ushort cell, byte slot)
    {
        var side = SideOf(who);
        // only the bag: the equipment (and anything the client names outside the pages) is never traded
        if (_over || window != WindowType.INVENTORY || cell >= who.Inventory.Size || slot >= Cells ||
            who.Inventory.GetItem(cell) is not { } item || item.Position != cell || item.PlayerId != who.Player.Id ||
            item.Window != WindowType.INVENTORY)
        {
            return;
        }

        if (who.IsHeld(item))
        {
            who.SendText(Texts.Trade.ItemInUse);
            return;
        }

        if (!Tradable(item, out var proto))
        {
            who.SendText(Texts.Trade.ItemNotTradable);
            return;
        }

        var rows = Math.Max((int)proto.Size, 1);
        if (slot / Columns + rows > Rows || Enumerable.Range(0, rows).Any(r => side.Used[slot + r * Columns]))
        {
            who.SendText(Texts.Trade.ItemDoesNotFit);
            return;
        }

        for (var r = 0; r < rows; r++)
        {
            side.Used[slot + r * Columns] = true;
        }

        var offer = new Offer(item, slot, rows, item.Position, item.ItemId, item.Count, [.. item.Sockets],
            [.. item.Attributes]);
        side.Offers.Add(offer);
        side.TookPart = true;
        Annul(side);
        Tell(side, offer, true);
        Tell(Other(side), offer, false);
    }

    private static void Tell(Side to, Offer offer, bool mine)
    {
        var reply = Reply(ExchangeEvent.ItemAdd, mine, offer.Vnum);
        (reply.Cell, reply.Arg3) = ((ushort)offer.Slot, offer.Count);
        offer.Sockets.AsSpan().CopyTo(reply.Sockets);
        for (var i = 0; i < ItemInstance.ATTRIBUTE_COUNT; i++)
        {
            (reply.Bonuses[i].BonusId, reply.Bonuses[i].Value) = (offer.Attributes[i].Type, offer.Attributes[i].Value);
        }

        to.Player.Connection.Send(reply);
    }

    /// <summary>The item in the window slot (named by its first cell) comes out</summary>
    internal void Remove(PlayerEntity who, uint slot)
    {
        var side = SideOf(who);
        var offer = _over ? null : side.Offers.Find(o => o.Slot == slot);
        if (offer is null)
        {
            return;
        }

        side.Offers.Remove(offer);
        for (var r = 0; r < offer.Rows; r++)
        {
            side.Used[offer.Slot + r * Columns] = false;
        }

        Annul(side);
        side.Player.Connection.Send(Reply(ExchangeEvent.ItemDel, true, slot));
        Other(side).Player.Connection.Send(Reply(ExchangeEvent.ItemDel, false, slot));
    }

    /// <summary>The yang offered becomes <paramref name="gold"/> (it replaces the last amount); 0 takes the offer back</summary>
    internal void SetGold(PlayerEntity who, uint gold)
    {
        var side = SideOf(who);
        if (_over || (gold == 0 && side.Gold == 0))
        {
            return;
        }

        if (gold > who.Player.Gold)
        {
            who.Connection.Send(Reply(ExchangeEvent.LessGold, false));
            who.SendText(Texts.Trade.NotThatMuchYang);
            return;
        }

        var other = Other(side);
        var previous = side.Gold;
        side.Gold = gold;
        var tooRich = Overflows(side) ? side : Overflows(other) ? other : null;
        if (tooRich is not null)
        {
            side.Gold = previous; // refused: the offer stays as it was
            who.SendText(Texts.Trade.TooMuchYang, tooRich.Player.Name);
            return;
        }

        side.TookPart |= gold > 0;
        Annul(side);
        side.Player.Connection.Send(Reply(ExchangeEvent.GoldAdd, true, gold));
        other.Player.Connection.Send(Reply(ExchangeEvent.GoldAdd, false, gold));
    }

    /// <summary>What the player would hold when the trade is done, with the offers as they are</summary>
    private long FinalGold(Side side) => (long)side.Player.Player.Gold - side.Gold + Other(side).Gold;

    /// <summary>Ends with the limit or more, and with more than it had: whoever only gives, or has the limit already and receives nothing, is not refused</summary>
    private bool Overflows(Side side)
    {
        var final = FinalGold(side);
        return YangLimit.Refuses(side.Player.Player.Gold, final);
    }

    internal void Accept(PlayerEntity who)
    {
        var side = SideOf(who);
        if (_over || side.Accepted)
        {
            return;
        }

        // before the first acceptance counts: both sessions have to be the live ones, or nothing of this can be saved
        if (!_first.Player.CanKeepTrade || !_second.Player.CanKeepTrade)
        {
            End(Texts.Trade.Cancelled.Line());
            return;
        }

        side.Accepted = side.TookPart = true;
        if (Other(side).Accepted)
        {
            Complete();
            return;
        }

        side.Player.Connection.Send(Reply(ExchangeEvent.Accept, true, 1));
        Other(side).Player.Connection.Send(Reply(ExchangeEvent.Accept, false, 1));
    }

    /// <summary>He asked for it, put something in or accepted</summary>
    internal bool TookPart(PlayerEntity who) => SideOf(who).TookPart;

    internal void CancelBy(PlayerEntity who) =>
        End(ReferenceEquals(who, _first.Player) ? null : Texts.Trade.CancelledBy.Line(who.Name),
            ReferenceEquals(who, _second.Player) ? null : Texts.Trade.CancelledBy.Line(who.Name));

    /// <summary>The player died or left (warp, quit, lost connection, character select)</summary>
    internal void Abort(PlayerEntity who, TradeEnd why) => End((why == TradeEnd.Died ? Texts.Trade.CancelledDied : Texts.Trade.CancelledLeft).Line(who.Name));

    /// <summary>Called by each player's tick: the pair that walked apart (or into another map) is cancelled</summary>
    internal void CheckDistance(PlayerEntity me)
    {
        var other = Other(SideOf(me)).Player;
        if (!_over && (!ReferenceEquals(me.Map, other.Map) || me.DistanceTo(other) >= MaxDistance))
        {
            End(Texts.Trade.CancelledTooFar.Line());
        }
    }

    /// <summary>
    /// A change of the window cancels the acceptances of both sides and tells the other player (a change that came
    /// after one side accepted must never be accepted by the habit of the other)
    /// </summary>
    private void Annul(Side changer)
    {
        if (!_first.Accepted && !_second.Accepted)
        {
            return;
        }

        foreach (var side in (ReadOnlySpan<Side>)[_first, _second])
        {
            if (!side.Accepted) continue;
            side.Accepted = false;
            side.Player.Connection.Send(Reply(ExchangeEvent.Accept, true, 0));
            Other(side).Player.Connection.Send(Reply(ExchangeEvent.Accept, false, 0));
        }

        Other(changer).Player.SendText(Texts.Trade.Changed, changer.Player.Name);
    }

    /// <summary>
    /// The bags could not hold the trade: nothing changed, the window stays open with the acceptances taken back and the
    /// message, so the players can take something out or make room (the original closed it)
    /// </summary>
    private void Reopen(PlayerEntity full)
    {
        foreach (var side in (ReadOnlySpan<Side>)[_first, _second])
        {
            if (side.Accepted)
            {
                side.Accepted = false;
                side.Player.Connection.Send(Reply(ExchangeEvent.Accept, true, 0));
                Other(side).Player.Connection.Send(Reply(ExchangeEvent.Accept, false, 0));
            }

            side.Player.SendText(Texts.Trade.NoSpace, full.Name);
        }
    }

    private bool Tradable(ItemInstance item, out ItemData proto)
    {
        proto = _items.GetItem(item.ItemId)!;
        return proto is not null && (proto.AntiFlags & WayOut.Trade) == 0 && !item.Bound; // bound to its owner: never offered
    }

    /// <summary>The item is still the one that was offered: in the bag at its slot, as it was shown, not expired</summary>
    private bool StillThere(Side side, Offer offer)
    {
        var (item, player) = (offer.Item, side.Player);
        return item.PlayerId == player.Player.Id && item.Window == WindowType.INVENTORY &&
               item.Position == offer.Position && item.Position < player.Inventory.Size &&
               ReferenceEquals(player.Inventory.GetItem((ushort)item.Position), item) && !player.IsExpired(item) &&
               !player.Bag.IsBusy(item) && // a write in flight (use, place, drop...) is not decided yet
               item.ItemId == offer.Vnum && item.Count == offer.Count && item.Count > 0 &&
               item.Sockets.AsSpan().SequenceEqual(offer.Sockets) &&
               item.Attributes.AsSpan().SequenceEqual(offer.Attributes) && Tradable(item, out _);
    }

    /// <summary>Why the trade can't be done as it stands (null: it can); looks at the real state, not the window's</summary>
    private Text? Refusal(Side side)
    {
        var player = side.Player;
        if (!player.CanKeepTrade)
        {
            return Texts.Trade.CancelledCannotTrade;
        }

        foreach (var offer in side.Offers)
        {
            if (!StillThere(side, offer)) return Texts.Trade.CancelledItemChanged;
        }

        if (player.Player.Gold < side.Gold)
        {
            return Texts.Trade.CancelledYangGone;
        }

        return Overflows(side) ? Texts.Trade.CancelledTooMuchYang : null;
    }

    /// <summary>
    /// Both accepted. From the first check to the last change there is no await and no I/O: the tick runs it whole.
    /// Anything wrong cancels the trade and changes nothing; otherwise the items and the yang change hands in memory
    /// and one write unit with both characters is queued. If the database refuses it, neither character has the
    /// trade in it and both sessions end (the queue disconnects them): they come back with what they had.
    /// </summary>
    private void Complete()
    {
        using var reason = MoveScope.Begin(MoveReason.Trade); // the lines of both sides share one operation
        CompleteInScope();
    }

    private void CompleteInScope()
    {
        var (a, b) = (_first, _second);
        if (Refusal(a) is { } whyA)
        {
            End(whyA.Line(a.Player.Name));
            return;
        }

        if (Refusal(b) is { } whyB)
        {
            End(whyB.Line(b.Player.Name));
            return;
        }

        var moves = new List<Move>(a.Offers.Count + b.Offers.Count);
        foreach (var offer in a.Offers) moves.Add(new Move(offer.Item, a.Player, b.Player, offer.Position));
        foreach (var offer in b.Offers) moves.Add(new Move(offer.Item, b.Player, a.Player, offer.Position));

        // out of the bags first, so what leaves a bag makes room for what comes in (the original counted only the free
        // slots), then the incoming ones in, the biggest first, each in the first free slot of its real size
        foreach (var move in moves) ((Inventory)move.From.Inventory).RemoveItem(move.Item);
        foreach (var move in moves.OrderByDescending(m => _items.GetItem(m.Item.ItemId)?.Size ?? 1))
        {
            if (!((Inventory)move.To.Inventory).TryPlaceFirstFree(move.Item))
            {
                Undo(moves);
                Reopen(move.To);
                return;
            }

            move.Placed = true;
        }

        var (goldA, goldB) = ((uint)((long)a.Player.Player.Gold - a.Gold + b.Gold),
            (uint)((long)b.Player.Player.Gold - b.Gold + a.Gold));
        a.Player.Player.Gold = goldA; // not SetPoint: that queues the row on its own, outside the unit
        b.Player.Player.Gold = goldB;

        var unit = QueueUnitAsync(moves, a.Player, b.Player);
        // what came in is not the player's to drop, sell, give or use, nor the yang to throw on the ground, until the
        // database has decided (ObserveAsync): a refused unit would leave the thing twice
        foreach (var move in moves) ((Inventory)move.To.Inventory).Mark(move.Item);
        a.Player.PendingTrades++;
        b.Player.PendingTrades++;
        try
        {
            Notify(moves, a, b);
            LogDone(moves, a, b);
            End(Texts.Trade.Done.Line(b.Player.Name), Texts.Trade.Done.Line(a.Player.Name));
        }
        finally
        {
            _ = ObserveAsync(unit, moves, a.Player, b.Player); // whatever happens above, the marks are released
        }
    }

    private void LogDone(List<Move> moves, Side a, Side b)
    {
        if (_logger.IsEnabled(LogLevel.Information))
        {
            foreach (var move in moves)
            {
                _logger.LogInformation("Trade item {ItemId} vnum {Vnum} x{Count}: {From} to {To}", move.Item.Id,
                    move.Item.ItemId, move.Item.Count, move.From.Player.Id, move.To.Player.Id);
            }

            _logger.LogInformation("Trade done: {First} ({FirstId}) gave {FirstItems} items and {FirstGold} gold, " +
                                   "{Second} ({SecondId}) gave {SecondItems} items and {SecondGold} gold",
                a.Player.Name, a.Player.Player.Id, a.Offers.Count, a.Gold, b.Player.Name, b.Player.Player.Id,
                b.Offers.Count, b.Gold);
        }
    }

    private sealed class Move(ItemInstance item, PlayerEntity from, PlayerEntity to, uint oldPosition)
    {
        public readonly ItemInstance Item = item;
        public readonly PlayerEntity From = from, To = to;
        public readonly uint OldPosition = oldPosition;
        public bool Placed;
    }

    /// <summary>No room: the items that went in come out, the ones that came out go back to their slots (the bags as they were)</summary>
    private static void Undo(List<Move> moves)
    {
        foreach (var move in moves)
        {
            if (move.Placed) ((Inventory)move.To.Inventory).RemoveItem(move.Item);
        }

        foreach (var move in moves)
        {
            (move.Item.PlayerId, move.Item.Position) = (move.From.Player.Id, move.OldPosition);
            move.Placed = false;
            if (!((Inventory)move.From.Inventory).PutBack(move.Item))
            {
                // never: the slot was just freed. Memory would be wrong, so the sessions end and the database decides
                move.From.AbortSession("a trade could not give an item back its slot");
            }
        }
    }

    private static Task QueueUnitAsync(List<Move> moves, PlayerEntity a, PlayerEntity b)
    {
        var rows = new List<(ItemInstance, PlayerSession?)>(moves.Count);
        foreach (var move in moves) rows.Add((move.Item, move.To.Session));
        return PlayerEntity.QueueTradeAsync(a, b, rows);
    }

    /// <summary>The clients: what left a bag, what came into the other, the yang. Their window closes after (End)</summary>
    private static void Notify(List<Move> moves, Side a, Side b)
    {
        foreach (var move in moves)
        {
            move.From.ClearShortcutsOf((ushort)move.OldPosition); // the item left the bag: the shortcut to it goes
            move.From.SendRemoveItem(WindowType.INVENTORY, (ushort)move.OldPosition);
        }

        foreach (var move in moves) move.To.SendItem(move.Item);
        if (a.Gold != 0 || b.Gold != 0)
        {
            a.Player.SendPoints();
            b.Player.SendPoints();
        }
    }

    /// <summary>
    /// What the database says about the unit, off the tick. Refused, or not known, or the queue stopped: memory has a
    /// trade the database may not have, so both sessions end and the next login reads the database.
    /// </summary>
    private async Task ObserveAsync(Task unit, List<Move> moves, PlayerEntity a, PlayerEntity b)
    {
        try
        {
            // back on the tick (the context of the caller), where the marks and the counters are changed
#pragma warning disable VSTHRD003, VSTHRD111 // started by the queue, below the tick
            await unit;
#pragma warning restore VSTHRD003, VSTHRD111
        }
        catch (Exception e)
        {
            _logger.LogError(e, "The trade of {First} and {Second} was not written; both sessions end",
                a.Player.Id, b.Player.Id);
            a.AbortSession("its trade was not written");
            b.AbortSession("its trade was not written");
        }
        finally
        {
            foreach (var move in moves) ((Inventory)move.To.Inventory).Unmark(move.Item);
            a.PendingTrades--;
            b.PendingTrades--;
        }
    }

    private void End(TextLine message) => End(message, message);

    /// <summary>Closes the window of both players, each with its message (null: none)</summary>
    private void End(TextLine? forFirst, TextLine? forSecond)
    {
        if (_over) return;
        _over = true;
        foreach (var (side, message) in ((Side, TextLine?)[])[(_first, forFirst), (_second, forSecond)])
        {
            if (ReferenceEquals(side.Player.Trade, this)) side.Player.Trade = null;
            if (side.TookPart) side.Player.NoteWindowClosed();
            side.Player.Connection.Send(Reply(ExchangeEvent.End, false));
            if (message is { } line) side.Player.SendText(line);
        }
    }

    private static ExchangeReply Reply(ExchangeEvent e, bool mine, uint arg1 = 0) =>
        new() { Event = e, IsMe = (byte)(mine ? 1 : 0), Arg1 = arg1 };
}

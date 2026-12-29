using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Persistence;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.World.Entities;

// Sorting the bag (S2-67): one command, one write unit, all or nothing. The plan is BagSort (pure); this applies it the way a store
// or a join does: the memory first (the cells are taken in the same stretch as the check, so nothing that runs while the rows are saved
// can take one), the rows in one unit, and every count and cell put back when the database refuses.
public partial class PlayerEntity
{
    /// <summary>At most one sort in this many milliseconds for a player</summary>
    internal const double SortBagIntervalMs = 5_000;

    private long _sortedAt;
    private bool _sortedBefore;

    // the sort asks WhyNot(Activity.Sort): no trade, shop, private shop, dialog, sash or storage window open and no write of a trade in flight
    // (an upgrade in flight holds its items: <see cref="IsHeld"/>)

    /// <summary>What a sort did: the cells and shortcuts the client was told, and how many packets that was</summary>
    internal readonly record struct SortResult(bool Done, int Packets);

    /// <summary>
    /// Sorts the bag only (not what is worn, not the other windows): the stacks of one item that may join are joined (the rules
    /// of <see cref="PlayerUtils.Inventory.CanStack"/> and its maximum), the rest is ordered by kind, item and count. The shortcuts follow their items.
    /// The client gets one packet for each cell whose content changed (a full bag: at most one for each cell, 180) and one for each shortcut
    /// that moved (at most 8), and nothing for what stayed. A refused write puts everything back and throws <see cref="DeadLetterException"/>; an
    /// unknown outcome ends the session (<see cref="KnownNotWritten"/>). Nothing is created or lost: the counts add up per item.
    /// </summary>
    internal async Task<SortResult> SortBagAsync()
    {
        if (RefuseInQuiz()) return default;

        if (WhyNot(Activity.Sort) is not null || Bag.Sealed || Bag.AnyBusy || Bag.ItemList.Any(IsHeldElsewhere)) // an elixir that is on is sorted with the rest
        {
            this.SendText(Texts.BagSort.Busy);
            return default;
        }

        var now = _time.GetTimestamp();
        if (_sortedBefore && _time.GetElapsedTime(_sortedAt, now).TotalMilliseconds < SortBagIntervalMs)
        {
            this.SendText(Texts.BagSort.TooFast);
            return default;
        }

        (_sortedAt, _sortedBefore) = (now, true);
        var bag = Bag;
        var items = bag.ItemList.Where(i => i.Window == WindowType.INVENTORY && i.Position < bag.Size).OrderBy(i => i.Position).ToList();
        var (width, height, pages) = bag.Layout;
        var entries = items.Select((item, index) => new BagSort.Entry(index, item.ItemId, item.Count, bag.CellsOf(item), bag.SortKindOf(item),
            bag.CanStack(item) && item.Count <= PlayerUtils.Inventory.MaxStack, (int)item.Position, item.Bound,
            (item.Sockets[0], item.Sockets[1], item.Sockets[2]))).ToList();
        if (BagSort.Sort(entries, width, height, pages, PlayerUtils.Inventory.MaxStack) is not { } plan) return default;

        // what changes: a new cell, a new count, or gone into another stack
        var changed = new List<(ItemInstance Item, uint From, byte Count, BagSort.Placed To)>();
        foreach (var to in plan.Items)
        {
            var item = items[to.Index];
            if (to.Position != item.Position || to.Count != item.Count) changed.Add((item, item.Position, item.Count, to));
        }

        if (changed.Count == 0) return new SortResult(true, 0);
        if (!changed.All(c => bag.IsInCell(c.Item)))
        {
            this.SendText(Texts.BagSort.Busy); // the cells and the list disagree: something is going on that the marks do not say
            return default;
        }

        // While it is written the tick goes on: every item of the bag is held (nothing is dropped, sold, used, moved or given) and
        // the bag takes none (a pickup, purchase, reward, trade or unequip finds it full). So the undo below meets the bag as the sort left it.
        foreach (var item in items) bag.Mark(item);
        bag.Sealed = true;
        var committing = false;
        try
        {
            using var unit = BeginCommitUnit();
            try
            {
                bag.Detach(changed.Select(c => c.Item)); // checked above: each is in its cell
                foreach (var (item, _, _, to) in changed)
                {
                    item.Position = (uint)to.Position;
                    item.Count = (byte)to.Count;
                }

                if (!bag.Attach(changed.Where(c => c.To.Count > 0).Select(c => c.Item)))
                {
                    throw new InvalidOperationException("The plan of the sort put two items in one cell"); // never: the plan is checked; before any write
                }
                // one operation for the whole sort: the joins write their lines under it, a move of cells writes none
                using (MoveScope.Begin(MoveReason.BagSorted))
                {
                    foreach (var (item, _, _, to) in changed)
                    {
                        if (to.Count == 0) await _itemRepository.DeleteItemAsync(item);
                        else await _itemRepository.SaveItemToDatabaseAsync(item);
                    }
                }

                committing = true;
                await unit.CommitAsync();
            }
            catch (Exception e)
            {
                if (WriteWasNotDone(e, committing, unit, "sort of the bag"))
                {
                    // the client was told nothing yet. Only the items the sort changed go back, in place: what else is in the bag
                    // is as it was (held and sealed), so nothing is rebuilt from the old picture
                    var detached = bag.Detach(changed.Where(c => c.Item.Count > 0).Select(c => c.Item));
                    foreach (var (item, from, count, _) in changed) (item.Position, item.Count) = (from, count);
                    if (!detached || !bag.Attach(changed.Select(c => c.Item)))
                    {
                        AbortSession("the bag could not be put back after a refused sort"); // never, but memory and database would differ
                    }
                }

                throw;
            }
        }
        finally
        {
            bag.Sealed = false;
            foreach (var item in items) bag.Unmark(item);
        }

        var packets = SendSortedBag(changed, items);
        foreach (var (item, _, _, _) in changed) await ForgetCachedAfterCommitAsync(item);
        return new SortResult(true, packets);
    }

    /// <summary>Tells the client the cells that changed: a cell that is empty now, or holds another item or count; and the shortcuts</summary>
    private int SendSortedBag(List<(ItemInstance Item, uint From, byte Count, BagSort.Placed To)> changed, List<ItemInstance> items)
    {
        var packets = 0;
        var occupiedNow = new HashSet<uint>(changed.Where(c => c.To.Count > 0).Select(c => (uint)c.To.Position));
        // the cells that held a changed item and hold none now go empty; the others get their item
        foreach (var (_, from, _, _) in changed)
        {
            if (occupiedNow.Contains(from)) continue; // a changed item sits there now: its packet replaces what the cell held
            this.SendRemoveItem(WindowType.INVENTORY, (ushort)from);
            packets++;
        }

        // an item that moved off a cell no longer holds it; the cell's new item (if any) is set below. A sent count of an item that
        // only changed its count is its own cell
        foreach (var (item, _, _, to) in changed)
        {
            if (to.Count == 0) continue;
            this.SendItem(item);
            packets++;
        }

        var target = new Dictionary<ushort, ushort>();
        foreach (var (item, from, _, to) in changed)
        {
            target[(ushort)from] = to.Count > 0 ? (ushort)to.Position : (ushort)items[to.MergedInto].Position;
        }

        if (QuickSlotBar is QuickSlotBar bar) bar.Follow(cell => target.TryGetValue(cell, out var moved) ? moved : cell);
        return packets;
    }
}

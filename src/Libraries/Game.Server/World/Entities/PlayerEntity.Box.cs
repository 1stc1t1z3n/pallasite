using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Drops;

namespace Pallasite.Game.World.Entities;

// Boxes with prizes (S2-68, docs/design/item-boxes.md): one use of the box item, one write unit for the box that goes and what comes
// (items, yang, experience), all or nothing. Decided and changed in one step with no await, the way a quest reward is (Quest.CompleteAsync).
public partial class PlayerEntity
{
    /// <summary>What opening a box did</summary>
    internal enum BoxResult { Opened, NoSpace, TooMuchYang, Unavailable }

    /// <summary>
    /// Opens <paramref name="box"/> (one of its stack) with its <paramref name="group"/>. Refused, with the box untouched, when there is
    /// no room for the result that needs the most room, or the most yang a result gives would take the player to the yang
    /// limit: both are asked before the roll, so a refused box cannot be opened again and again until a small prize falls. The room of the
    /// box itself is not counted. A refused database puts back every count, the box, the yang and the experience, and throws
    /// <see cref="DeadLetterException"/>; an unknown outcome ends the session (<see cref="WriteWasNotDone"/>).
    /// </summary>
    internal async Task<BoxResult> OpenBoxAsync(ItemInstance box, BoxGroup group)
    {
        ArgumentNullException.ThrowIfNull(box);
        ArgumentNullException.ThrowIfNull(group);
        var bag = Bag;
        if (!CanReceiveReward || RewardPending || IsHeld(box) || box.Window != WindowType.INVENTORY || box.Position >= bag.Size ||
            !ReferenceEquals(bag.GetItem((ushort)box.Position), box) || box.Count == 0)
        {
            return BoxResult.Unavailable;
        }

        int CellsOf(uint vnum) => Math.Max((int)(_itemManager.GetItem(vnum)?.Size ?? 1), 1);

        // the worst case first (the roll comes after it, so nothing is learned by trying)
        if (YangLimit.RefusesAdding(Player.Gold, group.BiggestYang())) return BoxResult.TooMuchYang;
        var undoWorst = TryStage(group.BiggestItems(CellsOf), out _, out _);
        if (undoWorst is null) return BoxResult.NoSpace;
        undoWorst();

        // the box is held and its count read before anything is staged: a prize of its own kind must not join its stack, or a refusal
        // would put back the count that included it
        var boxCount = box.Count;
        bag.Mark(box);
        var rolled = group.Roll(Random);
        var yang = rolled.Where(r => r.Kind == BoxKind.Yang).Sum(r => (long)r.Count);
        var experience = rolled.Where(r => r.Kind == BoxKind.Experience).Sum(r => (long)r.Count);
        var undo = TryStage(rolled.Where(r => r.Kind == BoxKind.Item), out var placed, out var joins);
        if (undo is null)
        {
            // the worst case fitted, so a roll of it cannot fail: if it does the staging is not monotonic. Nothing was touched, and it is told
            _logger.LogWarning("A box {Box} of {Player} found no room for a roll after the worst case fitted: refused", box.ItemId, Player.Id);
            bag.Unmark(box);
            return BoxResult.NoSpace;
        }
        var joined = joins.Select(j => j.Stack).Distinct().ToList();
        foreach (var item in placed) if (item.Id == Guid.Empty) item.Id = Guid.NewGuid();

        var levelBefore = GetPoint(EPoint.LEVEL);
        using var move = MoveScope.BeginWithLines(MoveReason.BoxOpened); // one operation, every line with its item
        foreach (var item in placed) bag.Mark(item);
        foreach (var stack in joined) bag.Mark(stack);
        RewardPending = true;
        var committing = false;
        try
        {
            using var unit = BeginCommitUnit();
            try
            {
                if (experience > 0) AddPoint(EPoint.EXPERIENCE, (int)Math.Min(experience, int.MaxValue)); // first: it does the most (a level up)
                if (boxCount == 1) QueueItemDelete(box);
                else
                {
                    box.Count--;
                    QueueItem(box);
                }

                foreach (var stack in joined) QueueItem(stack);
                foreach (var item in placed) QueueItem(item);
                Player.Gold += (uint)yang;
                SavePlayerSnapshot();
                committing = true;
                await unit.CommitAsync();
            }
            catch (Exception e)
            {
                if (WriteWasNotDone(e, committing, unit, "open of a box"))
                {
                    undo();
                    box.Count = boxCount;
                    // only what this opening added: the yang may have changed while the write was awaited (a flow behind it is refused
                    // with it and takes back its own)
                    Player.Gold -= Math.Min(Player.Gold, (uint)yang);
                    if (GetPoint(EPoint.LEVEL) == levelBefore) Player.Experience = AddedExperience(Player.Experience, -(int)Math.Min(experience, int.MaxValue)); // as the yang: what it added
                    else AbortSession("a box gave a level that the database refused"); // the level up cannot be taken back here
                }

                throw;
            }
        }
        finally
        {
            bag.Unmark(box);
            foreach (var item in placed) bag.Unmark(item);
            foreach (var stack in joined) bag.Unmark(stack);
            RewardPending = false;
        }

        if (boxCount == 1)
        {
            RemoveItem(box);
            this.SendRemoveItem(box.Window, (ushort)box.Position);
            await box.DestroyAsync(_cacheManager);
        }
        else
        {
            this.SendItem(box);
        }

        if (!CanReceiveReward) return BoxResult.Opened; // left meanwhile: the database has it, the client is gone
        foreach (var stack in joined) this.SendItem(stack);
        foreach (var item in placed) this.SendItem(item);
        foreach (var r in rolled)
        {
            switch (r.Kind)
            {
                case BoxKind.Item:
                    this.SendText(Texts.Boxes.GotItem, r.Count, _itemManager.GetItem(r.Vnum)?.TranslatedName ?? r.Vnum.ToString());
                    break;
                case BoxKind.Yang:
                    this.SendText(Texts.Boxes.GotYang, r.Count);
                    break;
                default:
                    this.SendText(Texts.Boxes.GotExperience, r.Count);
                    break;
            }
        }

        this.SendPoints();
        return BoxResult.Opened;
    }

    /// <summary>
    /// Puts new items for <paramref name="results"/> in the bag in memory only (the biggest first, joining the stacks of their kind,
    /// as <see cref="StoreAsync"/> does) and returns the undo, or null, with nothing changed, when one does not fit
    /// </summary>
    private Action? TryStage(IEnumerable<BoxEntry> results, out List<ItemInstance> placed,
        out List<(ItemInstance Stack, byte Add)> joins)
    {
        var made = new List<ItemInstance>();
        foreach (var r in results)
        {
            var proto = _itemManager.GetItem(r.Vnum);
            if (proto is not null) made.Add(_itemManager.CreateItem(proto, (byte)r.Count));
        }

        var bag = Bag;
        var staged = new List<(ItemInstance Stack, byte Add)>();
        var counts = made.ToDictionary(x => x, x => x.Count);

        void Undo()
        {
            foreach (var (stack, add) in staged) stack.Count -= add;
            foreach (var (item, count) in counts)
            {
                if (item.Count > 0 && bag.ItemList.Contains(item)) bag.RemoveItem(item);
                item.Count = count;
            }
        }

        foreach (var item in made.OrderByDescending(x => _itemManager.GetItem(x.ItemId)?.Size ?? 1))
        {
            if (bag.TryStageStore(item, staged, IsHeld)) continue;
            Undo();
            (placed, joins) = ([], []);
            return null;
        }

        placed = [.. made.Where(x => x.Count > 0)]; // what took a slot; the rest of the items joined stacks
        joins = staged;
        return Undo;
    }
}

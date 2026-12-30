using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.Game.Persistence;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.World.Entities;

// Stacks of the bag: what a new item does with the stacks that are already there, and joining and splitting by moving.
// Every join or split is one write unit that is committed before the memory and the client follow: a refused database
// puts every count back, and the items involved are held (Inventory.Mark) until it is decided.
public partial class PlayerEntity
{
    /// <summary>
    /// <see cref="StoreAsync"/> with all or nothing for any player (a command): the plain placement for one that is not a
    /// <see cref="PlayerEntity"/>. False when it does not fit.
    /// </summary>
    internal static async Task<bool> GiveAsync(IPlayerEntity target, ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target is PlayerEntity player) return (await player.StoreAsync(item, allOrNothing: true)).Stored > 0;
        if (!await target.Inventory.PlaceItemAsync(item)) return false;
        target.SendItem(item);
        return true;
    }

    /// <summary>What <see cref="StoreAsync"/> did: units that found a place and whether the item itself sits in a slot now</summary>
    internal readonly record struct StoreResult(byte Stored, bool Placed);

    /// <summary>
    /// Puts a new item (not in the bag or the database) in the bag the way the original does: the stacks of
    /// its kind first, in slot order, up to <see cref="PlayerUtils.Inventory.MaxStack"/> each, then the first free slot with what is left.
    /// <paramref name="allOrNothing"/>: stores nothing unless all of it fits (a purchase, a reward, a command). Without it
    /// what fits is stored (a pickup): <paramref name="item"/> keeps in <see cref="ItemInstance.Count"/> what did not. Sends the
    /// client the stacks it changed and the item if it was placed. The caller opens the <see cref="MoveScope"/>; one write
    /// unit, or the caller's own. A refusal puts everything back and throws <see cref="DeadLetterException"/>.
    /// </summary>
    internal async Task<StoreResult> StoreAsync(ItemInstance item, bool allOrNothing)
    {
        ArgumentNullException.ThrowIfNull(item);
        Bag.Mark(item);
        try
        {
            return await StoreMarkedAsync(item, allOrNothing);
        }
        finally
        {
            Bag.Unmark(item);
        }
    }

    private async Task<StoreResult> StoreMarkedAsync(ItemInstance item, bool allOrNothing)
    {
        var plan = Bag.PlanJoins(item, IsHeld);
        var joined = plan.Sum(p => p.Add);
        var rest = item.Count - joined;
        var hasSlot = rest == 0 || Bag.HasFreeSlotFor(item);
        if (!hasSlot && (allOrNothing || joined == 0))
        {
            return default;
        }

        var total = item.Count;
        if (item.Id == Guid.Empty) item.Id = Guid.NewGuid(); // the joins' lines name the item they took from
        foreach (var (stack, _) in plan) Bag.Mark(stack);
        var placed = false;
        var applied = 0; // joins whose count was raised
        var committing = false;
        try
        {
            using var unit = BeginCommitUnit();
            try
            {
                // The slot first: taken in the same stretch as the check above (no await between), so nothing that runs while
                // the rows are saved can take it, and an all-or-nothing store never ends partial
                item.Count = (byte)rest;
                if (rest > 0 && hasSlot)
                {
                    placed = await Inventory.PlaceItemAsync(item);
                    if (!placed && (allOrNothing || joined == 0))
                    {
                        item.Count = (byte)total;
                        return default;
                    }
                }

                using (MoveScope.Begin(MoveScope.Current?.Reason ?? MoveReason.PickedUp, item.Id))
                {
                    foreach (var (stack, add) in plan)
                    {
                        stack.Count += add;
                        applied++;
                        await _itemRepository.SaveItemToDatabaseAsync(stack);
                    }
                }

                committing = true;
                await unit.CommitAsync();
            }
            catch (Exception e)
            {
                if (!WriteWasNotDone(e, committing, unit, "store of an item"))
                {
                    throw;
                }

                for (var i = 0; i < applied; i++) plan[i].Stack.Count -= plan[i].Add;
                item.Count = (byte)total;
                // asked of the inventory itself: a cache step after the write that throws leaves the item in the bag while
                // `placed` was never assigned. Its cache entry (written before the commit) goes with it
                if (Inventory.Items.Contains(item))
                {
                    Inventory.RemoveItem(item);
                    await ForgetCachedAfterCommitAsync(item);
                }

                throw;
            }
        }
        finally
        {
            foreach (var (stack, _) in plan) Bag.Unmark(stack);
        }

        foreach (var (stack, _) in plan)
        {
            this.SendItem(stack);
            await ForgetCachedAfterCommitAsync(stack);
        }

        if (placed) this.SendItem(item);
        return new StoreResult((byte)(joined + (placed ? item.Count : 0)), placed);
    }

    /// <summary>
    /// The one rule of a store, a join and a split when they fail, so the memory and the database agree. True: nothing was written
    /// (the exception came before the commit was asked for, so the unit is dropped, or the commit was refused or the queue
    /// stopped), and the caller puts every count back. False: the outcome is unknown (the commit failed some other way, the row
    /// may be stored), nothing is put back and the session ends, so the next login reads the database. A flow inside a
    /// bigger unit (a purchase) leaves it to the flow that owns it: false and no close.
    /// </summary>
    private bool WriteWasNotDone(Exception e, bool committing, WriteBehindQueue.UnitScope unit, string what) =>
        unit.IsOwner && KnownNotWritten(e, committing, what);

    /// <summary>
    /// The rule itself, for a flow that owns or not its unit: true when the failure leaves nothing written (before the commit was
    /// asked for, refused, or the queue stopped); false, with the session ended and the error logged, when the commit's outcome
    /// is unknown. The flow puts its memory back only on true.
    /// </summary>
    internal bool KnownNotWritten(Exception e, bool committing, string what, bool conflictWroteNothing = false)
    {
        // a conflict of the market is the hold of a listing or a take: nothing of the unit was written and memory goes back. In the bag, the stacks,
        // the refine, the boxes and the rewards a conflict means memory and database disagree about the player's own items: the session ends.
        if (!committing || e is DeadLetterException or WriteBehindStoppedException or StorageConflictException { NameMark: true } || (conflictWroteNothing && e is StorageConflictException { Market: true })) return true;
        _logger.LogError(e, "The outcome of the write of a {What} of {Name} is unknown: the session ends", what, Name);
        CloseConnection();
        return false;
    }

    /// <summary>The cache entry goes after the commit: the row is stored, so a cache failure never undoes what was done</summary>
    private async Task ForgetCachedAfterCommitAsync(ItemInstance item)
    {
        try
        {
            await ForgetCachedItemAsync(item);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            _logger.LogWarning(e, "The cache entry of item {Id} was not removed after its commit", item.Id);
        }
    }

    /// <summary>The two are stacks of the same plain item and nothing holds either (a trade, a shop, a write in flight)</summary>
    internal bool CanJoinStacks(ItemInstance source, ItemInstance target) =>
        source.Window == WindowType.INVENTORY && target.Window == WindowType.INVENTORY &&
        (source.Position < Inventory.Size || Bag.IsBeltCell(source.Position)) &&
        (target.Position < Inventory.Size || BeltTakes(target, (ushort)target.Position)) && Bag.CanJoin(source, target) &&
        !IsHeld(source) && !IsHeld(target);

    /// <summary>
    /// Moving a stack over another of the same kind: up to <paramref name="count"/> (0: the whole stack) goes to the
    /// target until it has <see cref="Inventory.MaxStack"/>; the rest stays. False when nothing could move.
    /// </summary>
    internal async Task<bool> JoinStacksAsync(ItemInstance source, ItemInstance target, byte count)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        // in int: a target above the maximum (an old stack, a command) has no room, it must not wrap to a big one
        var room = Math.Max(0, PlayerUtils.Inventory.MaxStack - target.Count);
        var add = (byte)Math.Min(Math.Min(count == 0 ? source.Count : count, source.Count), room);
        if (add == 0 || !CanJoinStacks(source, target)) return false;

        Bag.Mark(source);
        Bag.Mark(target);
        var (sourceCount, targetCount, from) = (source.Count, target.Count, (ushort)source.Position);
        var committing = false;
        try
        {
            using var unit = BeginCommitUnit();
            try
            {
                // all that can fail in memory is done: from here only rows are queued
                using (MoveScope.Begin(MoveReason.StackMerged))
                {
                    if (add == source.Count)
                    {
                        await _itemRepository.DeleteItemAsync(source);
                    }
                    else
                    {
                        source.Count -= add;
                        await _itemRepository.SaveItemToDatabaseAsync(source);
                    }
                }

                using (MoveScope.Begin(MoveReason.StackMerged, source.Id))
                {
                    target.Count += add;
                    await _itemRepository.SaveItemToDatabaseAsync(target);
                }

                committing = true;
                await unit.CommitAsync();
            }
            catch (Exception e)
            {
                if (WriteWasNotDone(e, committing, unit, "join of stacks"))
                {
                    (source.Count, target.Count) = (sourceCount, targetCount);
                }

                throw;
            }
        }
        finally
        {
            Bag.Unmark(target);
            Bag.Unmark(source);
        }

        if (add == sourceCount)
        {
            ShortcutsGoOn(source);
            Inventory.RemoveItem(source);
            this.SendRemoveItem(WindowType.INVENTORY, from);
            await source.DestroyAsync(_cacheManager);
        }
        else
        {
            this.SendItem(source);
            await ForgetCachedAfterCommitAsync(source);
        }

        this.SendItem(target);
        await ForgetCachedAfterCommitAsync(target);
        return true;
    }

    /// <summary>
    /// Moving part of a stack (<paramref name="count"/> less than its count) to a free slot: the stack keeps the rest and
    /// the new one is the same plain item. The log points the new one to the stack it came from. False when it cannot be done.
    /// </summary>
    internal async Task<bool> SplitStackAsync(ItemInstance source, ushort position, byte count)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (count == 0 || count >= source.Count || (position >= Inventory.Size && !BeltTakes(source, position)) || source.Window != WindowType.INVENTORY ||
            (source.Position >= Inventory.Size && !Bag.IsBeltCell(source.Position)) || !Bag.CanStack(source) || IsHeld(source)) return false;

        var part = new ItemInstance { ItemId = source.ItemId, Count = count, Bound = source.Bound, Sockets = [.. source.Sockets] };
        if (!Inventory.IsSpaceAvailable(part, position)) return false;

        Bag.Mark(source);
        var placed = false;
        var sourceCount = source.Count;
        var committing = false;
        try
        {
            using var unit = BeginCommitUnit();
            try
            {
                // The slot first, in the same stretch as the check above: taken before any row is queued, so nothing that runs
                // while the rows are saved can take it, and a split that cannot be placed writes nothing
                source.Count -= count;
                using (MoveScope.Begin(MoveReason.StackSplit, source.Id))
                {
                    placed = await Inventory.PlaceItemAsync(part, position);
                }

                if (!placed)
                {
                    source.Count = sourceCount;
                    return false;
                }

                using (MoveScope.Begin(MoveReason.StackSplit))
                {
                    await _itemRepository.SaveItemToDatabaseAsync(source);
                }

                committing = true;
                await unit.CommitAsync();
            }
            catch (Exception e)
            {
                if (WriteWasNotDone(e, committing, unit, "split of a stack"))
                {
                    source.Count = sourceCount;
                    // asked of the inventory itself (see StoreMarkedAsync), and the cache entry goes with it
                    if (Inventory.Items.Contains(part) || Bag.IsBeltCell(part.Position) && Bag.IsInCell(part))
                    {
                        Inventory.RemoveItem(part);
                        await ForgetCachedAfterCommitAsync(part);
                    }
                }

                throw;
            }
        }
        finally
        {
            Bag.Unmark(source);
        }

        this.SendItem(source);
        this.SendItem(part);
        await ForgetCachedAfterCommitAsync(source);
        return true;
    }
}

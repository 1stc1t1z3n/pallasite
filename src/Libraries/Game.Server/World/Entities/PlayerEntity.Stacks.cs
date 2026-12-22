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
        foreach (var (stack, _) in plan) Bag.Mark(stack);
        var placed = false;
        try
        {
            try
            {
                using var unit = BeginWriteUnit();
                foreach (var (stack, add) in plan)
                {
                    stack.Count += add;
                    await _itemRepository.SaveItemToDatabaseAsync(stack);
                }

                item.Count = (byte)rest;
                if (rest > 0 && hasSlot) placed = await Inventory.PlaceItemAsync(item);
                await unit.CommitAsync();
            }
            catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
            {
                // the unit was refused: nothing was written. Any other exception (a cache step after the write) leaves
                // what the unit holds, which the database gets, as a placement always did
                foreach (var (stack, add) in plan) stack.Count -= add;
                item.Count = (byte)total;
                if (placed && Inventory.Items.Contains(item)) Inventory.RemoveItem(item);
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
        source.Position < Inventory.Size && target.Position < Inventory.Size && Bag.CanJoin(source, target) &&
        !IsHeld(source) && !IsHeld(target);

    /// <summary>
    /// Moving a stack over another of the same kind: up to <paramref name="count"/> (0: the whole stack) goes to the
    /// target until it has <see cref="Inventory.MaxStack"/>; the rest stays. False when nothing could move.
    /// </summary>
    internal async Task<bool> JoinStacksAsync(ItemInstance source, ItemInstance target, byte count)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        var add = (byte)Math.Min(Math.Min(count == 0 ? source.Count : count, source.Count), PlayerUtils.Inventory.MaxStack - target.Count);
        if (add == 0 || !CanJoinStacks(source, target)) return false;

        Bag.Mark(source);
        Bag.Mark(target);
        var (sourceCount, targetCount, from) = (source.Count, target.Count, (ushort)source.Position);
        try
        {
            try
            {
                using var unit = BeginWriteUnit();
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

                await unit.CommitAsync();
            }
            catch
            {
                (source.Count, target.Count) = (sourceCount, targetCount);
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
        if (count == 0 || count >= source.Count || position >= Inventory.Size || source.Window != WindowType.INVENTORY ||
            source.Position >= Inventory.Size || !Bag.CanStack(source) || IsHeld(source)) return false;

        var part = new ItemInstance { ItemId = source.ItemId, Count = count };
        if (!Inventory.IsSpaceAvailable(part, position)) return false;

        Bag.Mark(source);
        var placed = false;
        var sourceCount = source.Count;
        try
        {
            try
            {
                using var unit = BeginWriteUnit();
                using (MoveScope.Begin(MoveReason.StackSplit))
                {
                    source.Count -= count;
                    await _itemRepository.SaveItemToDatabaseAsync(source);
                }

                using (MoveScope.Begin(MoveReason.StackSplit, source.Id))
                {
                    placed = await Inventory.PlaceItemAsync(part, position);
                }

                if (!placed) throw new InvalidOperationException("The slot of a split was free and then it was not");
                await unit.CommitAsync();
            }
            catch
            {
                source.Count = sourceCount;
                if (placed && Inventory.Items.Contains(part)) Inventory.RemoveItem(part);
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

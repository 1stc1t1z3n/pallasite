using Microsoft.Extensions.Logging;
using Pallasite.API.Extensions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Persistence;

namespace Pallasite.Game.World.Entities;

// What goes and what comes as one write unit, all or nothing: the box that is used up (or one step of its stack) and the prizes, the
// state step of a quest and its reward. The one place of the rule; OpenBoxAsync and Quest.CompleteAsync only decide what is given.
public partial class PlayerEntity
{
    /// <summary>What one grant is</summary>
    /// <param name="Items">New items (not in the bag yet) that are given</param>
    /// <param name="Gold">Yang that comes (the caller checked the limit)</param>
    /// <param name="Experience">Experience that comes</param>
    /// <param name="Spend">An item of the bag that goes: one of its stack (all of it if it is one)</param>
    /// <param name="InUnit">What the caller queues in the unit besides (the state of a quest)</param>
    /// <param name="Undo">
    /// Puts back what <paramref name="InUnit"/> changed in memory. It runs once, after the grant's own restorations, only when the unit is known not to be
    /// written (refused, the queue stopped, or the failure came before the commit was asked for); never after a commit, never when the outcome is unknown,
    /// and never for a grant inside a bigger unit: the flow that owns that unit puts its things back. <paramref name="InUnit"/> may have run only in part or not
    /// at all, so an Undo restores values saved before it ran and never reverses steps. An Undo that throws is logged and the refusal goes on
    /// </param>
    /// <param name="SpendCount">How many of <paramref name="Spend"/> go (at most its stack): all of the item when it is its whole stack</param>
    /// <param name="Takes">Other stacks of the bag that go, each once, with how many of each</param>
    /// <param name="Cost">Yang that goes: refused as unavailable when he has less</param>
    /// <param name="ConflictRefuses">
    /// <paramref name="InUnit"/> queued a claim the database may refuse (<see cref="StorageConflictException"/>): that refusal writes nothing and
    /// puts everything back, where for any other grant it means memory and database disagree and the session ends. Because the yang may come
    /// back, it is also held as a purchase holds it: no snapshot of the player is written on its own until the outcome is known
    /// </param>
    internal readonly record struct Grant(IReadOnlyList<ItemInstance> Items, uint Gold = 0, long Experience = 0,
        ItemInstance? Spend = null, Action? InUnit = null, byte SpendCount = 1, Action? Undo = null, IReadOnlyList<(ItemInstance Item, byte Count)>? Takes = null, uint Cost = 0, bool ConflictRefuses = false);

    /// <summary>Why a grant was not made (nothing was touched), or that it was</summary>
    internal enum GrantOutcome { Granted, NoSpace, Unavailable, TooMuchYang }

    /// <summary>What a grant did: whether the client could be told (it may have left meanwhile)</summary>
    internal readonly record struct Granted(GrantOutcome Outcome, bool Shown)
    {
        public bool Done => Outcome == GrantOutcome.Granted;
    }

    /// <summary>
    /// Puts <paramref name="made"/> in the bag in memory only (the biggest first, joining the stacks of their kind, as
    /// <see cref="StoreAsync"/> does) and returns the undo, or null, with nothing changed, when one does not fit.
    /// </summary>
    private Action? StageItems(List<ItemInstance> made, out List<ItemInstance> placed, out List<(ItemInstance Stack, byte Add)> joins)
    {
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

    /// <summary>Whether a grant of this item would find room now (nothing is changed)</summary>
    internal bool HasRoomFor(ItemInstance item) => HasRoomFor([item]);

    /// <summary>Whether a grant of all of these together would find room now (nothing is changed)</summary>
    internal bool HasRoomFor(List<ItemInstance> items)
    {
        var undo = StageItems(items, out _, out _);
        undo?.Invoke();
        return undo is not null;
    }

    /// <summary>
    /// The grant, decided and changed in one step with no await: it checks its own conditions (the player can receive and no other
    /// reward waits, the spent item is still in its cell, the yang fits), holds the spent item, stages the items, holds what it
    /// touches, adds the experience (first: it does the most, a level up), the yang and the row of the player, and queues one unit. If the database refuses (or the queue stopped, or it
    /// was left before the commit) every count, the yang and the experience <em>that it added</em> are taken back, by difference, so
    /// what changed meanwhile stays, and the exception goes on; an unknown outcome ends the session (<see cref="WriteWasNotDone"/>).
    /// After the commit the item that was spent goes, and the client is told of the items and the points.
    /// </summary>
    internal async Task<Granted> GrantAsync(Grant grant)
    {
        var bag = Bag;
        var spent = new List<(ItemInstance Item, byte Take, byte Had)>(); // how many each had, read before anything is staged
        if (grant.Spend is { } only) spent.Add((only, grant.SpendCount, only.Count));
        foreach (var (item, count) in grant.Takes ?? []) spent.Add((item, count, item.Count));
        if (!CanReceiveReward || RewardPending || YangBusy || Player.Gold < grant.Cost || !spent.TrueForAll(CanGo) || spent.Select(s => s.Item).Distinct().Count() != spent.Count)
        {
            return new Granted(GrantOutcome.Unavailable, false);
        }

        bool CanGo((ItemInstance Item, byte Take, byte Had) s) => !IsHeld(s.Item) && s.Item.Window == WindowType.INVENTORY && s.Item.Position < bag.Size &&
                                                                  ReferenceEquals(bag.GetItem((ushort)s.Item.Position), s.Item) && s.Take > 0 && s.Take <= s.Had;

        if (grant.Gold > 0 && YangLimit.Refuses(Player.Gold, (long)Player.Gold - grant.Cost + grant.Gold)) return new Granted(GrantOutcome.TooMuchYang, false);

        // what is spent is held before anything is staged: a prize of its own kind must not join its stack, or a refusal would put back a count that
        // included it
        foreach (var s in spent) bag.Mark(s.Item);
        Action? undo;
        List<ItemInstance> placed;
        List<(ItemInstance Stack, byte Add)> joins;
        try
        {
            undo = StageItems([.. grant.Items], out placed, out joins);
        }
        catch
        {
            foreach (var s in spent) bag.Unmark(s.Item); // an exception between the hold and the try below never leaves it held
            throw;
        }

        if (undo is null)
        {
            foreach (var s in spent) bag.Unmark(s.Item);
            return new Granted(GrantOutcome.NoSpace, false);
        }

        foreach (var item in placed) if (item.Id == Guid.Empty) item.Id = Guid.NewGuid();
        var stacks = joins.Select(j => j.Stack).Distinct().ToList();
        var (levelBefore, experienceBefore, experienceAdded) = (GetPoint(EPoint.LEVEL), Player.Experience, 0u);
        foreach (var item in placed) bag.Mark(item);
        foreach (var stack in stacks) bag.Mark(stack);
        RewardPending = true;
        var (committing, paid, unknown) = (false, false, false);
        if (grant.ConflictRefuses) BeginYang();
        try
        {
            using var unit = BeginCommitUnit();
            try
            {
                if (grant.Experience > 0)
                {
                    AddPoint(EPoint.EXPERIENCE, (int)Math.Min(grant.Experience, int.MaxValue));
                    experienceAdded = Player.Experience - experienceBefore; // what was really added, in one step
                }

                grant.InUnit?.Invoke();
                foreach (var (item, take, had) in spent)
                {
                    if (had == take) QueueItemDelete(item);
                    else
                    {
                        item.Count -= take;
                        QueueItem(item);
                    }
                }

                foreach (var stack in stacks) QueueItem(stack);
                foreach (var item in placed) QueueItem(item);
                Player.Gold = Player.Gold - grant.Cost + grant.Gold;
                paid = true;
                // the unit's own, when this grant holds the yang; any other grant's waits, as before, for a yang unit of somebody else's in flight
                if (grant.ConflictRefuses)
                {
                    using (AssemblingYang()) SavePlayerSnapshot();
                }
                else SavePlayerSnapshot();
                committing = true;
                await unit.CommitAsync();
            }
            catch (Exception e)
            {
                if ((grant.ConflictRefuses && unit.IsOwner && e is StorageConflictException) || WriteWasNotDone(e, committing, unit, "grant"))
                {
                    undo();
                    foreach (var (item, _, had) in spent) item.Count = had;
                    // only what this grant added: the yang and the experience may have changed while the write was awaited (a flow
                    // behind it is refused with it and takes back its own)
                    if (paid) Player.Gold = (uint)Math.Clamp((long)Player.Gold + grant.Cost - grant.Gold, 0, uint.MaxValue);
                    // read again here, in case the credit itself threw after adding some; after the commit was asked for it is the one measured
                    var added = committing ? experienceAdded : Player.Experience > experienceBefore ? Player.Experience - experienceBefore : 0;
                    if (GetPoint(EPoint.LEVEL) == levelBefore) Player.Experience -= Math.Min(Player.Experience, added);
                    else AbortSession("a grant gave a level that the database refused"); // the level up cannot be taken back here
                    // last, after everything the grant puts back itself: an Undo that throws cannot skip any of it, and the refusal that is being
                    // handled still goes on to the caller
                    try
                    {
                        grant.Undo?.Invoke();
                    }
                    catch (Exception undoFailed) when (undoFailed is not OperationCanceledException)
                    {
                        _logger.LogError(undoFailed, "The undo of a grant of {Name} failed", Name);
                    }
                }
                else unknown = true;

                throw;
            }
        }
        finally
        {
            foreach (var s in spent) bag.Unmark(s.Item);
            foreach (var item in placed) bag.Unmark(item);
            foreach (var stack in stacks) bag.Unmark(stack);
            RewardPending = false;
            if (grant.ConflictRefuses) EndYang(unknown); // after memory went back: the snapshot that was due is the right one
        }

        foreach (var (item, take, had) in spent) // out of the bag first, all of them: the cache below is waited for, and what is gone must not be used meanwhile
        {
            if (had != take)
            {
                this.SendItem(item);
                continue;
            }

            RemoveItem(item);
            this.SendRemoveItem(item.Window, (ushort)item.Position);
        }

        foreach (var (item, take, had) in spent) if (had == take) await item.DestroyAsync(_cacheManager);

        if (!CanReceiveReward) return new Granted(GrantOutcome.Granted, false); // left meanwhile: the database has it, the client is gone
        foreach (var stack in stacks) this.SendItem(stack);
        foreach (var item in placed) this.SendItem(item);
        this.SendPoints();
        return new Granted(GrantOutcome.Granted, true);
    }
}

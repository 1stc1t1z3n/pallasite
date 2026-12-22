using Pallasite.API.Extensions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;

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
    internal readonly record struct Grant(IReadOnlyList<ItemInstance> Items, uint Gold = 0, long Experience = 0,
        ItemInstance? Spend = null, Action? InUnit = null);

    /// <summary>What a grant did: the stacks and items shown to the client, and whether the client could be told</summary>
    internal readonly record struct Granted(bool NoSpace, bool Shown, IReadOnlyList<ItemInstance> Placed,
        IReadOnlyList<ItemInstance> Stacks)
    {
        public static Granted Refused { get; } = new(true, false, [], []);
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

    /// <summary>
    /// The grant, decided and changed in one step with no await: it stages the items, holds what it touches, adds the experience (first:
    /// it does the most, a level up), the yang and the row of the player, and queues one unit. The caller has already checked that the
    /// player can receive, that no other reward waits and that the yang fits. If the database refuses (or the queue stopped, or it
    /// was left before the commit) every count, the yang and the experience <em>that it added</em> are taken back, by difference, so
    /// what changed meanwhile stays, and the exception goes on; an unknown outcome ends the session (<see cref="WriteWasNotDone"/>).
    /// After the commit the item that was spent goes, and the client is told of the items and the points.
    /// </summary>
    internal async Task<Granted> GrantAsync(Grant grant)
    {
        var bag = Bag;
        var undo = StageItems([.. grant.Items], out var placed, out var joins);
        if (undo is null) return Granted.Refused;
        foreach (var item in placed) if (item.Id == Guid.Empty) item.Id = Guid.NewGuid();
        var stacks = joins.Select(j => j.Stack).Distinct().ToList();

        var spend = grant.Spend;
        var spendCount = spend?.Count ?? 0;
        var (levelBefore, experienceBefore, experienceAdded) = (GetPoint(EPoint.LEVEL), Player.Experience, 0u);
        if (spend is not null) bag.Mark(spend);
        foreach (var item in placed) bag.Mark(item);
        foreach (var stack in stacks) bag.Mark(stack);
        RewardPending = true;
        var committing = false;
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
                if (spend is not null)
                {
                    if (spendCount == 1) QueueItemDelete(spend);
                    else
                    {
                        spend.Count--;
                        QueueItem(spend);
                    }
                }

                foreach (var stack in stacks) QueueItem(stack);
                foreach (var item in placed) QueueItem(item);
                Player.Gold += grant.Gold;
                SavePlayerSnapshot();
                committing = true;
                await unit.CommitAsync();
            }
            catch (Exception e)
            {
                if (WriteWasNotDone(e, committing, unit, "grant"))
                {
                    undo();
                    if (spend is not null) spend.Count = spendCount;
                    // only what this grant added: the yang and the experience may have changed while the write was awaited (a flow
                    // behind it is refused with it and takes back its own)
                    Player.Gold -= Math.Min(Player.Gold, grant.Gold);
                    if (GetPoint(EPoint.LEVEL) == levelBefore) Player.Experience -= Math.Min(Player.Experience, experienceAdded);
                    else AbortSession("a grant gave a level that the database refused"); // the level up cannot be taken back here
                }

                throw;
            }
        }
        finally
        {
            if (spend is not null) bag.Unmark(spend);
            foreach (var item in placed) bag.Unmark(item);
            foreach (var stack in stacks) bag.Unmark(stack);
            RewardPending = false;
        }

        if (spend is not null)
        {
            if (spendCount == 1)
            {
                RemoveItem(spend);
                this.SendRemoveItem(spend.Window, (ushort)spend.Position);
                await spend.DestroyAsync(_cacheManager);
            }
            else
            {
                this.SendItem(spend);
            }
        }

        if (!CanReceiveReward) return new Granted(false, false, placed, stacks); // left meanwhile: the database has it, the client is gone
        foreach (var stack in stacks) this.SendItem(stack);
        foreach (var item in placed) this.SendItem(item);
        this.SendPoints();
        return new Granted(false, true, placed, stacks);
    }
}

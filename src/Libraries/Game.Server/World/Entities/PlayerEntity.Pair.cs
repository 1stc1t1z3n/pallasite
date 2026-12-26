using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.Core.Utils;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;

namespace Pallasite.Game.World.Entities;

// The write unit of a pair (docs/design/marriage.md): what two characters pay and get, and the row of the pair, all or nothing. It is the grant of
// PlayerEntity.Reward for two players: the decision and the change of memory are one step with no await, the unit is queued once, and a refusal puts
// both characters back as they were.
public partial class PlayerEntity
{
    /// <summary>What one of the two characters gives and gets in a pair unit</summary>
    /// <param name="Items">New items (not in the bag yet) he gets</param>
    /// <param name="Spend">An item of his bag of which one goes</param>
    /// <param name="Yang">The yang he pays</param>
    internal readonly record struct PairPart(IReadOnlyList<ItemInstance> Items, ItemInstance? Spend = null, uint Yang = 0);

    /// <summary>How a pair unit ended: nothing was touched for all but <see cref="Done"/> and <see cref="Unknown"/></summary>
    internal enum PairOutcome
    {
        Done,

        /// <summary>One of the two cannot do it now (busy, left, the item moved), or the host has no queue</summary>
        Unavailable,

        /// <summary>A bag has no room for what it gets</summary>
        NoSpace,

        /// <summary>The table did not allow it any more (somebody of the two is in a row already, the row is gone): both are as they were</summary>
        Refused,

        /// <summary>The database refused the unit, or the queue stopped: both are as they were</summary>
        NotWritten,

        /// <summary>The commit failed in a way that leaves it unknown: nothing is put back and both sessions end (the next login reads the database)</summary>
        Unknown,
    }

    /// <summary>
    /// What the rules of marriage need to know of this player now. <paramref name="npcVid"/> is the NPC he must be near; <paramref name="ownDialog"/> is true
    /// before the dialog is ended (the first look: his own NPC dialog is not a reason), false at the last look
    /// </summary>
    internal Spouse AsSpouse(MarriageOptions options, uint npcVid, bool ownDialog)
    {
        ArgumentNullException.ThrowIfNull(options);
        var here = !LeftTheGame && Map is not null && CanReceiveReward;
        var npc = here ? Map!.GetEntity(npcVid) : null;
        var near = npc is not null && MathUtils.DistanceApprox(npc.PositionX - PositionX, npc.PositionY - PositionY) <= options.RangeMeters * 100L;
        var why = WhyNot(Activity.Marry);
        var busy = why is { } r && r.Reason is not (Reason.Dead or Reason.Gone) && !(ownDialog && r.Reason == Reason.Dialog);
        var outfit = Inventory.EquipmentWindow.GetItem(EquipmentSlot.BODY);
        var female = Player.PlayerClass is EPlayerClassGendered.NINJA_FEMALE or EPlayerClassGendered.SHAMAN_FEMALE or EPlayerClassGendered.WARRIOR_FEMALE or EPlayerClassGendered.SURA_FEMALE;
        return new Spouse(Player.Id, (int)GetPoint(EPoint.LEVEL), (byte)Empire, female, here, !Dead, busy, near, Marriage is not null, ChangingKingdom: false,
            HasEngagementRing: RingOf(options.EngagementRing) is not null, HasWeddingRing: RingOf(options.WeddingRing) is not null,
            WearsOutfit: outfit is not null && options.Outfits.Contains(outfit.ItemId), Player.Gold);
    }

    /// <summary>One item of the bag with this id (a ring to spend), or none</summary>
    internal ItemInstance? RingOf(uint itemId) => itemId == 0 ? null : Bag.ItemList.FirstOrDefault(i => i.ItemId == itemId && i.Window == WindowType.INVENTORY && i.Count > 0);

    /// <summary>
    /// The engagement: each gives an Engagement Ring and gets a Wedding Ring bound to him, <paramref name="asker"/> pays the yang, and the row is made, in one
    /// unit (<see cref="PairUnitAsync"/>). The rules were asked just before, with no await between
    /// </summary>
    internal static Task<PairOutcome> EngageAsync(PlayerEntity asker, PlayerEntity partner, MarriageOptions options, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(asker);
        ArgumentNullException.ThrowIfNull(partner);
        ArgumentNullException.ThrowIfNull(options);
        var wedding = asker._itemManager.GetItem(options.WeddingRing);
        if (wedding is null || asker.RingOf(options.EngagementRing) is not { } ringA || partner.RingOf(options.EngagementRing) is not { } ringB) return Task.FromResult(PairOutcome.Unavailable);
        ItemInstance Made(PlayerEntity p)
        {
            var made = p._itemManager.CreateItem(wedding, 1);
            made.Bound = true; // the ring is his own: it does not change hands
            return made;
        }

        return PairUnitAsync(asker, new PairPart([Made(asker)], ringA, (uint)options.EngageYang), partner, new PairPart([Made(partner)], ringB), PairChangeKind.Engage, now);
    }

    private bool CanTakePart(in PairPart part) =>
        CanReceiveReward && !RewardPending && !YangBusy && !_deadLettered && Player.Gold >= part.Yang &&
        (part.Spend is not { } spend || (!IsHeld(spend) && spend.Window == WindowType.INVENTORY && spend.Position < Bag.Size &&
                                         ReferenceEquals(Bag.GetItem((ushort)spend.Position), spend) && spend.Count > 0));

    /// <summary>
    /// The unit of two characters. Checked, changed in memory and queued in one step with no await (so two requests cannot both pay), then written once:
    /// the spent items, the new ones, the yang of each, and the change of the pair. A failure before the commit, a refusal of the database, a stopped queue, or a
    /// table that no longer allows the change puts every count and every yang back, by difference. An unknown outcome ends both sessions. Both are held
    /// (<see cref="RewardPending"/>) until the unit ends, so no trade, shop or second unit of either starts meanwhile.
    /// </summary>
    internal static async Task<PairOutcome> PairUnitAsync(PlayerEntity a, PairPart partA, PlayerEntity b, PairPart partB, PairChangeKind kind, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (ReferenceEquals(a, b) || a.WriteBehind is null || !ReferenceEquals(a.WriteBehind, b.WriteBehind) || !a.CanTakePart(partA) || !b.CanTakePart(partB))
        {
            return PairOutcome.Unavailable;
        }

        foreach (var (p, part) in new[] { (a, partA), (b, partB) })
        {
            if (part.Spend is not null && part.Spend.Count == 0) return PairOutcome.Unavailable;
            if (p.Player.Gold < part.Yang) return PairOutcome.Unavailable;
        }

        var (spendCountA, spendCountB) = (partA.Spend?.Count ?? 0, partB.Spend?.Count ?? 0);
        if (partA.Spend is not null) a.Bag.Mark(partA.Spend);
        if (partB.Spend is not null) b.Bag.Mark(partB.Spend);
        Action? undoA = null, undoB = null;
        List<ItemInstance> placedA = [], placedB = [];
        List<(ItemInstance Stack, byte Add)> joinsA = [], joinsB = [];
        try
        {
            undoA = a.StageItems([.. partA.Items], out placedA, out joinsA);
            if (undoA is not null) undoB = b.StageItems([.. partB.Items], out placedB, out joinsB);
        }
        catch
        {
            undoB?.Invoke();
            undoA?.Invoke();
            Release();
            throw;
        }

        if (undoA is null || undoB is null)
        {
            undoA?.Invoke();
            Release();
            return PairOutcome.NoSpace;
        }

        foreach (var item in placedA.Concat(placedB)) if (item.Id == Guid.Empty) item.Id = Guid.NewGuid();
        var (stacksA, stacksB) = (joinsA.Select(j => j.Stack).Distinct().ToList(), joinsB.Select(j => j.Stack).Distinct().ToList());
        foreach (var item in placedA) a.Bag.Mark(item);
        foreach (var stack in stacksA) a.Bag.Mark(stack);
        foreach (var item in placedB) b.Bag.Mark(item);
        foreach (var stack in stacksB) b.Bag.Mark(stack);
        a.RewardPending = true;
        b.RewardPending = true;
        var committing = false;
        try
        {
            using var move = MoveScope.Begin(MoveReason.Marriage);
            using var unit = a.BeginCommitUnit();
            try
            {
                foreach (var (p, part, count) in new[] { (a, partA, spendCountA), (b, partB, spendCountB) })
                {
                    if (part.Spend is not { } spend) continue;
                    if (count == 1) p.QueueItemDelete(spend);
                    else
                    {
                        spend.Count -= 1;
                        p.QueueItem(spend);
                    }
                }

                foreach (var stack in stacksA) a.QueueItem(stack);
                foreach (var stack in stacksB) b.QueueItem(stack);
                foreach (var item in placedA) a.QueueItem(item);
                foreach (var item in placedB) b.QueueItem(item);
                a.Player.Gold -= partA.Yang;
                b.Player.Gold -= partB.Yang;
                a.SavePlayerSnapshot();
                if (partB.Yang > 0) b.SavePlayerSnapshot();
                a.WriteBehind!.ChangePair(a.Player.Id, kind, a.Player.Id, b.Player.Id, now, a.Session);
                committing = true;
                await unit.CommitAsync();
            }
            catch (Exception e)
            {
                // both are asked, each ends its own session when the outcome is unknown; a conflict of the pair is a refusal, the table did not allow it
                // the unit holds no bag or storage expectation: a conflict in it is the table of the pairs not allowing the change, nothing was written
                var conflict = e is StorageConflictException;
                var notWrittenA = conflict || a.KnownNotWritten(e, committing, "pair unit");
                var notWrittenB = conflict || b.KnownNotWritten(e, committing, "pair unit");
                if (notWrittenA && notWrittenB)
                {
                    undoA();
                    undoB();
                    if (partA.Spend is not null) partA.Spend.Count = spendCountA;
                    if (partB.Spend is not null) partB.Spend.Count = spendCountB;
                    a.Player.Gold = (uint)Math.Min(uint.MaxValue, (ulong)a.Player.Gold + partA.Yang); // by difference: what changed meanwhile stays
                    b.Player.Gold = (uint)Math.Min(uint.MaxValue, (ulong)b.Player.Gold + partB.Yang);
                    if (e is StorageConflictException) return PairOutcome.Refused;
                    if (e is DeadLetterException or WriteBehindStoppedException) return PairOutcome.NotWritten;
                    throw;
                }

                return PairOutcome.Unknown;
            }
        }
        finally
        {
            Release();
            foreach (var item in placedA) a.Bag.Unmark(item);
            foreach (var stack in stacksA) a.Bag.Unmark(stack);
            foreach (var item in placedB) b.Bag.Unmark(item);
            foreach (var stack in stacksB) b.Bag.Unmark(stack);
            a.RewardPending = false;
            b.RewardPending = false;
        }

        foreach (var (p, part, count, placed, stacks) in new[] { (a, partA, spendCountA, placedA, stacksA), (b, partB, spendCountB, placedB, stacksB) })
        {
            if (part.Spend is { } spend)
            {
                if (count == 1)
                {
                    p.RemoveItem(spend);
                    p.SendRemoveItem(spend.Window, (ushort)spend.Position);
                    await spend.DestroyAsync(p._cacheManager);
                }
                else
                {
                    p.SendItem(spend);
                }
            }

            if (!p.CanReceiveReward) continue; // left meanwhile: the database has it, the client is gone
            foreach (var stack in stacks) p.SendItem(stack);
            foreach (var item in placed) p.SendItem(item);
            p.SendPoints();
        }

        return PairOutcome.Done;

        void Release()
        {
            if (partA.Spend is not null) a.Bag.Unmark(partA.Spend);
            if (partB.Spend is not null) b.Bag.Unmark(partB.Spend);
        }
    }
}

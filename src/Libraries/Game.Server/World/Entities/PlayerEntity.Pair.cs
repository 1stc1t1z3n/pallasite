using Microsoft.Extensions.Logging;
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

// The write unit of a pair (docs/design/social/marriage.md): what two characters pay and get, and the row of the pair, all or nothing. It is the grant of
// PlayerEntity.Reward for two players: the decision and the change of memory are one step with no await, the unit is queued once, and a refusal puts
// both characters back as they were.
public partial class PlayerEntity
{
    /// <summary>What one of the two characters gives and gets in a pair unit</summary>
    /// <param name="Items">New items (not in the bag yet) he gets</param>
    /// <param name="Spend">An item of his bag of which one goes</param>
    /// <param name="Yang">The yang he pays</param>
    /// <param name="Gain">The yang he gets back</param>
    internal readonly record struct PairPart(IReadOnlyList<ItemInstance>? Items, ItemInstance? Spend = null, uint Yang = 0, uint Gain = 0);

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
    internal ItemInstance? RingOf(uint itemId) => itemId == 0 ? null : Bag.ItemList.OfNumber(itemId).FirstOrDefault(i => i.Window == WindowType.INVENTORY && i.Count > 0);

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

        return PairUnitAsync(asker, new PairPart([Made(asker)], ringA, (uint)options.EngageYang), partner, new PairPart([Made(partner)], ringB), PairChangeKind.Engage, now, value: options.EngageYang);
    }

    /// <summary>The divorce together: each pays the fee and the row goes (one unit, <see cref="PairUnitAsync"/>). The Wedding Rings stay in the bags</summary>
    internal static Task<PairOutcome> DivorceTogetherAsync(PlayerEntity a, PlayerEntity b, MarriageOptions options, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        ArgumentNullException.ThrowIfNull(options);
        return PairUnitAsync(a, new PairPart([], Yang: (uint)options.DivorceTogetherYang), b, new PairPart([], Yang: (uint)options.DivorceTogetherYang), PairChangeKind.Divorce, now);
    }

    /// <summary>The divorce alone: the fee goes and the row goes; the partner may be anywhere. The rings stay where they are</summary>
    internal Task<PairOutcome> DivorceAloneAsync(MarriageOptions options, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (Marriage is not { } view) return Task.FromResult(PairOutcome.Unavailable);
        return PairUnitAsync(this, new PairPart([], Yang: (uint)options.DivorceAloneYang), null, default, PairChangeKind.Divorce, now, view.PartnerId);
    }

    /// <summary>A Wedding Ring that belongs to no pair (the partner divorced alone): the guardian takes it for nothing</summary>
    internal Task<PairOutcome> HandInRingAsync(MarriageOptions options, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!MarriageRead || Marriage is not null || RingOf(options.WeddingRing) is not { } ring) return Task.FromResult(PairOutcome.Unavailable);
        return PairUnitAsync(this, new PairPart([], ring), null, default, PairChangeKind.None, now);
    }

    private bool CanTakePart(in PairPart part) =>
        CanReceiveReward && !RewardPending && !YangBusy && !_deadLettered && Player.Gold >= part.Yang && (ulong)Player.Gold - part.Yang + part.Gain <= uint.MaxValue &&
        (part.Spend is not { } spend || (!IsHeld(spend) && spend.Window == WindowType.INVENTORY && spend.Position < Bag.Size &&
                                         ReferenceEquals(Bag.GetItem((ushort)spend.Position), spend) && spend.Count > 0));

    /// <summary>One character of a pair unit, with what is staged for him</summary>
    private sealed class Taker(PlayerEntity player, PairPart part)
    {
        public readonly PlayerEntity Player = player;
        public readonly PairPart Part = part;
        public byte SpendCount = part.Spend?.Count ?? 0;
        public Action? Undo;
        public List<ItemInstance> Placed = [];
        public List<ItemInstance> Stacks = [];
    }

    /// <summary>
    /// The unit of two characters (or of one, when <paramref name="b"/> is null: the divorce alone, or a ring handed in). Checked, changed in memory and
    /// queued in one step with no await (so two requests cannot both pay), then written once: the spent items, the new ones, the yang of each, and the
    /// change of the pair (none for <see cref="PairChangeKind.None"/>). A failure before the commit, a refusal of the database, a stopped queue, or a table
    /// that no longer allows the change puts every count and every yang back, by difference. An unknown outcome ends every session of the unit. Everybody
    /// in it is held (<see cref="RewardPending"/>) until it ends, so no trade, shop or second unit of either starts meanwhile.
    /// </summary>
    /// <param name="otherId">The partner's character id when <paramref name="b"/> is not in the game (the divorce alone); his own for a claim</param>
    /// <param name="value">What the change carries (<see cref="Persistence.WriteBehindQueue.ChangePair"/>)</param>
    internal static async Task<PairOutcome> PairUnitAsync(PlayerEntity a, PairPart partA, PlayerEntity? b, PairPart partB, PairChangeKind kind, DateTime now, uint otherId = 0, long value = 0)
    {
        ArgumentNullException.ThrowIfNull(a);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        a._pairUnits = Task.WhenAll(a._pairUnits, gate.Task);
        if (b is not null && !ReferenceEquals(a, b)) b._pairUnits = Task.WhenAll(b._pairUnits, gate.Task);
        try
        {
            return await RunPairUnitAsync(a, partA, b, partB, kind, now, otherId, value);
        }
        finally
        {
            gate.SetResult(); // after the give-back of a refused unit was written again: what the next login reads is what memory held
        }
    }

    /// <summary>The pair units this character is in that have not ended (including what a refused one writes back): the logout waits for it, so no login reads him before</summary>
    private Task _pairUnits = Task.CompletedTask;

    /// <summary>Ends when every pair unit of this character has ended; the close of his connection waits for it before it frees his session, without holding the tick</summary>
    internal async Task WaitForPairUnitsAsync()
    {
#pragma warning disable VSTHRD003 // the gate of a unit that runs on the tick, never one that needs this caller
        await _pairUnits;
#pragma warning restore VSTHRD003
    }

    private static async Task<PairOutcome> RunPairUnitAsync(PlayerEntity a, PairPart partA, PlayerEntity? b, PairPart partB, PairChangeKind kind, DateTime now, uint otherId, long value)
    {
        var takers = b is null ? new List<Taker> { new(a, partA) } : [new(a, partA), new(b, partB)];
        if (ReferenceEquals(a, b) || a.WriteBehind is null || takers.Any(x => !ReferenceEquals(x.Player.WriteBehind, a.WriteBehind) || !x.Player.CanTakePart(x.Part)) ||
            takers.Any(x => x.Part.Spend is not null && x.Part.Spend.Count == 0))
        {
            return PairOutcome.Unavailable;
        }

        foreach (var x in takers) if (x.Part.Spend is not null) x.Player.Bag.Mark(x.Part.Spend);
        var staged = new List<Taker>();
        try
        {
            foreach (var x in takers)
            {
                x.Undo = x.Player.StageItems([.. x.Part.Items ?? []], out x.Placed, out var joins);
                if (x.Undo is null) break;
                x.Stacks = [.. joins.Select(j => j.Stack).Distinct()];
                staged.Add(x);
            }
        }
        catch
        {
            foreach (var x in staged) x.Undo!();
            Release();
            throw;
        }

        if (staged.Count != takers.Count)
        {
            foreach (var x in staged) x.Undo!();
            Release();
            return PairOutcome.NoSpace;
        }

        foreach (var x in takers)
        {
            foreach (var item in x.Placed) if (item.Id == Guid.Empty) item.Id = Guid.NewGuid();
            foreach (var item in x.Placed) x.Player.Bag.Mark(item);
            foreach (var stack in x.Stacks) x.Player.Bag.Mark(stack);
            x.Player.RewardPending = true;
        }

        var committing = false;
        try
        {
            using var move = MoveScope.Begin(MoveReason.Marriage);
            using var unit = a.BeginCommitUnit();
            try
            {
                foreach (var x in takers)
                {
                    if (x.Part.Spend is { } spend)
                    {
                        if (x.SpendCount == 1) x.Player.QueueItemDelete(spend);
                        else
                        {
                            spend.Count -= 1;
                            x.Player.QueueItem(spend);
                        }
                    }

                    foreach (var stack in x.Stacks) x.Player.QueueItem(stack);
                    foreach (var item in x.Placed) x.Player.QueueItem(item);
                    x.Player.Player.Gold = x.Player.Player.Gold - x.Part.Yang + x.Part.Gain;
                    if (ReferenceEquals(x.Player, a) || x.Part.Yang > 0 || x.Part.Gain > 0) x.Player.SavePlayerSnapshot();
                }

                if (kind != PairChangeKind.None) a.WriteBehind!.ChangePair(a.Player.Id, kind, a.Player.Id, b?.Player.Id ?? otherId, now, a.Session, value);
                committing = true;
                await unit.CommitAsync();
            }
            catch (Exception e)
            {
                // the unit holds no bag or storage expectation: a conflict in it is the table of the pairs not allowing the change, nothing was written
                var conflict = e is StorageConflictException;
                var known = true;
                foreach (var x in takers) known &= conflict || x.Player.KnownNotWritten(e, committing, "pair unit"); // every session is asked: each ends its own when unknown
                if (!known) return PairOutcome.Unknown;
                foreach (var x in takers)
                {
                    x.Undo!();
                    if (x.Part.Spend is not null) x.Part.Spend.Count = x.SpendCount;
                    x.Player.Player.Gold = (uint)Math.Clamp((long)x.Player.Player.Gold + x.Part.Yang - x.Part.Gain, 0, uint.MaxValue); // by difference: what changed meanwhile stays
                }

                // one who left while the unit was written had his logout saved after it was queued, from the memory it changed (the yang taken, the ring
                // lowered): the saves of that moment are stale now, so what memory holds again is written again, after them
                foreach (var x in takers.Where(x => x.Player.LeftTheGame))
                {
                    x.Player.SavePlayerSnapshot();
                    if (x.Part.Spend is { } spent) x.Player.QueueItem(spent);
                }

                if (conflict) return PairOutcome.Refused;
                if (e is DeadLetterException or WriteBehindStoppedException) return PairOutcome.NotWritten;
                throw;
            }
        }
        finally
        {
            Release();
            foreach (var x in takers)
            {
                foreach (var item in x.Placed) x.Player.Bag.Unmark(item);
                foreach (var stack in x.Stacks) x.Player.Bag.Unmark(stack);
                x.Player.RewardPending = false;
            }
        }

        foreach (var x in takers)
        {
            var p = x.Player;
            if (x.Part.Spend is { } spend)
            {
                if (x.SpendCount == 1)
                {
                    p.RemoveItem(spend);
                    p.SendRemoveItem(spend.Window, (ushort)spend.Position);
                    try
                    {
                        await spend.DestroyAsync(p._cacheManager);
                    }
                    catch (Exception e) when (e is not OperationCanceledException)
                    {
                        p._logger.LogWarning(e, "The cache entry of item {Id} was not removed after the pair unit", spend.Id);
                    }
                }
                else
                {
                    p.SendItem(spend);
                }
            }

            if (!p.CanReceiveReward) continue; // left meanwhile: the database has it, the client is gone
            foreach (var stack in x.Stacks) p.SendItem(stack);
            foreach (var item in x.Placed) p.SendItem(item);
            p.SendPoints();
        }

        return PairOutcome.Done;

        void Release()
        {
            foreach (var x in takers) if (x.Part.Spend is not null) x.Player.Bag.Unmark(x.Part.Spend);
        }
    }
}

#pragma warning disable CA2025 // the unit is awaited before the pair is disposed
#pragma warning disable CA2000 // the entities of a pair are disposed by the Pair that takes them
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Pallasite.API.Core.Models;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>CG-10 (M4): the divorce is the same unit with other parts; a participant who leaves during a refused unit is written back as memory holds him again</summary>
public partial class ItemDropPersistenceTests
{
    private const uint TWO_MILLION = 2_000_000;

    private async Task<(Pair P, ItemInstance WedA, ItemInstance WedB)> MarriedAsync()
    {
        var p = await TwoWithRingsAsync();
        var (wa, wb) = (new ItemInstance { ItemId = WEDDING_RING, Count = 1 }, new ItemInstance { ItemId = WEDDING_RING, Count = 1 });
        (await p.A.Inventory.PlaceItemAsync(wa)).Should().BeTrue();
        (await p.B.Inventory.PlaceItemAsync(wb)).Should().BeTrue();
        p.A.Player.Gold = p.B.Player.Gold = TWO_MILLION;
        p.A.Marriage = new MarriageView(1, OTHER_PLAYER, "Other", MarriageState.Engaged, PairNow, 0);
        p.B.Marriage = new MarriageView(1, PLAYER_ID, "Dropper", MarriageState.Engaged, PairNow, 0);
        _db.Marriages.Add(Marriage.Engage(PLAYER_ID, OTHER_PLAYER, PairNow));
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return (p, wa, wb);
    }

    private async Task<int> WeddingsOfAsync(uint player) => (await CountsAsync(player)).Weddings;

    [Fact]
    public async Task ADivorceTogether_SpendsBothWeddingRings_TakesTheFeeFromBoth_AndRemovesTheRowAsync()
    {
        var (p, wa, wb) = await MarriedAsync();
        using var _ = p;
        (await Pallasite.Game.World.Entities.PlayerEntity.DivorceTogetherAsync(p.A, p.B, Open, PairNow)).Should().Be(PlayerEntity.PairOutcome.Done);

        (await PairRowsAsync()).Should().BeEmpty();
        (await DbWeddingItemsAsync(wa, wb)).Should().Be(0);
        (p.A.Player.Gold, p.B.Player.Gold).Should().Be((TWO_MILLION - 500_000, TWO_MILLION - 500_000));
    }

    private async Task<int> DbWeddingItemsAsync(params ItemInstance[] items)
    {
        await Queue.FlushAsync();
        _db.ChangeTracker.Clear();
        var ids = items.Select(i => i.Id).ToList();
        return await _db.Items.CountAsync(x => ids.Contains(x.Id), TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ADivorceAlone_NeedsNoPartnerInTheGame_SpendsOnlyHisRing_AndRemovesTheRowAsync()
    {
        var (p, wa, wb) = await MarriedAsync();
        using var _ = p;
        (await p.A.DivorceAloneAsync(Open, PairNow)).Should().Be(PlayerEntity.PairOutcome.Done);

        (await PairRowsAsync()).Should().BeEmpty();
        p.A.Player.Gold.Should().Be(TWO_MILLION - 1_000_000);
        p.B.Player.Gold.Should().Be(TWO_MILLION);
        (await DbWeddingItemsAsync(wa)).Should().Be(0);
        (await DbWeddingItemsAsync(wb)).Should().Be(1, "the partner's ring stays in his bag until the guardian takes it");
    }

    [Fact]
    public async Task ADivorceAlone_WhenTheRowIsGoneMeanwhile_IsRefused_AndNothingIsSpentAsync()
    {
        var (p, wa, _) = await MarriedAsync();
        using var _p = p;
        _db.ChangeTracker.Clear();
        await _db.Marriages.ExecuteDeleteAsync(TestContext.Current.CancellationToken); // the partner did it from another core

        (await p.A.DivorceAloneAsync(Open, PairNow)).Should().Be(PlayerEntity.PairOutcome.Refused);

        p.A.Player.Gold.Should().Be(TWO_MILLION);
        (await DbWeddingItemsAsync(wa)).Should().Be(1);
    }

    [Fact]
    public async Task ALeftoverRingHandedIn_IsTakenForNothing_AndOnlyByWhoHasNoPairAsync()
    {
        var (p, _, wb) = await MarriedAsync();
        using var _p = p;
        (await p.A.HandInRingAsync(Open, PairNow)).Should().Be(PlayerEntity.PairOutcome.Unavailable, "he still has a pair");

        p.B.Marriage = null;
        (await p.B.HandInRingAsync(Open, PairNow)).Should().Be(PlayerEntity.PairOutcome.Done);
        (await DbWeddingItemsAsync(wb)).Should().Be(0);
        p.B.Player.Gold.Should().Be(TWO_MILLION, "it costs nothing");
        (await PairRowsAsync()).Should().ContainSingle("a ring handed in changes no pair");
    }

    [Fact]
    public async Task AUnitTheTableRefuses_WhoseAskerLeftWhileItWasWritten_IsWrittenBackAsMemoryHoldsHimAgainAsync()
    {
        using var p = await TwoWithRingsAsync();
        await AddPlayerRowAsync(3, "Third");
        await ChangePairAsync(PairChangeKind.Engage, 3, OTHER_PLAYER); // the table will refuse
        _db.ChangeTracker.Clear();
        await Queue.FlushAsync();

        var unit = EngageAsync(p);
        p.A.LeftTheGame = true;
        p.A.SavePlayerSnapshot(); // the logout save: queued after the unit, from the memory the unit changed (the fee taken)
        (await unit).Should().Be(PlayerEntity.PairOutcome.Refused);

        await Queue.FlushAsync();
        (await DbGoldAsync()).Should().Be(5 * FEE, "the stale snapshot of the logout is written over by the memory put back");
    }

    [Fact]
    public async Task TheLogout_OfOneInARefusedUnit_WaitsUntilWhatMemoryHoldsIsWrittenAgain_AndOfOneInNoUnit_DoesNotWaitAsync()
    {
        using var p = await TwoWithRingsAsync();
        await AddPlayerRowAsync(3, "Third");
        await ChangePairAsync(PairChangeKind.Engage, 3, OTHER_PLAYER); // the table will refuse
        _db.ChangeTracker.Clear();
        await Queue.FlushAsync();
        p.B.WaitForPairUnitsAsync().IsCompleted.Should().BeTrue("a character in no unit has nothing to wait for");

        var unit = EngageAsync(p);
        p.A.LeftTheGame = true;
        p.A.SavePlayerSnapshot();
        var logout = p.A.WaitForPairUnitsAsync();
        logout.IsCompleted.Should().BeFalse("the unit is still being written: his session must not end, so no login reads him, before it ends");
        (await unit).Should().Be(PlayerEntity.PairOutcome.Refused);
        await logout;

        await Queue.FlushAsync();
        (await DbGoldAsync()).Should().Be(5 * FEE, "when the wait ends the give-back is already queued: the next login reads it");
    }
}

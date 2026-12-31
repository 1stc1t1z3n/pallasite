#pragma warning disable CA2025 // the task of the first request is awaited before the pair is disposed
#pragma warning disable CA2000 // the two entities of a pair are disposed by the Pair that takes them
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.Game;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>CG-10 (M3): the unit of a pair: what two characters pay and get, and the row, all or nothing (docs/design/social/marriage.md)</summary>
public partial class ItemDropPersistenceTests
{
    private const uint ENGAGEMENT_RING = 27501, WEDDING_RING = 27502, FEE = 1000;

    private static readonly MarriageOptions Open = new() { Enabled = true, EngagementRing = ENGAGEMENT_RING, WeddingRing = WEDDING_RING, EngageYang = FEE };

    private sealed record Pair(PlayerEntity A, PlayerEntity B, IGameConnection ConnectionB, ItemInstance RingA, ItemInstance RingB) : IDisposable
    {
        public void Dispose()
        {
            A.Dispose();
            B.Dispose();
        }
    }

    /// <summary>Two characters of the realm, each with an Engagement Ring in his bag, the asker with the yang for the fee</summary>
    private async Task<Pair> TwoWithRingsAsync(bool ringForB = true)
    {
        await AddPlayerRowAsync(OTHER_PLAYER, "Other");
        var a = EntityOfSelection(await SelectAsync());
        var connectionB = Substitute.For<IGameConnection>();
        var sessionB = await _scope.ServiceProvider.GetRequiredService<IDbPlayerRepository>().BeginSessionAsync(OTHER_PLAYER);
        var b = ActivatorUtilities.CreateInstance<PlayerEntity>(_services, new PlayerData { Id = OTHER_PLAYER, Name = "Other", Empire = EEmpire.CHUNJO }, connectionB, sessionB);
        a.MarriageRead = b.MarriageRead = true; // as after their entry: they have no pair, and it is known
        a.Player.Gold = 5 * FEE;
        var ringA = new ItemInstance { ItemId = ENGAGEMENT_RING, Count = 1 };
        var ringB = new ItemInstance { ItemId = ENGAGEMENT_RING, Count = 1 };
        (await a.Inventory.PlaceItemAsync(ringA)).Should().BeTrue();
        if (ringForB) (await b.Inventory.PlaceItemAsync(ringB)).Should().BeTrue();
        await Queue.FlushAsync();
        return new Pair(a, b, connectionB, ringA, ringB);
    }

    private async Task<(int Rings, int Weddings, int BoundWeddings)> CountsAsync(uint player)
    {
        await Queue.FlushAsync();
        _db.ChangeTracker.Clear();
        var items = await _db.Items.AsNoTracking().Where(x => x.PlayerId == player).ToListAsync(TestContext.Current.CancellationToken);
        return (items.Count(x => x.ItemId == ENGAGEMENT_RING), items.Count(x => x.ItemId == WEDDING_RING), items.Count(x => x.ItemId == WEDDING_RING && x.Bound));
    }

    private static Task<PlayerEntity.PairOutcome> EngageAsync(Pair p) => PlayerEntity.EngageAsync(p.A, p.B, Open, PairNow);

    [Fact]
    public async Task AnEngagement_SpendsBothRings_GivesEachABoundWeddingRing_TakesTheFeeFromTheAskerOnly_AndWritesTheRowAsync()
    {
        using var p = await TwoWithRingsAsync();

        (await EngageAsync(p)).Should().Be(PlayerEntity.PairOutcome.Done);

        (await CountsAsync(PLAYER_ID)).Should().Be((0, 1, 1));
        (await CountsAsync(OTHER_PLAYER)).Should().Be((0, 1, 1));
        p.A.Player.Gold.Should().Be(4 * FEE);
        p.B.Player.Gold.Should().Be(0, "only the asker pays");
        (await PairRowsAsync()).Should().ContainSingle().Which.State.Should().Be(MarriageState.Engaged);
        (await DbGoldAsync()).Should().Be(4 * FEE);
    }

    [Fact]
    public async Task AnEngagementTheTableRefuses_PutsBothBack_RingsAndYang_AndWritesNothingAsync()
    {
        using var p = await TwoWithRingsAsync();
        await AddPlayerRowAsync(3, "Third");
        await ChangePairAsync(PairChangeKind.Engage, 3, OTHER_PLAYER); // B was engaged to somebody else meanwhile (another core)

        (await EngageAsync(p)).Should().Be(PlayerEntity.PairOutcome.Refused);

        (await CountsAsync(PLAYER_ID)).Should().Be((1, 0, 0));
        (await CountsAsync(OTHER_PLAYER)).Should().Be((1, 0, 0));
        p.A.Player.Gold.Should().Be(5 * FEE);
        p.A.Inventory.Items.Should().Contain(p.RingA);
        p.B.Inventory.Items.Should().Contain(p.RingB);
        p.RingA.Count.Should().Be(1);
        (await PairRowsAsync()).Should().ContainSingle().Which.LowPlayerId.Should().Be(3);
        _connection.DidNotReceive().Close(Arg.Any<bool>());
        p.ConnectionB.DidNotReceive().Close(Arg.Any<bool>());
        (p.A.RewardPending, p.B.RewardPending).Should().Be((false, false), "both were released");
    }

    [Fact]
    public async Task AnEngagementTheDatabaseRefuses_PutsBothBackAsync()
    {
        using var p = await TwoWithRingsAsync();
        await FailOnAsync("INSERT Marriages");

        (await EngageAsync(p)).Should().Be(PlayerEntity.PairOutcome.NotWritten);

        await StopFailingAsync();
        (await CountsAsync(PLAYER_ID)).Should().Be((1, 0, 0));
        (await CountsAsync(OTHER_PLAYER)).Should().Be((1, 0, 0));
        p.A.Player.Gold.Should().Be(5 * FEE);
        (await PairRowsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task AnEngagementWhoseOutcomeIsUnknown_PutsNothingBack_AndEndsBothSessionsAsync()
    {
        using var p = await TwoWithRingsAsync();
        LoseTheNextCommit();

        (await EngageAsync(p)).Should().Be(PlayerEntity.PairOutcome.Unknown);

        _connection.Received().Close(Arg.Any<bool>());
        p.ConnectionB.Received().Close(Arg.Any<bool>());
        p.A.Player.Gold.Should().Be(4 * FEE, "the row may be stored: nothing is put back, the next login reads the database");
    }

    [Fact]
    public async Task OneOfTheTwoWithoutARing_OrWithAFullBag_IsRefusedBeforeAnythingIsSpentAsync()
    {
        using var noRing = await TwoWithRingsAsync(ringForB: false);
        (await EngageAsync(noRing)).Should().Be(PlayerEntity.PairOutcome.Unavailable);
        noRing.A.Player.Gold.Should().Be(5 * FEE);
        noRing.A.Inventory.Items.Should().Contain(noRing.RingA);
        (await PairRowsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task AFullBag_RefusesTheUnit_AndNothingIsSpentAsync()
    {
        using var p = await TwoWithRingsAsync();
        while (await p.B.Inventory.PlaceItemAsync(new ItemInstance { ItemId = 27510, Count = 1 })) { }

        (await EngageAsync(p)).Should().Be(PlayerEntity.PairOutcome.NoSpace);

        p.A.Player.Gold.Should().Be(5 * FEE);
        p.A.Inventory.Items.Should().Contain(p.RingA);
        p.A.Inventory.Items.Should().NotContain(i => i.ItemId == WEDDING_RING, "what was staged for the first goes back when the second has no room");
        p.A.RewardPending.Should().BeFalse();
        (await PairRowsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task TheSameTwoAskedTwice_PayOnce_AndNoTradeStartsInTheMiddleAsync()
    {
        using var p = await TwoWithRingsAsync();

        var first = EngageAsync(p);
        (p.A.RewardPending, p.B.RewardPending).Should().Be((true, true), "both are held until the unit ends: no trade, shop or second unit of either starts meanwhile (WhyNot answers Pending)");
        var second = await EngageAsync(p);
        var done = await first.ConfigureAwait(true);

        (done, second).Should().Be((PlayerEntity.PairOutcome.Done, PlayerEntity.PairOutcome.Unavailable));
        p.A.Player.Gold.Should().Be(4 * FEE, "the fee is taken once");
        (await CountsAsync(PLAYER_ID)).Should().Be((0, 1, 1));
        (await PairRowsAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task BothLeavingInTheMiddle_TheDatabaseStillHasTheWholeUnit_AndNothingThrowsAsync()
    {
        using var p = await TwoWithRingsAsync();
        _commits.After = () =>
        {
            p.A.LeftTheGame = true;
            p.B.LeftTheGame = true;
            return Task.CompletedTask;
        };

        (await EngageAsync(p)).Should().Be(PlayerEntity.PairOutcome.Done);

        (await CountsAsync(PLAYER_ID)).Should().Be((0, 1, 1));
        (await CountsAsync(OTHER_PLAYER)).Should().Be((0, 1, 1));
        (await PairRowsAsync()).Should().ContainSingle();
        (await DbGoldAsync()).Should().Be(4 * FEE);
    }

    [Fact]
    public async Task OneAlreadyGone_IsRefusedBeforeAnythingIsSpentAsync()
    {
        using var p = await TwoWithRingsAsync();
        p.B.LeftTheGame = true;

        (await EngageAsync(p)).Should().Be(PlayerEntity.PairOutcome.Unavailable);

        p.A.Player.Gold.Should().Be(5 * FEE);
        (await CountsAsync(PLAYER_ID)).Should().Be((1, 0, 0));
        (await PairRowsAsync()).Should().BeEmpty();
    }
}

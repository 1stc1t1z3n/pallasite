using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>CG-10 (M8): what a wedding that did not happen owes, and that each thing owed is paid once (docs/design/social/marriage.md)</summary>
public partial class ItemDropPersistenceTests
{
    private MarriageService Marriages(params PlayerEntity[] online) => Marriages(new GameOptions { Marriage = Open }, true, online);

    private MarriageService Marriages(GameOptions options, bool refund, params PlayerEntity[] online)
    {
        options.Marriage.RefundOnLostCeremony = refund;
        var world = Substitute.For<IWorld>();
        foreach (var player in online) world.GetPlayerByPid(player.Player.Id).Returns(player);
        _itemManager.GetItem(ENGAGEMENT_RING).Returns(new ItemData { Id = ENGAGEMENT_RING, Size = 1 });
        _itemManager.CreateItem(Arg.Any<ItemData>(), 1).Returns(call => new ItemInstance { ItemId = call.Arg<ItemData>().Id, Count = 1 });
        return new MarriageService(NullLogger<MarriageService>.Instance, _services.GetRequiredService<IServiceScopeFactory>(), world, TimeProvider.System,
            Options.Create(options), _events, _services);
    }

    /// <summary>Two engaged, their wedding's hour over: A paid the fee, each holds a Wedding Ring</summary>
    private async Task<Pair> WeddingOverAsync()
    {
        var p = await TwoWithRingsAsync();
        (await EngageAsync(p)).Should().Be(PlayerEntity.PairOutcome.Done);
        (await PlayerEntity.PairUnitAsync(p.A, default, p.B, default, PairChangeKind.Ceremony, DateTime.UtcNow.AddMinutes(-1))).Should().Be(PlayerEntity.PairOutcome.Done);
        return p;
    }

    /// <summary>The row is annulled with what is owed noted, and nothing paid yet: what a restart right after the annulment leaves</summary>
    private static async Task AnnulOnlyAsync(Pair p) =>
        (await PlayerEntity.PairUnitAsync(p.A, default, null, default, PairChangeKind.Annul, PairNow, OTHER_PLAYER, 1)).Should().Be(PlayerEntity.PairOutcome.Done);

    private async Task<List<MarriageRefund>> OwedRowsAsync()
    {
        await Queue.FlushAsync();
        _db.ChangeTracker.Clear();
        return await _db.MarriageRefunds.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
    }

    private int LinesOf(Text text) => _connection.ReceivedCalls().SelectMany(c => c.GetArguments()).OfType<ChatOutcoming>().Count(m => m.Message == text.Format(Language.Pt));

    private async Task RefundedInFullAsync(Pair p)
    {
        (await OwedRowsAsync()).Should().BeEmpty();
        (await CountsAsync(PLAYER_ID)).Should().Be((1, 0, 0));
        (await CountsAsync(OTHER_PLAYER)).Should().Be((1, 0, 0));
        (p.A.Player.Gold, p.B.Player.Gold).Should().Be((5 * FEE, 0u));
    }

    [Fact]
    public async Task BothPartnersSettleTheSameLostWeddingAtOnce_AndEachThingIsPaidOnceAsync()
    {
        using var p = await WeddingOverAsync();
        var service = Marriages(p.A, p.B);

        await Task.WhenAll(service.EnterAsync(p.A), service.EnterAsync(p.B));
        await service.SettleAsync(p.A);
        await service.SettleAsync(p.B);

        (await PairRowsAsync()).Should().BeEmpty();
        await RefundedInFullAsync(p);
    }

    [Fact]
    public async Task TwoClaimsAtTheSameMoment_AtLoginAndAtTheOldLady_PayOnceAsync()
    {
        using var p = await WeddingOverAsync();
        await AnnulOnlyAsync(p); // a restart between the annulment and the claim: the rows are all that is left
        (p.A.Marriage, p.B.Marriage) = (null, null);
        var service = Marriages(p.A, p.B);

        await Task.WhenAll(service.SettleAsync(p.A), service.SettleAsync(p.A));
        await Task.WhenAll(service.SettleAsync(p.B), service.SettleAsync(p.B));
        await service.SettleAsync(p.A);

        await RefundedInFullAsync(p);
    }

    [Theory]
    [InlineData("annulment first")]
    [InlineData("deletion first")]
    [InlineData("at once")]
    public async Task AnAnnulmentAndADeletionOfTheOther_OweTheOneWhoStaysOnceAsync(string order)
    {
        using var p = await WeddingOverAsync();
        using var scope = _services.CreateScope();
        // on another core, where the deleted one is not in the game
        using var elsewhere = new WriteBehindQueue(_services.GetRequiredService<IServiceScopeFactory>(), NullLogger<WriteBehindQueue>.Instance);
        var repository = new DbPlayerRepository(scope.ServiceProvider.GetRequiredService<GameDbContext>(), elsewhere);
        Task AnnulAsync() => PlayerEntity.PairUnitAsync(p.A, default, null, default, PairChangeKind.Annul, PairNow, OTHER_PLAYER, 1); // refused when the row is gone
        async Task DeleteAsync() => (await repository.DeletePlayerAsync(p.B.Player)).Should().BeTrue();

        if (order == "annulment first")
        {
            await AnnulAsync();
            await Queue.FlushAsync();
            await DeleteAsync();
        }
        else if (order == "deletion first")
        {
            await DeleteAsync();
            await AnnulAsync();
        }
        else await Task.WhenAll(AnnulAsync(), DeleteAsync());

        (await PairRowsAsync()).Should().BeEmpty();
        (await OwedRowsAsync()).Select(x => (x.PlayerId, x.Ring, x.Yang)).Should()
            .BeEquivalentTo([(PLAYER_ID, true, 0L), (PLAYER_ID, false, (long)FEE)]);
    }

    [Fact]
    public async Task TwoThatReadTheSameRowBeforeEitherRemovedIt_NoteWhatIsOwedOnceAsync()
    {
        using var p = await WeddingOverAsync();
        await Queue.FlushAsync();
        _db.ChangeTracker.Clear();
        var seen = await _db.Marriages.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken); // as both paths read it

        await MarriageRefund.RemoveAndOweAsync(_db, seen, [PLAYER_ID], fromDeletion: false, TestContext.Current.CancellationToken);
        await MarriageRefund.RemoveAndOweAsync(_db, seen, [PLAYER_ID], fromDeletion: true, TestContext.Current.CancellationToken);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        (await OwedRowsAsync()).Should().HaveCount(2, "the ring and the yang, once");
    }

    [Fact]
    public async Task WithOneOfTheTwoOffline_TheOtherIsPaid_AndHisWaitsForHimAsync()
    {
        using var p = await WeddingOverAsync();

        await Marriages(p.A).EnterAsync(p.A);

        (await CountsAsync(PLAYER_ID)).Should().Be((1, 0, 0));
        p.A.Player.Gold.Should().Be(5 * FEE);
        (await OwedRowsAsync()).Should().ContainSingle().Which.PlayerId.Should().Be(OTHER_PLAYER);
        await Marriages(p.B).EnterAsync(p.B);
        await RefundedInFullAsync(p);
    }

    [Fact]
    public async Task ARingWaitsWithoutAWeddingRing_OrWithANewPair_WithOneLine_WhileTheYangIsPaidAsync()
    {
        using var p = await WeddingOverAsync();
        await AnnulOnlyAsync(p);
        p.A.Marriage = new MarriageView(77, 999, "Outro", MarriageState.Engaged, DateTime.UtcNow, 0);
        _db.MarriageRefunds.Add(new MarriageRefund { PlayerId = PLAYER_ID, Ring = true }); // a second ring owed from before
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var service = Marriages(p.A);
        _connection.ClearReceivedCalls();

        await service.SettleAsync(p.A);

        p.A.Player.Gold.Should().Be(5 * FEE, "the yang does not wait for the ring");
        (await OwedRowsAsync()).Where(x => x.PlayerId == PLAYER_ID).Should().HaveCount(2).And.OnlyContain(x => x.Ring);
        LinesOf(Texts.Marriage.NoRoomForRefund).Should().Be(1, "one line however many wait");

        // no pair any more, and no Wedding Ring either: it still waits
        p.A.Marriage = null;
        var wedding = p.A.Inventory.Items.Single(i => i.ItemId == WEDDING_RING);
        p.A.RemoveItem(wedding);
        await service.SettleAsync(p.A);
        (await OwedRowsAsync()).Where(x => x.PlayerId == PLAYER_ID).Should().HaveCount(2);
    }

    [Fact]
    public async Task WithAFullBag_TheRingWaits_AndIsPaidWhenThereIsRoomAsync()
    {
        using var p = await WeddingOverAsync();
        await AnnulOnlyAsync(p);
        p.A.Marriage = null;
        var fillers = new List<ItemInstance>();
        while (true)
        {
            var filler = new ItemInstance { ItemId = ENGAGEMENT_RING + 100, Count = 1 };
            if (!await p.A.Inventory.PlaceItemAsync(filler)) break;
            fillers.Add(filler);
        }

        var service = Marriages(p.A);
        await service.SettleAsync(p.A);
        (await OwedRowsAsync()).Should().Contain(x => x.PlayerId == PLAYER_ID && x.Ring);
        p.A.Inventory.Items.Should().Contain(i => i.ItemId == WEDDING_RING, "nothing was taken");

        p.A.RemoveItem(fillers[0]);
        await service.SettleAsync(p.A);
        (await OwedRowsAsync()).Should().NotContain(x => x.PlayerId == PLAYER_ID);
    }

    [Fact]
    public async Task YangThatWouldPassTheLimit_Waits_AndIsPaidLaterAsync()
    {
        using var p = await WeddingOverAsync();
        await AnnulOnlyAsync(p);
        p.A.Marriage = null;
        p.A.Player.Gold = uint.MaxValue - FEE + 1;
        var service = Marriages(p.A);

        await service.SettleAsync(p.A);
        p.A.Player.Gold.Should().Be(uint.MaxValue - FEE + 1);
        (await OwedRowsAsync()).Should().Contain(x => x.PlayerId == PLAYER_ID && x.Yang == FEE);

        p.A.Player.Gold = 0;
        await service.SettleAsync(p.A);
        p.A.Player.Gold.Should().Be(FEE);
    }

    [Fact]
    public async Task AClaimTheDatabaseRefuses_GivesNothing_AndIsPaidTheNextTimeAsync()
    {
        using var p = await WeddingOverAsync();
        await AnnulOnlyAsync(p);
        p.A.Marriage = null;
        var service = Marriages(p.A);
        await FailOnAsync("DELETE MarriageRefunds");

        await service.SettleAsync(p.A);

        await StopFailingAsync();
        p.A.Player.Gold.Should().Be(4 * FEE);
        (await OwedRowsAsync()).Where(x => x.PlayerId == PLAYER_ID).Should().HaveCount(2);
        (await CountsAsync(PLAYER_ID)).Should().Be((0, 1, 1));

        // a unit that could not be written holds him back until he comes in again; the row is still there for that login
        await Queue.FlushAsync();
        using var again = EntityOfSelection(await SelectAsync());
        var before = again.Player.Gold;
        await Marriages(again).EnterAsync(again);
        again.Player.Gold.Should().Be(before + FEE);
        (await OwedRowsAsync()).Should().NotContain(x => x.PlayerId == PLAYER_ID && x.Yang > 0);
    }

    [Fact]
    public async Task AClaimWhoseOutcomeIsUnknown_PutsNothingBack_AndEndsTheSessionAsync()
    {
        using var p = await WeddingOverAsync();
        await AnnulOnlyAsync(p);
        var yang = (await OwedRowsAsync()).Single(x => x.Yang > 0);
        LoseTheNextCommit();

        (await PlayerEntity.PairUnitAsync(p.A, new PlayerEntity.PairPart([], Gain: FEE), null, default, PairChangeKind.Claim, PairNow, PLAYER_ID, yang.Id))
            .Should().Be(PlayerEntity.PairOutcome.Unknown);

        _connection.Received().Close(Arg.Any<bool>());
        p.A.Player.Gold.Should().Be(5 * FEE, "the next login reads the database");
    }

    [Fact]
    public async Task AHallEmptiedForAPairMarriedMeanwhile_ChangesNothingAsync()
    {
        using var p = await WeddingOverAsync();
        (await PlayerEntity.PairUnitAsync(p.A, default, p.B, default, PairChangeKind.Marry, PairNow)).Should().Be(PlayerEntity.PairOutcome.Done);

        (await PlayerEntity.PairUnitAsync(p.A, default, null, default, PairChangeKind.Vacate, PairNow, OTHER_PLAYER)).Should().Be(PlayerEntity.PairOutcome.Refused);

        (await PairRowsAsync()).Should().ContainSingle().Which.State.Should().Be(MarriageState.Married);
        (await OwedRowsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task ARestartBeforeAnEmptiedHallIsWritten_LeavesThePairBooked_ThenAnnulsWithARefundAsync()
    {
        using var p = await TwoWithRingsAsync();
        (await EngageAsync(p)).Should().Be(PlayerEntity.PairOutcome.Done);
        (await PlayerEntity.PairUnitAsync(p.A, default, p.B, default, PairChangeKind.Ceremony, DateTime.UtcNow.AddHours(1))).Should().Be(PlayerEntity.PairOutcome.Done);

        // a new process: it knows of no hall and no emptied one, only the row
        await Marriages(p.A, p.B).EnterAsync(p.A);
        (await PairRowsAsync()).Should().ContainSingle().Which.CeremonyUntil.Should().NotBeNull("another process may hold the hall");

        await _db.Marriages.ExecuteUpdateAsync(s => s.SetProperty(x => x.CeremonyUntil, (DateTime?)DateTime.UtcNow.AddMinutes(-1)), TestContext.Current.CancellationToken);
        await Marriages(p.A, p.B).EnterAsync(p.A);
        await Marriages(p.A, p.B).EnterAsync(p.B);

        (await PairRowsAsync()).Should().BeEmpty();
        (await OwedRowsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task AnActionOnAPairThatIsGone_CostsNothing_KeepsTheSession_AndTheNextReadPaysAsync()
    {
        using var p = await WeddingOverAsync();
        await _db.Marriages.ExecuteDeleteAsync(TestContext.Current.CancellationToken); // gone behind the game's back
        _db.MarriageRefunds.Add(new MarriageRefund { PlayerId = PLAYER_ID, Yang = FEE });
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var gold = p.A.Player.Gold;
        var counts = await CountsAsync(PLAYER_ID);
        foreach (var kind in new[] { PairChangeKind.Divorce, PairChangeKind.Marry, PairChangeKind.Ceremony, PairChangeKind.Annul, PairChangeKind.Vacate })
        {
            (await PlayerEntity.PairUnitAsync(p.A, new PlayerEntity.PairPart([], Yang: kind == PairChangeKind.Divorce ? 1u : 0), p.B, default, kind, PairNow))
                .Should().Be(PlayerEntity.PairOutcome.Refused, kind.ToString());
        }

        p.A.Player.Gold.Should().Be(gold);
        (await CountsAsync(PLAYER_ID)).Should().Be(counts);
        _connection.DidNotReceive().Close(Arg.Any<bool>());

        await Marriages(p.A).EnterAsync(p.A);
        p.A.Player.Gold.Should().Be(gold + FEE);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhatADeletionNotes_IsGivenOnlyWithTheRefundOptionOnAsync(bool refund)
    {
        using var p = await TwoWithRingsAsync();
        _db.MarriageRefunds.Add(new MarriageRefund { PlayerId = PLAYER_ID, Yang = FEE, FromDeletion = true });
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var gold = p.A.Player.Gold;

        await Marriages(new GameOptions { Marriage = Open }, refund, p.A).EnterAsync(p.A);

        p.A.Player.Gold.Should().Be(refund ? gold + FEE : gold);
        (await OwedRowsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task ADivorceBeforeTheAnswerAtThePlanner_LeavesNoWeddingToMake_AndAnEmptyHallClearsOnlyTheTimeAsync()
    {
        using var p = await TwoWithRingsAsync();
        (await EngageAsync(p)).Should().Be(PlayerEntity.PairOutcome.Done);
        Task<PlayerEntity.PairOutcome> UnitAsync(PairChangeKind kind) => PlayerEntity.PairUnitAsync(p.A, default, p.B, default, kind, PairNow);

        (await UnitAsync(PairChangeKind.Vacate)).Should().Be(PlayerEntity.PairOutcome.Refused, "no time runs");
        (await UnitAsync(PairChangeKind.Ceremony)).Should().Be(PlayerEntity.PairOutcome.Done);
        (await UnitAsync(PairChangeKind.Vacate)).Should().Be(PlayerEntity.PairOutcome.Done);
        (await PairRowsAsync()).Should().ContainSingle().Which.CeremonyUntil.Should().BeNull();
        (await OwedRowsAsync()).Should().BeEmpty();

        (await UnitAsync(PairChangeKind.Ceremony)).Should().Be(PlayerEntity.PairOutcome.Done);
        (await UnitAsync(PairChangeKind.Divorce)).Should().Be(PlayerEntity.PairOutcome.Done);
        (await UnitAsync(PairChangeKind.Marry)).Should().Be(PlayerEntity.PairOutcome.Refused);
        (await PairRowsAsync()).Should().BeEmpty();
    }
}

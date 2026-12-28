#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.Game.Quest;
using Pallasite.API.Packets.Market;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Market;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Core.Persistence;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>ME3 of the player market: buying, the seller's balance, the fee and collecting yang.</summary>
public partial class ItemDropPersistenceTests
{
    private static readonly Guid BUYER_ACCOUNT = new("5a1e0000-0000-0000-0000-000000000002");

    private async Task<PlayerEntity> BuyerAsync(uint gold = 5_000_000)
    {
        await AddPlayerRowAsync(OTHER_PLAYER, "Buyer");
#pragma warning disable CA2000
        var buyer = SecondCharacter();
#pragma warning restore CA2000
        buyer.Connection.AccountId.Returns(BUYER_ACCOUNT);
        buyer.Player.Level = 25;
        buyer.Player.Gold = gold;
        await _db.Players.Where(x => x.Id == OTHER_PLAYER)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.Gold, gold), TestContext.Current.CancellationToken);
        return buyer;
    }

    /// <summary>One listing by the seller, visible to others (past the first minute)</summary>
    private async Task<MarketListing> ListedAsync(long price)
    {
        // the clock of the test is the real one, since MySQL and PostgreSQL judge a listing by their own clock; the first minute is skipped by
        // moving the listing's start into the past, which is the same on every provider
        _time.SetUtcNow(DateTimeOffset.UtcNow);
        var item = await BagItemAsync(MARKET_OK);
        await SellAsync(item, price);
        var visible = _time.GetUtcNow().UtcDateTime.AddMinutes(-1);
        await _db.MarketListings.ExecuteUpdateAsync(x => x.SetProperty(l => l.VisibleAt, visible), TestContext.Current.CancellationToken);
        return (await ListingsAsync()).Single();
    }

    private async Task<PlayerEntity> ThirdAsync(uint gold)
    {
        await AddPlayerRowAsync(3, "Third");
#pragma warning disable CA2000
        var third = OtherPlayer(3, "Third", null!);
#pragma warning restore CA2000
        third.Connection.AccountId.Returns(Guid.NewGuid());
        third.Connection.Player.Returns(third);
        third.Map = _player.Map;
        third.Player.Level = 25;
        third.Player.Gold = gold;
        await _db.Players.Where(x => x.Id == 3).ExecuteUpdateAsync(x => x.SetProperty(p => p.Gold, gold), TestContext.Current.CancellationToken);
        return third;
    }

    private async Task<long> BalanceOfAsync(Guid account)
    {
        await Queue.FlushAsync();
        return await _db.MarketBalances.AsNoTracking().Where(x => x.AccountId == account).Select(x => x.Yang)
            .SingleOrDefaultAsync(TestContext.Current.CancellationToken);
    }

    [Theory] // on the three providers: the claim of a listing, the box and the sales table are what differs
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Buy_MovesTheItem_TheYang_TheFeeIsDestroyed_AndTheSaleIsWritten(DatabaseProvider provider)
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000_000);

        await _market.BuyAsync(buyer, listing.Number, 1_000_000);

        (await ListingsAsync()).Should().BeEmpty();
        buyer.Inventory.Items.Should().ContainSingle(x => x.Id == listing.ItemId);
        buyer.Player.Gold.Should().Be(4_000_000);
        await Queue.FlushAsync();
        (await _db.Players.AsNoTracking().Where(x => x.Id == OTHER_PLAYER).Select(x => (long)x.Gold).SingleAsync(TestContext.Current.CancellationToken))
            .Should().Be(4_000_000);
        (await BalanceOfAsync(STORAGE_ACCOUNT)).Should().Be(960_000, "the 4% fee is destroyed, the rest waits in the seller's box");
        var sale = (await _db.MarketSales.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken)).Should().ContainSingle().Subject;
        (sale.Vnum, sale.Price, sale.Fee, sale.SellerAccountId, sale.BuyerAccountId, sale.Source).Should()
            .Be((MARKET_OK, 1_000_000L, 40_000L, STORAGE_ACCOUNT, BUYER_ACCOUNT, MarketSaleSource.Market));
    }

    [Fact]
    public async Task AListingLeftHeld_OnceItsHoldHasPassed_IsOpenAgain_ForBuyingAndWithdrawing()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000_000);
        var past = _time.GetUtcNow().UtcDateTime.AddMinutes(-1);
        // an erasure given up or a crash left it held: the hold has passed
        await _db.MarketListings.ExecuteUpdateAsync(x => x.SetProperty(l => l.State, MarketState.Held).SetProperty(l => l.HeldBy, (Guid?)Guid.NewGuid())
            .SetProperty(l => l.HeldUntil, (DateTime?)past), TestContext.Current.CancellationToken);

        await _market.BuyAsync(buyer, listing.Number, 1_000_000);

        (await ListingsAsync()).Should().BeEmpty();
        buyer.Inventory.Items.Should().ContainSingle(x => x.Id == listing.ItemId);
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Buy_Refusals_ChangeNothing(DatabaseProvider provider)
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync(900_000);
        var listing = await ListedAsync(1_000_000);

        await _market.BuyAsync(buyer, listing.Number, 999_999);       // not the price shown
        await _market.BuyAsync(buyer, listing.Number, 1_000_000);     // not enough yang
        await _market.BuyAsync(_player, listing.Number, 1_000_000);   // own listing
        await _market.BuyAsync(buyer, listing.Number + 99, 1_000_000); // not on sale

        (await ListingsAsync()).Should().ContainSingle().Which.State.Should().Be(MarketState.Open);
        buyer.Player.Gold.Should().Be(900_000);
        (await BalanceOfAsync(STORAGE_ACCOUNT)).Should().Be(0);
    }

    [Fact]
    public async Task Buy_WhenTheDatabaseRefusesTheClaimTwice_TriesAgain_AndBuys()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000_000);
        _contexts.RefuseHolds = 2;

        await _market.BuyAsync(buyer, listing.Number, 1_000_000);

        _contexts.Refused.Should().Be(2);
        (await ListingsAsync()).Should().BeEmpty();
        buyer.Player.Gold.Should().Be(4_000_000);
    }

    [Fact]
    public async Task Buy_WhenTheDatabaseKeepsRefusingTheClaim_ChargesNothing_AndLeavesTheListingOpen()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000_000);
        _contexts.RefuseHolds = 100;

        await _market.BuyAsync(buyer, listing.Number, 1_000_000);

        _contexts.Refused.Should().Be(8, "the claim: the first try and three more; and the same for the release that follows");
        _contexts.RefuseHolds = 0;
        (await ListingsAsync()).Single().State.Should().Be(MarketState.Open);
        buyer.Player.Gold.Should().Be(5_000_000);
        buyer.Inventory.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Buy_InTheFirstMinute_IsRefused()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var item = await BagItemAsync(MARKET_OK);
        await SellAsync(item, 1_000);
        var number = (await ListingsAsync()).Single().Number;

        await _market.BuyAsync(buyer, number, 1_000);

        (await ListingsAsync()).Single().State.Should().Be(MarketState.Open);
        buyer.Player.Gold.Should().Be(5_000_000);
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Buy_WithAFullBag_SendsTheItemToTheBox_ButTheBoxAtFortyThingsRefusesBeforeTheHold(DatabaseProvider provider)
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000);
        while (await buyer.Inventory.PlaceItemAsync(new ItemInstance { ItemId = MARKET_OK, Count = 1 })) { }

        await _market.BuyAsync(buyer, listing.Number, 1_000);

        var row = (await ListingsAsync()).Should().ContainSingle().Subject;
        (row.State, row.OwnerAccountId, row.BoxReason, row.HeldBy).Should()
            .Be((MarketState.Box, (Guid?)BUYER_ACCOUNT, MarketBoxReason.Bought, (Guid?)null));
        buyer.Player.Gold.Should().Be(5_000_000 - 1_000);

        // 39 more things in the buyer's box: at forty, with no room, nothing is held and nothing is paid
        await AddListingRowsAsync(0, 39, BUYER_ACCOUNT);
        await SellAsync(await BagItemAsync(MARKET_OK), 1_000);
        _time.Advance(TimeSpan.FromSeconds(61));
        var second = (await ListingsAsync()).Single(x => x.State == MarketState.Open).Number;
        await _market.BuyAsync(buyer, second, 1_000);
        (await ListingsAsync()).Single(x => x.Number == second).State.Should().Be(MarketState.Open);
        buyer.Player.Gold.Should().Be(5_000_000 - 1_000);
    }

    [Theory] // on the three providers: the claim of a listing, the box and the sales table are what differs
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Buy_ByTwoBuyersAtOnce_GivesTheItemToOne_AndChargesOne(DatabaseProvider provider)
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000_000);
        using var second = await ThirdAsync(4_000_000);

        await Task.WhenAll(_market.BuyAsync(buyer, listing.Number, 1_000_000), _market.BuyAsync(second, listing.Number, 1_000_000));

        (await ListingsAsync()).Should().BeEmpty();
        (buyer.Inventory.Items.Count + second.Inventory.Items.Count).Should().Be(1);
        (buyer.Player.Gold + second.Player.Gold).Should().Be(5_000_000 + 4_000_000 - 1_000_000);
        (await BalanceOfAsync(STORAGE_ACCOUNT)).Should().Be(960_000);
        (await _db.MarketSales.CountAsync(TestContext.Current.CancellationToken)).Should().Be(1);
    }

    [Fact]
    public async Task CollectYang_TakesWhatTheCharacterMayHold_AndTheRestStays()
    {
        await MarketSceneAsync(1_999_999_000);
        _db.MarketBalances.Add(new MarketBalance { AccountId = STORAGE_ACCOUNT, Yang = 5_000, UpdatedAt = _time.GetUtcNow().UtcDateTime });
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        _db.ChangeTracker.Clear();

        await _market.CollectAsync(_player);

        _player.Player.Gold.Should().Be(1_999_999_999);
        (await BalanceOfAsync(STORAGE_ACCOUNT)).Should().Be(4_001);
        (await GoldInDatabaseAsync()).Should().Be(1_999_999_999);
    }

    /// <summary>A full purse is told as such, with what waits; an empty box is still "nothing to collect"</summary>
    [Theory]
    [InlineData(5_000L, false)]
    [InlineData(5_000L, true)] // everything in the box, by the command
    [InlineData(0L, false)]
    public async Task CollectYang_WithAFullPurse_SaysSo_AndTheYangWaits(long waits, bool all)
    {
        await MarketSceneAsync(1_999_999_999);
        if (waits > 0) await SeedBalanceAsync(waits);

        if (all) await _market.CollectAsync(_player);
        else await _market.ActAsync(_player, new MarketAct { Request = 1, Kind = (byte)MarketActKind.CollectYang });

        if (!all) LastReplyCode(_player, 1).Should().Be((ushort)(waits > 0 ? MarketCode.PurseFull : MarketCode.NothingToCollect));
        Said().Where(x => x.Is(Texts.Market.PurseFull) && x.Contains('5')).Should().HaveCount(waits > 0 ? 1 : 0);
        Said().Where(x => x.Is(Texts.Market.NothingToCollect)).Should().HaveCount(waits > 0 ? 0 : 1);
        _player.Player.Gold.Should().Be(1_999_999_999);
        (await BalanceOfAsync(STORAGE_ACCOUNT)).Should().Be(waits);
    }

    /// <summary>A refusal that was told is not followed by "nothing to collect"</summary>
    [Fact]
    public async Task CollectYang_RefusedByTheDatabase_SaysOneThing()
    {
        await MarketSceneAsync();
        await SeedBalanceAsync(5_000);
        await FailOnAsync(FAIL_PLAYER_UPDATE);

        await _market.ActAsync(_player, new MarketAct { Request = 1, Kind = (byte)MarketActKind.CollectYang });

        await StopFailingAsync();
        LastReplyCode(_player, 1).Should().Be((ushort)MarketCode.Closed);
        Said().Should().NotContain(x => x.Is(Texts.Market.NothingToCollect));
        (await BalanceOfAsync(STORAGE_ACCOUNT)).Should().Be(5_000);
    }

    [Theory] // on the three providers: the claim of a listing, the box and the sales table are what differs
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task CollectYang_ByTwoCharactersOfTheAccount_PaysItOnce(DatabaseProvider provider)
    {
        await MarketSceneAsync();
        using var other = await BuyerAsync(0);
        other.Connection.AccountId.Returns(STORAGE_ACCOUNT);
        _db.MarketBalances.Add(new MarketBalance { AccountId = STORAGE_ACCOUNT, Yang = 10_000, UpdatedAt = _time.GetUtcNow().UtcDateTime });
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        _db.ChangeTracker.Clear();

        await Task.WhenAll(_market.CollectAsync(_player), _market.CollectAsync(other));

        (_player.Player.Gold + other.Player.Gold).Should().Be(50_000 + 10_000);
        (await BalanceOfAsync(STORAGE_ACCOUNT)).Should().Be(0);
    }

    [Fact]
    public async Task ATake_NeverSealed_GoesBackToTheBalanceOnce_AndASealAfterItIsRefused()
    {
        await MarketSceneAsync();
        _db.MarketBalances.Add(new MarketBalance { AccountId = STORAGE_ACCOUNT, Yang = 10_000, UpdatedAt = _time.GetUtcNow().UtcDateTime });
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        _db.ChangeTracker.Clear();
        var repo = _scope.ServiceProvider.GetRequiredService<IMarketRepository>();

        var take = await repo.TakeAsync(STORAGE_ACCOUNT, 4_000, 60);
        take.Should().NotBeNull();
        (await BalanceOfAsync(STORAGE_ACCOUNT)).Should().Be(6_000);
        (await repo.TakeAsync(STORAGE_ACCOUNT, 7_000, 60)).Should().BeNull("the balance has less");
        (await repo.ReturnExpiredTakesAsync(10)).Should().Be(0, "its time is not over");

        _time.Advance(TimeSpan.FromSeconds(61));
        (await repo.ReturnExpiredTakesAsync(10)).Should().Be(1);
        (await repo.ReturnExpiredTakesAsync(10)).Should().Be(0);
        (await BalanceOfAsync(STORAGE_ACCOUNT)).Should().Be(10_000);

        var seal = async () =>
        {
            using var unit = Queue.BeginCommitUnit();
            Queue.SealMarketTake(PLAYER_ID, take!.Id, null);
            Queue.AddMarketBalance(PLAYER_ID, BUYER_ACCOUNT, 1, null); // something to write, as the credit of the character is
            await unit.CommitAsync();
        };
        await seal.Should().ThrowAsync<StorageConflictException>();
        (await BalanceOfAsync(STORAGE_ACCOUNT)).Should().Be(10_000);
    }

    [Fact]
    public void TheMarketReasons_OnlyMoveThings_AndTheFeesAreToldByTheFlow()
    {
        foreach (var reason in new[] { MoveReason.MarketListed, MoveReason.MarketWithdrawn, MoveReason.MarketCollected, MoveReason.MarketBought, MoveReason.MarketYangCollected })
        {
            EconomyMeter.IsMoveOnly(reason).Should().BeTrue(reason.ToString());
        }
    }

    [Fact]
    public async Task AListedPieceThatTheServerBindsLater_IsNotSold_AndTheJobEndsItToTheBoxOfItsSeller()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000_000);
        _itemManager.GetItem(MARKET_OK).Returns(new ItemData { Id = MARKET_OK, Size = 1, AntiFlags = (uint)(EAntiFlags.GIVE | EAntiFlags.MYSHOP) }); // bound after it was listed

        await _market.BuyAsync(buyer, listing.Number, 1_000_000);

        buyer.Inventory.Items.Should().NotContain(x => x.Id == listing.ItemId);
        buyer.Player.Gold.Should().Be(5_000_000, "nothing was charged");
        using var job = new MarketEndJob(_services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new GameOptions { Market = { Enabled = true, AttemptWaitMilliseconds = 0 } }), _world, _itemManager, _time,
            NullLogger<MarketEndJob>.Instance);
        (await job.RunOnceAsync(TestContext.Current.CancellationToken)).Should().Be(1);
        (await ListingsAsync()).Should().ContainSingle().Which.State.Should().Be(MarketState.Box, "it goes back to its seller as any end does");
    }

    [Fact]
    public async Task TheLookAtTheBoundPieces_IsDoneOnlyOnceItSucceeded_AFirstRunThatThrewLooksAgain()
    {
        await MarketSceneAsync();
        await ListedAsync(1_000_000);
        var bound = new ItemData { Id = MARKET_OK, Size = 1, AntiFlags = (uint)(EAntiFlags.GIVE | EAntiFlags.MYSHOP) };
        _itemManager.GetItem(MARKET_OK).Returns(_ => throw new InvalidOperationException("the first look fails"), _ => bound);
        using var job = new MarketEndJob(_services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new GameOptions { Market = { Enabled = true, AttemptWaitMilliseconds = 0 } }), _world, _itemManager, _time,
            NullLogger<MarketEndJob>.Instance);

        await job.Invoking(j => j.RunOnceAsync(TestContext.Current.CancellationToken)).Should().ThrowAsync<InvalidOperationException>();
        (await job.RunOnceAsync(TestContext.Current.CancellationToken)).Should().Be(1, "the second run looked again and ended the bound piece");
        (await ListingsAsync()).Should().ContainSingle().Which.State.Should().Be(MarketState.Box);
    }

    [Fact]
    public async Task TheLookAtTheBoundPieces_WaitsForTheQuestsToBindTheirItems()
    {
        await MarketSceneAsync();
        await ListedAsync(1_000_000);
        _itemManager.GetItem(MARKET_OK).Returns(new ItemData { Id = MARKET_OK, Size = 1, AntiFlags = (uint)(EAntiFlags.GIVE | EAntiFlags.MYSHOP) });
        var binding = new QuestBinding();
        using var job = new MarketEndJob(_services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new GameOptions { Market = { Enabled = true, AttemptWaitMilliseconds = 0 } }), _world, _itemManager, _time,
            NullLogger<MarketEndJob>.Instance, binding: binding);

        (await job.RunOnceAsync(TestContext.Current.CancellationToken)).Should().Be(0, "the quests have not bound yet: no look");
        (await ListingsAsync()).Should().ContainSingle().Which.State.Should().Be(MarketState.Open);

        binding.Set();
        (await job.RunOnceAsync(TestContext.Current.CancellationToken)).Should().Be(1);
        (await ListingsAsync()).Should().ContainSingle().Which.State.Should().Be(MarketState.Box);
    }
}

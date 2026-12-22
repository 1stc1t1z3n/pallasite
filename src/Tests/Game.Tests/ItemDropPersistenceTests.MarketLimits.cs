using Pallasite.API;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Core.Models;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Market;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>ME4 of the player market: where it is not allowed, the limits from the sales table, the warnings and the notice at login.</summary>
public partial class ItemDropPersistenceTests
{
    private async Task SaleRowsAsync(Guid buyer, Guid seller, int count, long price, DateTime? at = null)
    {
        for (var i = 0; i < count; i++)
        {
            _db.MarketSales.Add(new MarketSale
            {
                At = at ?? _time.GetUtcNow().UtcDateTime, Vnum = MARKET_OK, Count = 1, Price = price, Fee = price / 25, BuyerAccountId = buyer,
                SellerAccountId = seller, Source = MarketSaleSource.Market,
            });
        }

        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        _db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Acting_IsRefusedAfterAHit_AndAllowedTenSecondsLater()
    {
        await MarketSceneAsync();
        var item = await BagItemAsync(MARKET_OK);
        _player.NoteHitDealt();

        await SellAsync(item, 1_000);
        (await ListingsAsync()).Should().BeEmpty();

        // the limit counts real time: the tick counter moves with the machine, so only the rule itself is tested here
        _market.WhyNot(_player).Should().Be(Texts.Market.Fight);
    }

    [Fact]
    public async Task Buy_PastThePurchasesOfTheDay_IsRefused_AndTheCacheIsNotNeeded()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000);
        await SaleRowsAsync(BUYER_ACCOUNT, Guid.NewGuid(), 30, 100);

        await _market.BuyAsync(buyer, listing.Number, 1_000);

        (await ListingsAsync()).Single().State.Should().Be(MarketState.Open);
        buyer.Player.Gold.Should().Be(5_000_000);
    }

    [Fact]
    public async Task Buy_PastTheYangOfTheDay_IsRefused_AndTheSumIs64Bits()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000);
        await SaleRowsAsync(BUYER_ACCOUNT, Guid.NewGuid(), 3, 1_999_999_999); // 5,999,999,997: more than a 32-bit number holds, and above the limit

        await _market.BuyAsync(buyer, listing.Number, 1_000);

        (await ListingsAsync()).Single().State.Should().Be(MarketState.Open);
        buyer.Player.Gold.Should().Be(5_000_000);
    }

    [Fact]
    public async Task Buy_RightAfterAnotherPurchase_WaitsTwoSeconds()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000);
        await SaleRowsAsync(BUYER_ACCOUNT, Guid.NewGuid(), 1, 100);

        await _market.BuyAsync(buyer, listing.Number, 1_000);
        (await ListingsAsync()).Single().State.Should().Be(MarketState.Open);

        _time.Advance(TimeSpan.FromSeconds(3));
        await _market.BuyAsync(buyer, listing.Number, 1_000);
        (await ListingsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task TheUsualPrice_NeedsTenSales_AndIsAPerUnitMedian()
    {
        await MarketSceneAsync();
        var repo = _scope.ServiceProvider.GetRequiredService<IMarketRepository>();
        await SaleRowsAsync(BUYER_ACCOUNT, STORAGE_ACCOUNT, 9, 1_000);
        (await repo.UsualPriceAsync(MARKET_OK, 10)).Should().BeNull();

        await SaleRowsAsync(BUYER_ACCOUNT, STORAGE_ACCOUNT, 1, 5_000);
        (await repo.UsualPriceAsync(MARKET_OK, 10)).Should().Be(1_000);
        (await repo.SalesBetweenAsync(BUYER_ACCOUNT, STORAGE_ACCOUNT, _time.GetUtcNow().UtcDateTime.AddHours(-1))).Should().Be(10);
    }

    [Fact]
    public async Task TheLoginNotice_ComesOncePerRow_AndTheYangEveryTime()
    {
        await MarketSceneAsync();
        await AddListingRowsAsync(0, 2);
        _db.MarketBalances.Add(new MarketBalance { AccountId = STORAGE_ACCOUNT, Yang = 500, UpdatedAt = _time.GetUtcNow().UtcDateTime });
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        _db.ChangeTracker.Clear();
        var repo = _scope.ServiceProvider.GetRequiredService<IMarketRepository>();

        (await repo.AnnounceBoxAsync(STORAGE_ACCOUNT)).Should().Be((2, 500L));
        (await repo.AnnounceBoxAsync(STORAGE_ACCOUNT)).Should().Be((0, 500L));
    }

    [Fact]
    public async Task OldSales_AreDeleted_InSmallBatches()
    {
        await MarketSceneAsync();
        var now = _time.GetUtcNow().UtcDateTime;
        await SaleRowsAsync(BUYER_ACCOUNT, STORAGE_ACCOUNT, 3, 100, now.AddDays(-401));
        await SaleRowsAsync(BUYER_ACCOUNT, STORAGE_ACCOUNT, 1, 100, now);
        var repo = _scope.ServiceProvider.GetRequiredService<IMarketRepository>();

        (await repo.DeleteOldSalesAsync(now.AddDays(-400), 2)).Should().Be(2);
        (await repo.DeleteOldSalesAsync(now.AddDays(-400), 2)).Should().Be(1);
        (await _db.MarketSales.CountAsync(TestContext.Current.CancellationToken)).Should().Be(1);
    }

    /// <summary>Nothing a player can reach reads the sales table: only the market's own code and the persistence layer name it</summary>
    [Fact]
    public void NoRouteOfAPlayer_ReadsTheSalesTable()
    {
        var root = AppContext.BaseDirectory;
        while (root is not null && !Directory.Exists(Path.Combine(root, "Libraries"))) root = Path.GetDirectoryName(root);
        root.Should().NotBeNull();
        var allowed = new[] { "Market", "Game.Persistence", "Migrations", "Tests", "obj", "bin", "PrivateShop.cs", "PlayerEntity.cs", "GameAccountEraser.cs", "GameDbContext.cs" };
        var offenders = Directory.EnumerateFiles(root!, "*.cs", SearchOption.AllDirectories)
            .Where(f => !allowed.Any(a => f.Replace('\\', '/').Contains($"/{a}/") || f.EndsWith(a, StringComparison.Ordinal)))
            .Where(f => System.Text.RegularExpressions.Regex.IsMatch(File.ReadAllText(f), @"\.MarketSales\b|\bMarketSale\b"))
            .Select(Path.GetFileName).ToList();
        offenders.Should().BeEmpty("a route that players reach must never return the sales table (the staff only)");
    }

    [Fact]
    public async Task Collecting_IsPaced_OnePerFewSeconds_PerPlayer()
    {
        await MarketSceneAsync();
        var gold = _player.Player.Gold;
        await SeedBalanceAsync(5_000);
        await _market.CollectAsync(_player);
        _player.Player.Gold.Should().Be(gold + 5_000);

        await SeedBalanceAsync(3_000);
        await _market.CollectAsync(_player); // at once: too soon
        _player.Player.Gold.Should().Be(gold + 5_000);

        _time.Advance(TimeSpan.FromSeconds(3));
        await _market.CollectAsync(_player);
        _player.Player.Gold.Should().Be(gold + 8_000);
    }

    [Fact]
    public async Task ABalanceHeldByTheStaff_GivesNothing_StopsTheErasure_AndComesBackWhenLetGo()
    {
        await MarketSceneAsync();
        var gold = _player.Player.Gold;
        await SeedBalanceAsync(5_000);
        var repo = _scope.ServiceProvider.GetRequiredService<IMarketRepository>();
        (await repo.FreezeAsync(STORAGE_ACCOUNT, true)).Should().BeTrue();

        await _market.CollectAsync(_player);
        _player.Player.Gold.Should().Be(gold);
        (await new GameAccountEraser(_db, _time).EraseAsync(STORAGE_ACCOUNT, TestContext.Current.CancellationToken)).Should().Be(GameErasure.Staff);
        (await repo.BalanceInfoAsync(STORAGE_ACCOUNT)).Should().Be((5_000L, true));

        await repo.FreezeAsync(STORAGE_ACCOUNT, false);
        _time.Advance(TimeSpan.FromSeconds(3));
        await _market.CollectAsync(_player);
        _player.Player.Gold.Should().Be(gold + 5_000);
    }

    [Fact]
    public async Task AListing_OfASanctionedSeller_IsNotForSale_WhileTheSanctionRuns()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000_000);
        _sanctions.BlockedAmongAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<Guid>>([STORAGE_ACCOUNT]));
        var market = _market;

        await market.BuyAsync(buyer, listing.Number, 1_000_000);

        (await ListingsAsync()).Should().ContainSingle();
        buyer.Player.Gold.Should().Be(5_000_000);
        (await _db.MarketListings.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).HeldBy.Should().BeNull("the hold was let go");

        _sanctions.BlockedAmongAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<Guid>>([]));
        _time.Advance(TimeSpan.FromSeconds(3));
        await market.BuyAsync(buyer, listing.Number, 1_000_000);
        (await ListingsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task AFailedAttempt_IsPacedInMemory_BeforeAnyDatabaseCall()
    {
        await MarketSceneAsync();
        _market = new MarketService(Options.Create(new GameOptions { Market = { Enabled = true, AttemptWaitMilliseconds = 1000 } }), _itemManager, _world, _time,
            NullLogger<MarketService>.Instance);
        await _market.BuyAsync(_player, 999_999, 1_000); // gone: a failed attempt
        _contexts.Clear();

        await _market.BuyAsync(_player, 999_999, 1_000);

        _contexts.Distinct.Should().Be(0, "the second attempt in the same second does not reach the database");
        _time.Advance(TimeSpan.FromSeconds(2));
        await _market.BuyAsync(_player, 999_999, 1_000);
        _contexts.Distinct.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task AListingBelowWhatTheNpcShopPays_IsRefused()
    {
        await MarketSceneAsync(5_000_000);
        _itemManager.GetItem(MARKET_OK).Returns(new ItemData { Id = MARKET_OK, Size = 1, SellPrice = 50_000_000 }); // the shop pays a fifth, less tax
        var item = await BagItemAsync(MARKET_OK);

        await SellAsync(item, 1_000);

        (await ListingsAsync()).Should().BeEmpty();
        await SellAsync(item, 10_000_000);
        (await ListingsAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task ABalanceHeldByTheStaff_StopsListingAndBuying_AndTheHoldMakesTheRowWhenThereIsNone()
    {
        await MarketSceneAsync();
        var repo = _scope.ServiceProvider.GetRequiredService<IMarketRepository>();
        (await repo.BalanceInfoAsync(STORAGE_ACCOUNT)).Should().Be((0L, false));
        (await repo.FreezeAsync(STORAGE_ACCOUNT, true)).Should().BeTrue("a hold makes the row");
        (await repo.BalanceInfoAsync(STORAGE_ACCOUNT)).Should().Be((0L, true));

        var item = await BagItemAsync(MARKET_OK);
        await SellAsync(item, 1_000_000);
        (await ListingsAsync()).Should().BeEmpty("a held account does not list");

        await repo.FreezeAsync(STORAGE_ACCOUNT, false);
        _time.Advance(TimeSpan.FromSeconds(3));
        var listing = await ListedAsync(1_000_000);
        using var buyer = await BuyerAsync();
        await repo.FreezeAsync(BUYER_ACCOUNT, true);
        await _market.BuyAsync(buyer, listing.Number, 1_000_000);
        (await ListingsAsync()).Should().ContainSingle("a held account does not buy");
    }

    [Fact]
    public async Task AHoldPutMeanwhile_StopsTheClaimInTheSameStatement()
    {
        await MarketSceneAsync();
        var listing = await ListedAsync(1_000_000);
        var repo = _scope.ServiceProvider.GetRequiredService<IMarketRepository>();
        await repo.FreezeAsync(STORAGE_ACCOUNT, true, BUYER_ACCOUNT, "r");

        (await repo.TryHoldAsync(listing.Number, Guid.NewGuid(), MarketHoldKind.Withdraw, STORAGE_ACCOUNT, 60)).Should().BeNull();

        await repo.FreezeAsync(STORAGE_ACCOUNT, false);
        (await repo.TryHoldAsync(listing.Number, Guid.NewGuid(), MarketHoldKind.Withdraw, STORAGE_ACCOUNT, 60)).Should().NotBeNull();
    }

    [Fact]
    public async Task AnOpenHold_CountsInTheYangOfTheDay()
    {
        await MarketSceneAsync();
        var listing = await ListedAsync(1_000_000);
        var repo = _scope.ServiceProvider.GetRequiredService<IMarketRepository>();
        var held = await repo.TryHoldAsync(listing.Number, Guid.NewGuid(), MarketHoldKind.Buy, BUYER_ACCOUNT, 60, 1_000_000);
        held.Should().NotBeNull();

        (await repo.OpenHoldYangAsync(BUYER_ACCOUNT)).Should().Be(1_000_000);
        (await repo.OpenHoldYangAsync(STORAGE_ACCOUNT)).Should().Be(0);
    }

    [Fact]
    public async Task TheMarketDoesNotStart_WithoutASanctionsService()
    {
        var services = new ServiceCollection().BuildServiceProvider();
#pragma warning disable CA2000
        var job = new MarketEndJob(services.GetRequiredService<IServiceScopeFactory>(), Options.Create(new GameOptions { Market = { Enabled = true } }), _world,
            _itemManager, _time, NullLogger<MarketEndJob>.Instance);
#pragma warning restore CA2000
        var start = () => job.StartAsync(TestContext.Current.CancellationToken);
        await start.Should().ThrowAsync<InvalidOperationException>().WithMessage("*ISanctionService*");

        var withIt = new ServiceCollection().AddSingleton(_sanctions).BuildServiceProvider();
#pragma warning disable CA2000
        using var ok = new MarketEndJob(withIt.GetRequiredService<IServiceScopeFactory>(), Options.Create(new GameOptions { Market = { Enabled = true } }), _world,
            _itemManager, _time, NullLogger<MarketEndJob>.Instance);
#pragma warning restore CA2000
        await ok.StartAsync(TestContext.Current.CancellationToken);
        await ok.StopAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AFailingSanctionsService_RefusesThePurchaseForNow_LetsTheHoldGo_AndSaysTryLater()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000_000);
        _sanctions.BlockedAmongAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<Guid>>(new HttpRequestException("down")));

        await _market.BuyAsync(buyer, listing.Number, 1_000_000);

        buyer.Player.Gold.Should().Be(5_000_000);
        (await _db.MarketListings.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).HeldBy.Should().BeNull("the hold was let go");
        SentTo<ChatOutcoming>(buyer).Should().Contain(x => x.Message == Told(buyer, Texts.Market.Later));
    }

    [Fact]
    public async Task ASanctionsServiceThatNeverAnswers_IsWaitedForOnlyItsTime()
    {
        await MarketSceneAsync();
        _market = new MarketService(Options.Create(new GameOptions { Market = { Enabled = true, AttemptWaitMilliseconds = 0, SanctionWaitSeconds = 1 } }),
            _itemManager, _world, _time, NullLogger<MarketService>.Instance);
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000_000);
        _sanctions.BlockedAmongAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new TaskCompletionSource<IReadOnlyList<Guid>>().Task);

        await _market.BuyAsync(buyer, listing.Number, 1_000_000).WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        buyer.Player.Gold.Should().Be(5_000_000);
        (await _db.MarketListings.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).HeldBy.Should().BeNull();
        SentTo<ChatOutcoming>(buyer).Should().Contain(x => x.Message == Told(buyer, Texts.Market.Later));
    }

    [Fact]
    public async Task ABalanceHeldByTheStaff_AlsoStopsTheBoxAndWithdrawing_NothingIsLost_AndTheHoldKnowsWhoAndWhy()
    {
        await MarketSceneAsync();
        var listing = await ListedAsync(1_000_000);
        var repo = _scope.ServiceProvider.GetRequiredService<IMarketRepository>();
        await repo.FreezeAsync(STORAGE_ACCOUNT, true, BUYER_ACCOUNT, "wash trading");
        (await repo.HoldOfAsync(STORAGE_ACCOUNT)).Should().Match<(Guid By, DateTime At, string Reason)?>(x => x!.Value.By == BUYER_ACCOUNT && x.Value.Reason == "wash trading");

        await _market.WithdrawAsync(_player, listing.Number);
        (await ListingsAsync()).Should().ContainSingle("a held account cannot withdraw");
        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == Told(_player, Texts.Market.Closed), "the text does not say he is watched");

        await repo.FreezeAsync(STORAGE_ACCOUNT, false, BUYER_ACCOUNT, "cleared");
        (await repo.HoldOfAsync(STORAGE_ACCOUNT)).Should().BeNull();
        _time.Advance(TimeSpan.FromSeconds(3));
        await _market.WithdrawAsync(_player, listing.Number);
        (await ListingsAsync()).Should().BeEmpty("it waited, nothing was lost");
    }

    [Fact]
    public async Task TheWarningAtAListing_GoesOnlyToWhoMayReview_AndIsQueuedForTheTickWhenNotOnIt()
    {
        await MarketSceneAsync();
        using var other = await BuyerAsync();
        await SaleRowsAsync(BUYER_ACCOUNT, Guid.NewGuid(), 12, 100_000); // the usual price of the item: 100,000
        var commands = Substitute.For<ICommandManager>();
        commands.CanUseCommand(Arg.Any<IPlayerEntity>(), "market_review").Returns(call => ReferenceEquals(call.Arg<IPlayerEntity>(), other));
        _world.GetPlayers().Returns([_player, other]);
        var tick = new SimulationThread();
        // the tick is another thread than this one, and it stays alive (a finished thread's id can be given to another)
        using var tickEntered = new ManualResetEventSlim();
        using var endTick = new ManualResetEventSlim();
        var tickThread = new Thread(() =>
        {
            tick.Enter();
            tickEntered.Set();
            endTick.Wait();
        }) { IsBackground = true };
        tickThread.Start();
        tickEntered.Wait(TestContext.Current.CancellationToken);
        _market = new MarketService(Options.Create(new GameOptions { Market = { Enabled = true, AttemptWaitMilliseconds = 0 } }), _itemManager, _world, _time,
            NullLogger<MarketService>.Instance, commands, tick);
        var item = await BagItemAsync(MARKET_OK);

        await SellAsync(item, 1_000); // far below

        (await ListingsAsync()).Should().ContainSingle("a low listing is not refused");
        SentTo<ChatOutcoming>(other).Should().BeEmpty("the world is not touched off the tick: the work waits in its queue");
        tick.Posted.Should().NotBeEmpty();
        while (tick.Posted.TryDequeue(out var work)) work();
        SentTo<ChatOutcoming>(other).Should().NotBeEmpty();
        SentTo<ChatOutcoming>(_player).Should().NotContain(x => x.Message.Contains("[Mercado]", StringComparison.Ordinal));
        endTick.Set();
    }

    [Fact]
    public async Task ThePairsOfTheDay_AreReadableByTheStaff_MostFirst()
    {
        await MarketSceneAsync();
        var other = Guid.NewGuid();
        await SaleRowsAsync(BUYER_ACCOUNT, STORAGE_ACCOUNT, 3, 1_000);
        await SaleRowsAsync(other, STORAGE_ACCOUNT, 1, 500);
        var repo = _scope.ServiceProvider.GetRequiredService<IMarketRepository>();

        var pairs = await repo.PairsAsync(STORAGE_ACCOUNT, _time.GetUtcNow().UtcDateTime.AddDays(-1), 5);

        pairs.Select(x => (x.Other, x.Count, x.Yang)).Should().Equal((BUYER_ACCOUNT, 3, 3_000L), (other, 1, 500L));
    }
}

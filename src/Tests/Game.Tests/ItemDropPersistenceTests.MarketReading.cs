#pragma warning disable CA2025 // the search task is awaited before the events go
#pragma warning disable CA2000 // the services built by hand in these tests live as long as the test
using System.Diagnostics;
using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Market;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Market;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>ME5 after the private reading: what a refusal reveals, what it costs, what the search keeps, the kingdoms</summary>
public partial class ItemDropPersistenceTests
{
    private void BlockSellers(params Guid[] blocked) =>
        _sanctions.BlockedAmongAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<Guid>>(call.Arg<IReadOnlyCollection<Guid>>().Where(blocked.Contains).ToList()));

    private static MarketAct Buy(uint request, uint number, uint price) => new() { Request = request, Kind = (byte)MarketActKind.Buy, Number = number, Price = price };

    [Fact]
    public async Task ASanctionedSeller_CannotBeToldApart_ByBuyingOrQuoting()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000_000);
        BlockSellers(STORAGE_ACCOUNT);

        await _market.QuoteAsync(buyer, 1, listing.Number);
        await _market.QuoteAsync(buyer, 2, 999_999); // a number that is not there
        var quoted = SentTo<MarketQuoteResult>(buyer);
        quoted.Single(x => x.Request == 1).Open.Should().Be(0);
        quoted.Single(x => x.Request == 1).Price.Should().Be(0);
        LastReplyCode(buyer, 1).Should().Be(LastReplyCode(buyer, 2), "the quote of a banned seller answers like a listing that is gone");

        await _market.ActAsync(buyer, Buy(3, listing.Number, 1_000_000));
        LastReplyCode(buyer, 3).Should().Be((ushort)MarketCode.TooLate, "the code of a lost race, not another one");
        (await ListingsAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task ARefusal_DoesNotSendTheStatus_ASuccessDoes()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000_000);

        await _market.ActAsync(buyer, Buy(1, 999_999, 1_000));
        SentTo<MarketStatus>(buyer).Should().BeEmpty("a refusal changes nothing the window shows");

        _time.Advance(TimeSpan.FromSeconds(3));
        await _market.ActAsync(buyer, Buy(2, listing.Number, 1_000_000));
        LastReplyCode(buyer, 2).Should().Be((ushort)MarketCode.Bought);
        SentTo<MarketStatus>(buyer).Should().ContainSingle(x => x.Request == 2);
    }

    [Fact]
    public async Task Open_Quote_Own_HaveAPaceInMemory()
    {
        await MarketSceneAsync();
        _market = new MarketService(Options.Create(new GameOptions { Market = { Enabled = true, AttemptWaitMilliseconds = 900 } }), _itemManager, _world, _time,
            new MarketIndex(_itemManager, _time), NullLogger<MarketService>.Instance);

        await _market.OpenAsync(_player, 1);
        await _market.OpenAsync(_player, 2);
        await _market.OwnAsync(_player, 3, 0);
        LastReplyCode(_player, 1).Should().Be((ushort)MarketCode.Done);
        LastReplyCode(_player, 2).Should().Be((ushort)MarketCode.TooFast);
        LastReplyCode(_player, 3).Should().Be((ushort)MarketCode.TooFast, "the three share one pace");

        _time.Advance(TimeSpan.FromSeconds(1));
        await _market.OwnAsync(_player, 4, 0);
        LastReplyCode(_player, 4).Should().Be((ushort)MarketCode.Done);
    }

    [Fact]
    public async Task TheSearchCount_OfTheMinute_HoldsInMemory_WhateverTheSharedCacheDoes()
    {
        await MarketSceneAsync();
        _market = new MarketService(Options.Create(new GameOptions { Market = { Enabled = true, AttemptWaitMilliseconds = 0, SearchesPerMinute = 2 } }), _itemManager,
            _world, _time, new MarketIndex(_itemManager, _time), NullLogger<MarketService>.Instance);
        using var buyer = await BuyerAsync();
        var now = _time.GetUtcNow().UtcDateTime;

        for (uint i = 1; i <= 3; i++)
        {
            await _market.SearchAsync(buyer, new MarketSearch { Request = i }, now);
            _time.Advance(TimeSpan.FromSeconds(3));
        }

        LastReplyCode(buyer, 2).Should().NotBe((ushort)MarketCode.TooFast);
        LastReplyCode(buyer, 3).Should().Be((ushort)MarketCode.TooFast);
    }

    [Fact]
    public async Task TwoRequestsInFlight_EachKeepItsOwnCode()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000_000);

        await Task.WhenAll(
            _market.ActAsync(buyer, Buy(1, listing.Number, 1_000_000)),
            _market.ActAsync(buyer, new MarketAct { Request = 2, Kind = (byte)MarketActKind.Sell, Cell = 9999, Price = 1_000 }));

        LastReplyCode(buyer, 1).Should().Be((ushort)MarketCode.Bought);
        LastReplyCode(buyer, 2).Should().NotBe((ushort)MarketCode.Bought);
    }

    [Fact]
    public async Task AGonePlayer_IsRefusedFirst()
    {
        await MarketSceneAsync();
        using var gone = await BuyerAsync();
        gone.Dispose(); // the shared reason of a disposed player is not Gone: the market asks IsGone first
        _market.WhyNot(gone).Should().Be(Pallasite.Game.Texts.Market.Window);
    }

    [Fact]
    public async Task TheSellerName_IsShownOnlyToHisKingdom_OthersReadTheKingdom()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000_000);
        var seller = _player.Empire;
        var now = _time.GetUtcNow().UtcDateTime;

        buyer.Empire = seller;
        await _market.SearchAsync(buyer, new MarketSearch { Request = 1 }, now);
        SentTo<MarketPage>(buyer).Last().Entries.Single().Seller.Should().Be(_player.Name);

        _time.Advance(TimeSpan.FromSeconds(3));
        buyer.Empire = seller == EEmpire.SHINSOO ? EEmpire.CHUNJO : EEmpire.SHINSOO;
        await _market.SearchAsync(buyer, new MarketSearch { Request = 2 }, now);
        SentTo<MarketPage>(buyer).Last().Entries.Single().Seller.Should().Be(seller.ToString());
        listing.Number.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task OneSearch_Over20000Listings_IsFast_AndBounded()
    {
        await MarketSceneAsync();
        var now = _time.GetUtcNow().UtcDateTime;
        var rows = Enumerable.Range(0, 20_000).Select(i => new MarketListing
        {
            Number = (uint)(i + 1), ItemId = Guid.NewGuid(), Vnum = MARKET_OK, Count = 1, Price = 1_000 + (i * 7 % 5_000), SellerAccountId = Guid.NewGuid(),
            SellerPlayerId = 1, SellerName = "A", VisibleAt = now, EndsAt = now.AddDays(1), CreatedAt = now,
        }).ToList();
        var repo = Substitute.For<IMarketRepository>();
        repo.UsualPricesAsync(Arg.Any<IReadOnlyCollection<uint>>(), Arg.Any<int>()).Returns(new Dictionary<uint, long>());
        var index = new MarketIndex(_itemManager, _time);
        var copy = await index.BuildAsync(rows, repo);
        var filter = new MarketFilter(255, 255, 255, 0, 255, 0, uint.MaxValue, "");
        MarketIndex.Search(copy, filter, Guid.NewGuid(), now, null); // warm

        var watch = Stopwatch.StartNew();
        const int Rounds = 20;
        IReadOnlyList<MarketListing> found = [];
        for (var i = 0; i < Rounds; i++) found = MarketIndex.Search(copy, filter, Guid.NewGuid(), now, null);
        var each = watch.Elapsed.TotalMilliseconds / Rounds;
        Console.WriteLine($"MARKET-SEARCH 20000 listings: {each:F2} ms each ({(Debugger.IsAttached ? "attached" : "no debugger")}, {(IsDebugBuild ? "Debug" : "Release")})");

        found.Should().HaveCount(MarketIndex.MaxResults);
        found.Select(x => x.Price).Should().BeInAscendingOrder();
        each.Should().BeLessThan(IsDebugBuild ? 200 : 50);
        MarketIndex.MaxIndexed.Should().Be(20_000);
    }

    [Fact]
    public async Task TheSearch_NeverRunsOnTheCallersThread_AndAPlayerWhoLeftMeanwhileGetsNothing()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        await ListedAsync(1_000_000);
        var caller = 0;
        Task search = Task.CompletedTask;
        var ranOn = new List<int>();
        using var called = new ManualResetEventSlim();
        using var over = new ManualResetEventSlim();
        using var inSearch = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        MarketIndex.SearchProbe = () =>
        {
            ranOn.Add(Environment.CurrentManagedThreadId);
            inSearch.Set();
            go.Wait(TimeSpan.FromSeconds(10));
        };
        try
        {
            // the caller is a thread of its own that stays held until the end, as the tick is: a thread that the pool could take back after an await would
            // prove nothing
            var now = _time.GetUtcNow().UtcDateTime;
            var thread = new Thread(() =>
            {
                caller = Environment.CurrentManagedThreadId;
                search = _market.SearchAsync(buyer, new MarketSearch { Request = 1 }, now);
                called.Set();
                over.Wait(TimeSpan.FromSeconds(30));
            }) { IsBackground = true };
            thread.Start();
            called.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            await Task.Run(() => inSearch.Wait(TimeSpan.FromSeconds(10)), TestContext.Current.CancellationToken);
            buyer.Dispose(); // leaves while the search runs
            go.Set();
            await search; // nothing breaks
            over.Set();
            thread.Join();

            ranOn.Should().ContainSingle().Which.Should().NotBe(caller);
            SentTo<MarketPage>(buyer).Should().BeEmpty();
            SentTo<MarketReply>(buyer).Should().BeEmpty();
        }
        finally
        {
            MarketIndex.SearchProbe = null;
            go.Set();
            over.Set();
        }
    }

    [Fact]
    public async Task TheSanctionsCall_NeverRunsOnTheCallersThread()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        await ListedAsync(1_000_000);
        var caller = 0;
        Task search = Task.CompletedTask;
        var ranOn = new List<int>();
        using var called = new ManualResetEventSlim();
        using var over = new ManualResetEventSlim();
        using var inSearch = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        MarketService.SanctionsProbe = () =>
        {
            ranOn.Add(Environment.CurrentManagedThreadId);
            inSearch.Set();
            go.Wait(TimeSpan.FromSeconds(10));
        };
        try
        {
            // the caller is a thread of its own that stays held until the end, as the tick is: a thread that the pool could take back after an await would
            // prove nothing
            var now = _time.GetUtcNow().UtcDateTime;
            var thread = new Thread(() =>
            {
                caller = Environment.CurrentManagedThreadId;
                search = _market.SearchAsync(buyer, new MarketSearch { Request = 1 }, now);
                called.Set();
                over.Wait(TimeSpan.FromSeconds(30));
            }) { IsBackground = true };
            thread.Start();
            called.Wait(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            await Task.Run(() => inSearch.Wait(TimeSpan.FromSeconds(10)), TestContext.Current.CancellationToken);
            go.Set();
            await search; // nothing breaks
            over.Set();
            thread.Join();

            ranOn.Should().ContainSingle().Which.Should().NotBe(caller);
        }
        finally
        {
            MarketService.SanctionsProbe = null;
            go.Set();
            over.Set();
        }
    }

    [Fact]
    public async Task TheLightRebuild_KeepsTheKnownRows_ReadsOnlyTheNewOnes_DropsTheGoneOnes_AndTheSearchStillJudgesByItsOwnClock()
    {
        await MarketSceneAsync();
        var now = _time.GetUtcNow().UtcDateTime;
        MarketListing Make(uint n, DateTime visible, DateTime ends) => new()
        {
            Number = n, ItemId = Guid.NewGuid(), Vnum = MARKET_OK, Count = 1, Price = 1_000 * n, SellerAccountId = Guid.NewGuid(), SellerPlayerId = 1,
            SellerName = "A", VisibleAt = visible, EndsAt = ends, CreatedAt = now,
        };
        var first = new[] { Make(1, now, now.AddDays(1)), Make(2, now, now.AddDays(1)), Make(3, now, now.AddMinutes(1)) };
        var fourth = Make(4, now.AddSeconds(30), now.AddDays(1)); // becomes visible between two rebuilds
        var repo = Substitute.For<IMarketRepository>();
        repo.UsualPricesAsync(Arg.Any<IReadOnlyCollection<uint>>(), Arg.Any<int>()).Returns(new Dictionary<uint, long>());
        var numbers = new List<uint> { 3, 2, 1 };
        repo.OnSaleNumbersAsync(Arg.Any<int>(), Arg.Any<ICollection<uint>>()).Returns(call =>
        {
            foreach (var n in numbers) call.ArgAt<ICollection<uint>>(1).Add(n);
            return Task.CompletedTask;
        });
        repo.OnSaleByNumberAsync(Arg.Any<IReadOnlyCollection<uint>>()).Returns(call => Task.FromResult<IReadOnlyList<MarketListing>>([.. new[] { fourth }.Where(x => call.Arg<IReadOnlyCollection<uint>>().Contains(x.Number))]));
        var index = new MarketIndex(_itemManager, _time);
        var copy = await index.BuildAsync(first, repo);
        var filter = new MarketFilter(255, 255, 255, 0, 255, 0, uint.MaxValue, "");
        MarketIndex.Search(copy, filter, Guid.NewGuid(), now, null).Select(x => x.Number).Should().BeEquivalentTo([1u, 2u, 3u]);

        (await index.LightAsync(copy, repo)).Should().BeSameAs(copy, "nothing came and nothing went");

        numbers = [4, 3, 2]; // 1 was sold, 4 is new
        var light = await index.LightAsync(copy, repo);
        light.Rows.Select(x => x.Row.Number).Should().Equal(4u, 3u, 2u);
        light.Rows[1].Row.Should().BeSameAs(copy.Rows[2].Row, "a known row is kept, not read again");
        light.Rows[2].Row.Should().BeSameAs(copy.Rows[1].Row);
        await repo.Received(1).OnSaleByNumberAsync(Arg.Is<IReadOnlyCollection<uint>>(x => x.Count == 1 && x.Contains(4u)));

        // both sides of the moment a listing becomes visible, and of the moment one ends: the clock is the search's
        MarketIndex.Search(light, filter, Guid.NewGuid(), now.AddSeconds(29), null).Select(x => x.Number).Should().BeEquivalentTo([2u, 3u]);
        MarketIndex.Search(light, filter, Guid.NewGuid(), now.AddSeconds(30), null).Select(x => x.Number).Should().BeEquivalentTo([2u, 3u, 4u]);
        MarketIndex.Search(light, filter, Guid.NewGuid(), now.AddSeconds(59), null).Select(x => x.Number).Should().Contain(3u);
        MarketIndex.Search(light, filter, Guid.NewGuid(), now.AddSeconds(60), null).Select(x => x.Number).Should().NotContain(3u);
    }

    [Fact]
    public async Task OnlyNumberZero_AnUnknownKind_AndASubtypeWithoutAType_AreCounted_AnHonestSellerIsNot()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000_000);
        var now = _time.GetUtcNow().UtcDateTime;
        var before = _market.InvalidCounted;

        await _market.QuoteAsync(_player, 1, listing.Number); // the seller quotes his own listing at once
        await _market.ActAsync(_player, new MarketAct { Request = 2, Kind = (byte)MarketActKind.Withdraw, Number = listing.Number });
        await _market.ActAsync(buyer, Buy(3, 4_000_000_000, 1_000)); // a big number is only a listing that is not there
        _market.InvalidCounted.Should().Be(before, "an honest click is not counted");

        await _market.QuoteAsync(buyer, 4, 0);
        await _market.ActAsync(buyer, Buy(5, 0, 1_000));
        await _market.ActAsync(buyer, new MarketAct { Request = 6, Kind = (byte)MarketActKind.Withdraw, Number = 0 });
        await _market.ActAsync(buyer, new MarketAct { Request = 7, Kind = 99 });
        await _market.SearchAsync(buyer, new MarketSearch { Request = 8, ItemType = 255, ItemSubtype = 3 }, now);
        _market.InvalidCounted.Should().Be(before + 5);
    }

    [Fact]
    public async Task ABusyServer_DoesNotCostASearch()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var now = _time.GetUtcNow().UtcDateTime;
        var held = new List<Task<bool>>();
        for (var i = 0; i < 3; i++) held.Add(SearchPlace.WaitAsync(TimeSpan.Zero, TestContext.Current.CancellationToken)); // every place is taken
        await Task.WhenAll(held);
        try
        {
            await _market.SearchAsync(buyer, new MarketSearch { Request = 1 }, now);
            LastReplyCode(buyer, 1).Should().Be((ushort)MarketCode.TooFast);
        }
        finally
        {
            foreach (var _ in held) SearchPlace.Release();
        }

        await _market.SearchAsync(buyer, new MarketSearch { Request = 2 }, now); // no wait was spent by the refused one
        LastReplyCode(buyer, 2).Should().NotBe((ushort)MarketCode.TooFast);
    }

    [Fact]
    public async Task TheCopy_IsRebuiltInTheBackground_NotMoreOftenThanEvery10Seconds_AndASellerSeesHisNewListingInHisOwnList()
    {
        await MarketSceneAsync();
        var index = new MarketIndex(_itemManager, _time);
        _market = new MarketService(Options.Create(new GameOptions { Market = { Enabled = true, AttemptWaitMilliseconds = 0 } }), _itemManager, _world, _time, index,
            NullLogger<MarketService>.Instance);
        using var buyer = await BuyerAsync();
        var now = _time.GetUtcNow().UtcDateTime;
        await _market.SearchAsync(buyer, new MarketSearch { Request = 1 }, now); // the first copy is waited for
        SentTo<MarketPage>(buyer).Last().Entries.Should().BeEmpty();

        var listing = await ListedAsync(1_000_000); // 61 s later, and the index was told of the change
        await _market.OwnAsync(_player, 9, 0);
        SentTo<MarketPage>(_player).Last().Entries.Should().ContainSingle("the seller reads his own list from the database at once");

        now = _time.GetUtcNow().UtcDateTime;
        await _market.SearchAsync(buyer, new MarketSearch { Request = 2 }, now);
        SentTo<MarketPage>(buyer).Last().Entries.Should().BeEmpty("the older copy is served at once; the rebuild runs behind");
        if (index.Building is { } building) await building;

        _time.Advance(TimeSpan.FromSeconds(3));
        await _market.SearchAsync(buyer, new MarketSearch { Request = 3 }, _time.GetUtcNow().UtcDateTime);
        SentTo<MarketPage>(buyer).Last().Entries.Should().ContainSingle().Which.Number.Should().Be(listing.Number);

        var started = index.Building;
        index.Changed();
        _time.Advance(TimeSpan.FromSeconds(3));
        await _market.SearchAsync(buyer, new MarketSearch { Request = 4 }, _time.GetUtcNow().UtcDateTime);
        index.Building.Should().Be(started, "no rebuild within 10 seconds of the last one, whatever changed");
    }

    [Fact]
    public async Task ASanctionsService_ThatHangs_DoesNotHoldAPlace()
    {
        await MarketSceneAsync();
        _market = new MarketService(Options.Create(new GameOptions { Market = { Enabled = true, AttemptWaitMilliseconds = 0, SanctionWaitSeconds = 1 } }), _itemManager,
            _world, _time, new MarketIndex(_itemManager, _time), NullLogger<MarketService>.Instance);
        using var buyer = await BuyerAsync();
        await ListedAsync(1_000_000);
        _sanctions.BlockedAmongAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new TaskCompletionSource<IReadOnlyList<Guid>>().Task); // never answers
        var free = SearchPlace.CurrentCount;
        var most = free;

        var search = _market.SearchAsync(buyer, new MarketSearch { Request = 1 }, _time.GetUtcNow().UtcDateTime);
        while (!search.IsCompleted)
        {
            most = Math.Min(most, SearchPlace.CurrentCount);
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        await search;
        most.Should().Be(free, "no place was taken while the sanctions were waited for");
        LastReplyCode(buyer, 1).Should().Be((ushort)MarketCode.Failed);
    }

    [Fact]
    public async Task TheQuote_AsksTheSanctions_ForAnEndedListingToo()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000_000);
        _time.Advance(TimeSpan.FromDays(3)); // ended
        _sanctions.ClearReceivedCalls();

        await _market.QuoteAsync(buyer, 1, listing.Number);

        SentTo<MarketQuoteResult>(buyer).Single().Open.Should().Be(0);
        await _sanctions.Received(1).BlockedAmongAsync(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ARequestWhoseWorkThrows_GetsOneFailedReply_NotSilence()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync();
        var listing = await ListedAsync(1_000_000);
        _itemManager.GetItem(MARKET_OK).Returns(_ => throw new InvalidOperationException("boom"));
        var handlers = new Pallasite.Game.PacketHandlers.Game.MarketHandlers(_market, _time);

        await handlers.ExecuteAsync(new GamePacketContext<MarketQuote>(new MarketQuote { Request = 7, Number = listing.Number }, buyer.Connection), TestContext.Current.CancellationToken);

        SentTo<MarketReply>(buyer).Should().ContainSingle(x => x.Request == 7).Which.Code.Should().Be((ushort)MarketCode.Failed);
    }

    private SemaphoreSlim SearchPlace => (SemaphoreSlim)typeof(MarketService).GetField("_searching", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(_market)!;

    private static bool IsDebugBuild =>
#if DEBUG
        true;
#else
        false;
#endif
}

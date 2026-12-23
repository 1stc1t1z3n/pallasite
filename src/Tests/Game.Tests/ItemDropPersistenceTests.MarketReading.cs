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
        repo.UsualPriceAsync(Arg.Any<uint>(), Arg.Any<int>()).Returns((long?)null);
        var index = new MarketIndex(_itemManager, _time);
        var copy = await index.BuildAsync(rows, repo);
        var filter = new MarketFilter(255, 255, 255, 0, 255, 0, uint.MaxValue, "");
        MarketIndex.Search(copy, filter, Guid.NewGuid(), now, null, out _); // warm

        var watch = Stopwatch.StartNew();
        const int Rounds = 20;
        IReadOnlyList<MarketListing> found = [];
        for (var i = 0; i < Rounds; i++) found = MarketIndex.Search(copy, filter, Guid.NewGuid(), now, null, out _);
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
        var caller = Environment.CurrentManagedThreadId;
        var ranOn = new List<int>();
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
            var search = _market.SearchAsync(buyer, new MarketSearch { Request = 1 }, _time.GetUtcNow().UtcDateTime);
            await Task.Run(() => inSearch.Wait(TimeSpan.FromSeconds(10)), TestContext.Current.CancellationToken);
            buyer.Dispose(); // leaves while the search runs
            go.Set();
            await search; // nothing breaks

            ranOn.Should().ContainSingle().Which.Should().NotBe(caller);
            SentTo<MarketPage>(buyer).Should().BeEmpty();
            SentTo<MarketReply>(buyer).Should().BeEmpty();
        }
        finally
        {
            MarketIndex.SearchProbe = null;
            go.Set();
        }
    }

    [Fact]
    public async Task TheIndex_KnowsANumberThatWasNeverIssued_OnlyOnceItIsLoaded()
    {
        await MarketSceneAsync();
        var index = new MarketIndex(_itemManager, _time);
        _market = new MarketService(Options.Create(new GameOptions { Market = { Enabled = true, AttemptWaitMilliseconds = 0 } }), _itemManager, _world, _time, index,
            NullLogger<MarketService>.Instance);
        using var buyer = await BuyerAsync();
        await ListedAsync(1_000_000);
        var now = _time.GetUtcNow().UtcDateTime;
        index.NeverIssued(5_000_000).Should().BeFalse("nothing is known before the copy is loaded");
        await _market.SearchAsync(buyer, new MarketSearch { Request = 1 }, now); // the copy is loaded: the highest number is known

        index.NeverIssued(0).Should().BeTrue();
        index.NeverIssued(5_000_000).Should().BeTrue();
        index.NeverIssued((await ListingsAsync()).Single().Number).Should().BeFalse();
    }

    private static bool IsDebugBuild =>
#if DEBUG
        true;
#else
        false;
#endif
}

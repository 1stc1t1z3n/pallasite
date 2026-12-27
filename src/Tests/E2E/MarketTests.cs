using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Market;
using Pallasite.Game.Persistence;
using Xunit;

namespace E2E;

/// <summary>
/// The market through the real server (the Single host, on 127.0.0.1, with the market on): one listing, one purchase, one collection, by
/// the chat commands of two bots. The sanctions service of the host is the one of the process, taken from the scope of the purchase.
/// </summary>
public sealed class MarketTests
{
    [Fact]
    public async Task OneListing_OnePurchase_OneCollectionAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            GameSettings = o =>
            {
                o.Market.Enabled = true;
                o.Market.MinLevel = 1;
                o.Market.HiddenSeconds = 0;
                o.Market.AttemptWaitMilliseconds = 0;
                o.Market.PurchaseWaitSeconds = 0;
                o.Market.CollectWaitSeconds = 0;
            },
        };
        await server.InitializeAsync();
        var (seller, _) = await server.EnterGameAsync("vendedor", "Vendedor", ct);
        await using var _s = seller;
        var (buyer, _) = await server.EnterGameAsync("comprador", "Comprador", ct);
        await using var _b = buyer;
        var sellerEntity = server.Player("Vendedor");
        var buyerEntity = server.Player("Comprador");
        await server.OnTheTickAsync(() =>
        {
            sellerEntity.Player.Gold = 100_000;
            buyerEntity.Player.Gold = 1_000_000;
        });
        var sword = await server.GiveItemAsync(sellerEntity, TestServer.Sword);

        await seller.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = $"/market_sell {sword.Position} 100000 1" }, ct);
        var number = await WaitForListingAsync(server, ct);

        await buyer.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = $"/market_buy {number} 100000" }, ct);
        await TestServer.WaitUntilAsync(async () =>
        {
            using var scope = server.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<GameDbContext>().MarketSales.CountAsync(ct) == 1;
        }, "the sale is written", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(buyerEntity.Player.Gold == 900_000), "the buyer paid", ct);

        await server.OnTheTickAsync(() => buyerEntity.Inventory.Items.Should().Contain(x => x.ItemId == TestServer.Sword, "the item is in the buyer's bag, not in the seller's"));
        await server.OnTheTickAsync(() => sellerEntity.Inventory.Items.Should().NotContain(x => x.ItemId == TestServer.Sword));

        var before = sellerEntity.Player.Gold;
        await seller.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = "/market_collect" }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(sellerEntity.Player.Gold > before), "the seller collected the yang", ct);
        sellerEntity.Player.Gold.Should().Be(before + 100_000 - 4_000, "the price less the 4 % fee of the sale");
    }

    private static TestServer MarketServer() => new()
    {
        GameSettings = o =>
        {
            o.Market.Enabled = true;
            o.Market.MinLevel = 1;
            o.Market.HiddenSeconds = 0;
            o.Market.AttemptWaitMilliseconds = 0;
            o.Market.PurchaseWaitSeconds = 0;
            o.Market.CollectWaitSeconds = 0;
            o.Market.SearchWaitSeconds = 0;
            o.Market.SearchesPerMinute = 1000;
            o.Market.SearchesPerHour = 100_000;
        },
    };

    /// <summary>The window's packets: open, sell, search, quote, buy, collect, and the own lists; each request has its one reply</summary>
    [Fact]
    public async Task ThePackets_Open_Sell_Search_Quote_Buy_CollectAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = MarketServer();
        await server.InitializeAsync();
        var (seller, _) = await server.EnterGameAsync("vendedor2", "Vendedor2", ct);
        await using var _s = seller;
        var (buyer, _) = await server.EnterGameAsync("comprador2", "Comprador2", ct);
        await using var _b = buyer;
        var sellerEntity = server.Player("Vendedor2");
        var buyerEntity = server.Player("Comprador2");
        await server.OnTheTickAsync(() =>
        {
            sellerEntity.Player.Gold = 100_000;
            buyerEntity.Player.Gold = 1_000_000;
        });
        var sword = await server.GiveItemAsync(sellerEntity, TestServer.Sword);

        (await buyer.MarketOpenAsync(ct)).Enabled.Should().Be(1);
        var listed = await seller.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.Sell, Cell = (ushort)sword.Position, Price = 100_000, Days = 1 }, ct);
        listed.Code.Should().Be((ushort)MarketCode.Listed);

        var page = await buyer.MarketSearchAsync(new MarketSearch(), ct);
        var entry = page.Entries.Should().ContainSingle().Which;
        entry.Price.Should().Be(100_000);
        var quote = await buyer.MarketQuoteAsync(entry.Number, ct);
        quote.Price.Should().Be(100_000);
        quote.Open.Should().Be(1);

        var bought = await buyer.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.Buy, Number = entry.Number, Price = 100_000 }, ct);
        bought.Code.Should().Be((ushort)MarketCode.Bought);
        await server.OnTheTickAsync(() => buyerEntity.Inventory.Items.Should().Contain(x => x.ItemId == TestServer.Sword));

        (await seller.MarketOwnAsync(0, ct)).Entries.Should().BeEmpty("the listing is sold");
        var yang = await seller.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.CollectYang }, ct);
        yang.Code.Should().Be((ushort)MarketCode.CollectedYang);
        sellerEntity.Player.Gold.Should().Be(100_000 - 1_000 + 100_000 - 4_000, "the listing fee goes at the listing, the sale fee at the sale");
    }

    /// <summary>A buyer whose bag is full finds the item in the box; it waits there until there is room</summary>
    [Fact]
    public async Task ABuyerWithAFullBag_FindsTheItemInTheBox_AndCollectsItWhenThereIsRoomAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = MarketServer();
        await server.InitializeAsync();
        var (seller, _) = await server.EnterGameAsync("vendedor3", "Vendedor3", ct);
        await using var _s = seller;
        var (buyer, _) = await server.EnterGameAsync("comprador3", "Comprador3", ct);
        await using var _b = buyer;
        var sellerEntity = server.Player("Vendedor3");
        var buyerEntity = server.Player("Comprador3");
        await server.OnTheTickAsync(() =>
        {
            sellerEntity.Player.Gold = 100_000;
            buyerEntity.Player.Gold = 1_000_000;
        });
        var sword = await server.GiveItemAsync(sellerEntity, TestServer.Sword);
        var filler = new List<Pallasite.API.Core.Models.ItemInstance>();
        while (true)
        {
            try
            {
                filler.Add(await server.GiveItemAsync(buyerEntity, TestServer.Sword));
            }
            catch (InvalidOperationException)
            {
                break; // no place left for another one
            }
        }

        var listed = await seller.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.Sell, Cell = (ushort)sword.Position, Price = 100_000, Days = 1 }, ct);
        listed.Code.Should().Be((ushort)MarketCode.Listed);
        var number = (await buyer.MarketSearchAsync(new MarketSearch(), ct)).Entries.Single().Number;

        var bought = await buyer.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.Buy, Number = number, Price = 100_000 }, ct);
        bought.Code.Should().Be((ushort)MarketCode.BoughtToBox);

        (await buyer.MarketOwnAsync(1, ct)).Entries.Should().ContainSingle("the item waits in the box");
        (await buyer.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.CollectItems }, ct)).Code.Should().Be((ushort)MarketCode.NoSpace);

        await server.OnTheTickAsync(() => buyerEntity.RemoveItem(filler[0])); // room for one
        var collected = await buyer.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.CollectItems }, ct);
        collected.Code.Should().Be((ushort)MarketCode.CollectedItems);
        (await buyer.MarketOwnAsync(1, ct)).Entries.Should().BeEmpty();
    }

    /// <summary>Four buyers send the purchase of one listing together: one gets it, the three others are told that it is gone, and only one is charged</summary>
    [Fact]
    public async Task SeveralBuyersForOneListing_OneGetsIt_AndOnlyOneIsChargedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = MarketServer();
        await server.InitializeAsync();
        var (seller, _) = await server.EnterGameAsync("vendedor4", "Vendedor4", ct);
        await using var _s = seller;
        var sellerEntity = server.Player("Vendedor4");
        await server.OnTheTickAsync(() => sellerEntity.Player.Gold = 100_000);
        var sword = await server.GiveItemAsync(sellerEntity, TestServer.Sword);
        var buyers = new List<(Pallasite.HeadlessClient.HeadlessClient Bot, Pallasite.API.Game.World.IPlayerEntity Entity)>();
        for (var i = 0; i < 4; i++)
        {
            var (bot, _) = await server.EnterGameAsync($"comprador4{i}", $"Comprador4{i}", ct);
            var entity = server.Player($"Comprador4{i}");
            await server.OnTheTickAsync(() => entity.Player.Gold = 1_000_000);
            buyers.Add((bot, entity));
        }

        try
        {
            (await seller.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.Sell, Cell = (ushort)sword.Position, Price = 100_000, Days = 1 }, ct))
                .Code.Should().Be((ushort)MarketCode.Listed);
            var number = (await buyers[0].Bot.MarketSearchAsync(new MarketSearch(), ct)).Entries.Single().Number;

            var replies = await Task.WhenAll(buyers.Select(b =>
                b.Bot.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.Buy, Number = number, Price = 100_000 }, ct)));

            replies.Count(r => r.Code == (ushort)MarketCode.Bought).Should().Be(1, "only one of them gets the listing");
            replies.Where(r => r.Code != (ushort)MarketCode.Bought).Should().OnlyContain(r => r.Code == (ushort)MarketCode.NotOnSale || r.Code == (ushort)MarketCode.TooLate, "the others are told that it is gone or that they were too late");
            await server.OnTheTickAsync(() => buyers.Count(b => b.Entity.Inventory.Items.Any(x => x.ItemId == TestServer.Sword)).Should().Be(1, "the item is in one bag only"));
            buyers.Sum(b => (long)b.Entity.Player.Gold).Should().Be(4 * 1_000_000 - 100_000, "one price was paid, by one buyer");
            await TestServer.WaitUntilAsync(async () =>
            {
                using var scope = server.Services.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
                return await db.MarketSales.CountAsync(ct) == 1 && !await db.MarketListings.AnyAsync(ct);
            }, "one sale is written and the listing is gone", ct);
        }
        finally
        {
            foreach (var (bot, _) in buyers) await bot.DisposeAsync();
        }
    }

    /// <summary>Purchases and searches while the copy of the search is rebuilt after a sale: every purchase is whole, and the rebuilt copy no longer shows what was sold</summary>
    [Fact]
    public async Task PurchasesWhileTheCopyIsRebuilt_AreWhole_AndTheNewCopyHasNoSoldListingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = MarketServer();
        await server.InitializeAsync();
        var (seller, _) = await server.EnterGameAsync("vendedor5", "Vendedor5", ct);
        await using var _s = seller;
        var (buyer, _) = await server.EnterGameAsync("comprador5", "Comprador5", ct);
        await using var _b = buyer;
        var sellerEntity = server.Player("Vendedor5");
        var buyerEntity = server.Player("Comprador5");
        await server.OnTheTickAsync(() =>
        {
            sellerEntity.Player.Gold = 100_000;
            buyerEntity.Player.Gold = 1_000_000;
        });
        for (var i = 0; i < 3; i++)
        {
            var sword = await server.GiveItemAsync(sellerEntity, TestServer.Sword);
            (await seller.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.Sell, Cell = (ushort)sword.Position, Price = 100_000, Days = 1 }, ct))
                .Code.Should().Be((ushort)MarketCode.Listed);
        }

        var first = (await buyer.MarketSearchAsync(new MarketSearch(), ct)).Entries.Select(x => x.Number).ToList();
        first.Should().HaveCount(3);

        var sold = new HashSet<uint>();
        var bought = await buyer.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.Buy, Number = first[0], Price = 100_000 }, ct);
        bought.Code.Should().Be((ushort)MarketCode.Bought);
        sold.Add(first[0]);

        // the copy is rebuilt in the background some seconds after the sale: search and buy all along until a search no longer lists the sold one
        var pages = 0;
        var rebuilt = false;
        for (var attempt = 0; attempt < 28 && !rebuilt; attempt++) // up to 30 s: a rebuild comes at least 10 s after the one before
        {
            await Task.Delay(1100, ct); // one search a second for an account at most
            MarketPage page;
            try
            {
                page = await buyer.MarketSearchAsync(new MarketSearch(), ct);
            }
            catch (TimeoutException)
            {
                var said = new List<ushort>();
                while (buyer.TryTake<MarketReply>(null, out var r)) said.Add(r.Code);
                throw new InvalidOperationException($"the search had no page after {pages} pages; replies left: {string.Join(',', said)}");
            }

            pages++;
            page.Entries.Select(x => x.Number).Should().OnlyContain(n => first.Contains(n), "nothing appears that was never listed");
            if (sold.Count == 1 && page.Entries.Length > 0)
            {
                var other = page.Entries.First(x => x.Number != first[0]).Number;
                var again = await buyer.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.Buy, Number = other, Price = 100_000 }, ct);
                again.Code.Should().Be((ushort)MarketCode.Bought);
                sold.Add(other);
            }

            rebuilt = page.Entries.All(x => !sold.Contains(x.Number));
        }

        rebuilt.Should().BeTrue("the rebuilt copy no longer lists the sold ones");

        var gone = await buyer.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.Buy, Number = first[0], Price = 100_000 }, ct);
        gone.Code.Should().Be((ushort)MarketCode.NotOnSale);
        await server.OnTheTickAsync(() => buyerEntity.Inventory.Items.Count(x => x.ItemId == TestServer.Sword).Should().Be(sold.Count));
        buyerEntity.Player.Gold.Should().Be((uint)(1_000_000 - 100_000 * sold.Count));
        using var scope = server.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<GameDbContext>().MarketSales.CountAsync(ct)).Should().Be(sold.Count);
        pages.Should().BeGreaterThan(0);
    }

    /// <summary>The server stops while a purchase is going on: whatever the moment, the listing is either sold with its yang kept or still there, never both and never neither</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(40)]
    public async Task AServerThatStopsInTheMiddleOfAPurchase_DoublesNothing_AndLosesNothingAsync(int msBeforeTheStop)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = MarketServer();
        await server.InitializeAsync();
        var (seller, _) = await server.EnterGameAsync("vendedor6", "Vendedor6", ct);
        await using var _s = seller;
        var (buyer, _) = await server.EnterGameAsync("comprador6", "Comprador6", ct);
        await using var _b = buyer;
        var sellerEntity = server.Player("Vendedor6");
        var buyerEntity = server.Player("Comprador6");
        await server.OnTheTickAsync(() =>
        {
            sellerEntity.Player.Gold = 100_000;
            buyerEntity.Player.Gold = 1_000_000;
        });
        var sword = await server.GiveItemAsync(sellerEntity, TestServer.Sword);
        (await seller.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.Sell, Cell = (ushort)sword.Position, Price = 100_000, Days = 1 }, ct))
            .Code.Should().Be((ushort)MarketCode.Listed);
        var number = (await buyer.MarketSearchAsync(new MarketSearch(), ct)).Entries.Single().Number;

        // the request is sent and not waited for: the stop comes at a moment of its own
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var buy = buyer.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.Buy, Number = number, Price = 100_000 }, cts.Token);
        if (msBeforeTheStop > 0) await Task.Delay(msBeforeTheStop, ct);
        await server.StopHostAsync();
        await cts.CancelAsync();
        try
        {
            await buy;
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or InvalidOperationException or TimeoutException)
        {
            // the connection went with the server: the answer may never come
        }

        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var sales = await db.MarketSales.AsNoTracking().ToListAsync(ct);
        var listings = await db.MarketListings.AsNoTracking().ToListAsync(ct);
        var balances = await db.MarketBalances.AsNoTracking().SumAsync(x => x.Yang, ct);
        var buyerGold = await db.Players.AsNoTracking().Where(x => x.Name == "Comprador6").Select(x => (long)x.Gold).SingleAsync(ct);

        (sales.Count + listings.Count).Should().Be(1, "the listing is sold or still there, not both and not neither");
        if (sales.Count == 1)
        {
            buyerGold.Should().Be(900_000, "a sale is paid once");
            balances.Should().Be(96_000, "the seller's yang is kept in the box: the price less the 4 % fee");
        }
        else
        {
            buyerGold.Should().Be(1_000_000, "nothing was paid for a listing that is still there");
            balances.Should().Be(0);
        }
    }

    private static async Task<uint> WaitForListingAsync(TestServer server, CancellationToken ct)
    {
        uint number = 0;
        await TestServer.WaitUntilAsync(async () =>
        {
            using var scope = server.Services.CreateScope();
            number = await scope.ServiceProvider.GetRequiredService<GameDbContext>().MarketListings.Select(x => x.Number).FirstOrDefaultAsync(ct);
            return number != 0;
        }, "the listing is written", ct);
        return number;
    }
}

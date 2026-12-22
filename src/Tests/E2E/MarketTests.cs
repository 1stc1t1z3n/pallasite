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

        buyerEntity.Inventory.Items.Should().Contain(x => x.ItemId == TestServer.Sword, "the item is in the buyer's bag, not in the seller's");
        sellerEntity.Inventory.Items.Should().NotContain(x => x.ItemId == TestServer.Sword);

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
        buyerEntity.Inventory.Items.Should().Contain(x => x.ItemId == TestServer.Sword);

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

using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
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

using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Shop;
using Pallasite.Game;
using Pallasite.Game.World;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

public sealed class ShopTests(TestServer server) : IClassFixture<TestServer>
{
    private const uint Price = 500;

    /// <summary>
    /// Click the shop NPC, buy without gold (NotEnoughMoney, S2-17), then with gold: the sword is in the inventory
    /// and the price is gone. The bot reads the shop packets, whose subheader comes after the size.
    /// </summary>
    [Fact]
    public async Task OpenShopBuyWithoutAndWithGold_NotEnoughMoneyThenTheItemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("comprador", "Comprador", ct);
        await using var _ = bot;
        var player = server.Player("Comprador");
        await server.OnTheTickAsync(() => player.SetPoint(EPoint.GOLD, 0));

        // The seed has no NPC: a dog keeps the shop. The click event is this server's (its GameEventManager); the condition keeps it
        // to this test's player.
        var shop = new Shop(server.Services.GetRequiredService<IItemManager>(),
            server.Services.GetRequiredService<ILogger<ShopTests>>());
        shop.AddItem(TestServer.Sword, 1, Price);
        server.Services.GetRequiredService<GameEventManager>().RegisterNpcClickEvent("E2E shop", TestServer.WildDog, (p, vid) =>
        {
            shop.Open(p, vid);
            return Task.CompletedTask;
        }, p => p.Name == "Comprador");
        var keeper = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == keeper.Vid, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ClickNpc { Vid = keeper.Vid }, ct);
        var open = await bot.WaitForAsync<ShopOpen>(o => o.Vid == keeper.Vid, HeadlessClient.DefaultTimeout, ct);
        var offer = open.Items.Single(i => i.ItemId == TestServer.Sword);
        offer.Price.Should().Be(Price);

        await bot.SendAsync(new ShopBuy { Position = offer.Position, Count = 1 }, ct);
        await bot.WaitForAsync<ShopNotEnoughMoney>(null, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() => player.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.Sword));

        await server.OnTheTickAsync(() => player.SetPoint(EPoint.GOLD, Price + 100));
        await bot.SendAsync(new ShopBuy { Position = offer.Position, Count = 1 }, ct);
        await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout, ct);
        await bot.SyncAsync(ct);

        await server.OnTheTickAsync(() => player.Inventory.Items.Should().ContainSingle(i => i.ItemId == TestServer.Sword));
        player.GetPoint(EPoint.GOLD).Should().Be(100);
    }

    /// <summary>A sale whose price would take the seller to the yang limit is refused with a line, and the item stays</summary>
    [Fact]
    public async Task ASaleThatPassesTheYangLimit_IsRefused_AndTheItemStaysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("rico", "Rico", ct);
        await using var __ = bot;
        var player = server.Player("Rico");
        var key = await server.GiveItemAsync(player, TestServer.GoldKey, i => i.Count = 2); // it sells for yang
        var shop = new Shop(server.Services.GetRequiredService<IItemManager>(),
            server.Services.GetRequiredService<ILogger<ShopTests>>());
        shop.AddItem(TestServer.Sword, 1, Price);
        var keeper = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == keeper.Vid, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.GOLD, 1_999_999_900);
            shop.Open(player, keeper.Vid);
        });
        await bot.WaitForAsync<ShopOpen>(o => o.Vid == keeper.Vid, HeadlessClient.DefaultTimeout, ct);

        await server.OnTheTickAsync(() => _ = shop.SellAsync(player, (byte)key.Position));
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Shops.SellTooMuchYang.Format(player.Language),
            HeadlessClient.DefaultTimeout, ct);

        await server.OnTheTickAsync(() =>
        {
            key.Count.Should().Be(2);
            player.GetPoint(EPoint.GOLD).Should().Be(1_999_999_900);
        });
    }
}

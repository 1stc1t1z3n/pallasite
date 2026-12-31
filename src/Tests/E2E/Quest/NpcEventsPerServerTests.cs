using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Shop;
using Pallasite.Game;
using Pallasite.Game.World;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The shops' NPC events belong to their server: two servers of one process, each with its own shop on the same kind of person, each show only theirs</summary>
public sealed class NpcEventsPerServerTests
{
    private static async Task<ShopOpen> ClickAsync(TestServer server, string name, uint item, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        await using var _ = bot;
        var player = server.Player(name);
        var shop = new Shop(server.Services.GetRequiredService<Pallasite.API.IItemManager>(), server.Services.GetRequiredService<ILogger<NpcEventsPerServerTests>>());
        shop.AddItem(item, 1, 10);
        server.Services.GetRequiredService<GameEventManager>().RegisterNpcClickEvent("E2E shop " + name, TestServer.WildDog, (p, vid) =>
        {
            shop.Open(p, vid);
            return Task.CompletedTask;
        });
        var keeper = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == keeper.Vid, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ClickNpc { Vid = keeper.Vid }, ct);
        return await bot.WaitForAsync<ShopOpen>(o => o.Vid == keeper.Vid, HeadlessClient.DefaultTimeout, ct);
    }

    [Fact]
    public async Task TwoServersOfOneProcess_EachShowTheirOwnShop_AtTheSamePersonAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var one = new TestServer();
        await one.InitializeAsync();
        await using var two = new TestServer();
        await two.InitializeAsync();

        var first = await ClickAsync(one, "Loja1", TestServer.Sword, ct);
        var second = await ClickAsync(two, "Loja2", TestServer.Armour, ct);

        first.Items.Select(i => i.ItemId).Where(id => id != 0).Should().Equal([TestServer.Sword]);
        second.Items.Select(i => i.ItemId).Where(id => id != 0).Should().Equal([TestServer.Armour], "its own shop, not the other server's too");
    }
}

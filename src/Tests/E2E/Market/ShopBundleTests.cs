using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The bundle: a double-click has the client open its shop window (docs/design/economy/private-shops.md)</summary>
public sealed class ShopBundleTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static Task<ChatOutcoming> WindowAsync(HeadlessClient bot, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.COMMAND && m.Message == "OpenPrivateShop", Timeout, ct);

    private static Task<ChatOutcoming> ToldAsync(HeadlessClient bot, Text text, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == text.Format(Language.Pt), Timeout, ct);

    private static Task DoubleClickAsync(HeadlessClient bot, SetItem item, CancellationToken ct) =>
        bot.SendAsync(new ItemUse { Window = item.Window, Position = item.Position }, ct);

    [Fact]
    public async Task TheBundle_OpensTheWindow_AndOneIsSpentOnlyWhenTheShopOpensAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.PrivateShops.RequiredItem = TestServer.Bundle };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("vendedor", "Vendedor", ct);
        await using var __ = bot;
        var player = (PlayerEntity)server.Player("Vendedor");
        var bundle = await server.GiveItemAsync(player, TestServer.Bundle, i => i.Count = 2);
        var shown = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Bundle, Timeout, ct);
        await server.GiveItemAsync(player, TestServer.Sword);
        var sword = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);

        var window = WindowAsync(bot, ct);
        await DoubleClickAsync(bot, shown, ct);
        await window;
        bundle.Count.Should().Be(2);

        await bot.SendAsync(new MyShopBuild
        {
            Sign = "Loja", Items = [new MyShopItem { ItemId = sword.ItemId, Count = 1, Window = sword.Window, Position = sword.Position, Price = 300, DisplayPosition = 0 }]
        }, ct);
        await bot.WaitForAsync<ShopSign>(s => s.Vid == player.Vid && s.Sign == "Loja", Timeout, ct);
        await server.OnTheTickAsync(() => bundle.Count.Should().Be(1));

        var closeFirst = ToldAsync(bot, Texts.Items.CloseShopFirst, ct);
        await DoubleClickAsync(bot, shown, ct);
        await closeFirst;
    }

    /// <summary>S2-135: he opens a shop, closes it, logs in again, and the silk bundle offers the prices once; the ordinary one offers none</summary>
    [Fact]
    public async Task TheSilkBundle_OffersThePricesOfTheLastShop_OnceForEachEntryAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.PrivateShops.RequiredItem = TestServer.Bundle };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("sedas", "Sedas", ct);
        await using (bot)
        {
            var player = (PlayerEntity)server.Player("Sedas");
            await server.GiveItemAsync(player, TestServer.Bundle, i => i.Count = 2);
            var ordinary = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Bundle, Timeout, ct);
            await server.GiveItemAsync(player, TestServer.SilkBundle);
            var silk = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.SilkBundle, Timeout, ct);
            await server.GiveItemAsync(player, TestServer.RedPotion, i => i.Count = 3);
            var potions = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.RedPotion, Timeout, ct);

            (await UseAsync(bot, ordinary, ct)).Should().Equal("OpenPrivateShop");
            (await UseAsync(bot, silk, ct)).Should().Equal("MyShopPriceList 1 0", "OpenPrivateShop");
            (await UseAsync(bot, silk, ct)).Should().Equal("OpenPrivateShop");

            await bot.SendAsync(new MyShopBuild
            {
                Sign = "Loja", Items = [new MyShopItem { ItemId = potions.ItemId, Count = 3, Window = potions.Window, Position = potions.Position, Price = 1000, DisplayPosition = 0 }]
            }, ct);
            await bot.WaitForAsync<ShopSign>(s => s.Vid == player.Vid && s.Sign == "Loja", Timeout, ct);
            await bot.SendAsync(new MyShopBuild { Sign = "", Items = [] }, ct);
            await bot.WaitForAsync<ShopSign>(s => s.Vid == player.Vid && s.Sign.Length == 0, Timeout, ct);
        }

        var (again, _) = await server.EnterGameAsync("sedas", "Sedas", ct);
        await using var __ = again;
        var back = (PlayerEntity)server.Player("Sedas");
        Dictionary<uint, SetItem> bag = [];
        await server.OnTheTickAsync(() => bag = back.Inventory.Items.ToDictionary(x => x.ItemId, x =>
        {
            var (window, position) = back.ToClientItemPosition(x.Window, x.Position);
            return new SetItem { ItemId = x.ItemId, Window = window, Position = position };
        }));

        (await UseAsync(again, bag[TestServer.Bundle], ct)).Should().Equal("OpenPrivateShop");
        (await UseAsync(again, bag[TestServer.SilkBundle], ct)).Should().Equal($"MyShopPriceList {TestServer.RedPotion} 333", "OpenPrivateShop");
        (await UseAsync(again, bag[TestServer.SilkBundle], ct)).Should().Equal("OpenPrivateShop");
    }

    /// <summary>A warp is another session: it has the prices the one before saved, and the prices of its own shop are saved in their turn</summary>
    [Theory]
    [InlineData(TestServer.SilkBundle)]
    [InlineData(TestServer.OtherSilkBundle)]
    public async Task TheSilkBundle_AfterAWarp_OffersThePrices_AndKeepsThoseOfTheNextShopAsync(uint number)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, character) = await server.EnterGameAsync("sedas2", "Sedas2", ct);
        await using var __ = bot;
        var player = (PlayerEntity)server.Player("Sedas2");
        await server.GiveItemAsync(player, number);
        var silk = await bot.WaitForAsync<SetItem>(i => i.ItemId == number, Timeout, ct);
        await server.GiveItemAsync(player, TestServer.RedPotion, i => i.Count = 3);
        var potions = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.RedPotion, Timeout, ct);
        async Task SellAsync(PlayerEntity seller, uint price)
        {
            await bot.SendAsync(new MyShopBuild
            {
                Sign = "Loja", Items = [new MyShopItem { ItemId = potions.ItemId, Count = 3, Window = potions.Window, Position = potions.Position, Price = price, DisplayPosition = 0 }]
            }, ct);
            await bot.WaitForAsync<ShopSign>(s => s.Vid == seller.Vid && s.Sign == "Loja", Timeout, ct);
            await bot.SendAsync(new MyShopBuild { Sign = "", Items = [] }, ct);
            await bot.WaitForAsync<ShopSign>(s => s.Vid == seller.Vid && s.Sign.Length == 0, Timeout, ct);
        }

        (await UseAsync(bot, silk, ct)).Should().Equal("MyShopPriceList 1 0", "OpenPrivateShop");
        await SellAsync(player, 1000);
        await server.OnTheTickAsync(() => player.Teleport(TestServer.StartX + 500, TestServer.StartY));
        await server.FollowWarpAsync("sedas2", bot, "Sedas2", ct);
        var back = (PlayerEntity)server.Player("Sedas2");
        back.Should().NotBeSameAs(player);

        (await UseAsync(bot, silk, ct)).Should().Equal($"MyShopPriceList {TestServer.RedPotion} 333", "OpenPrivateShop");
        (await UseAsync(bot, silk, ct)).Should().Equal("OpenPrivateShop");
        await SellAsync(back, 1500);

        var queue = server.Services.GetRequiredService<WriteBehindQueue>();
        await queue.FlushAsync();
        using var scope = server.Services.CreateScope();
        var saved = await scope.ServiceProvider.GetRequiredService<GameDbContext>().PlayerShopPrices.AsNoTracking()
            .Where(x => x.PlayerId == character.Id).ToListAsync(ct);
        saved.Should().ContainSingle();
        (saved[0].ItemId, saved[0].Price).Should().Be((TestServer.RedPotion, 500u));
        (queue.StaleRefused, queue.DeadLettered).Should().Be((0, 0));
    }

    /// <summary>The shop commands a double-click brings, in their order, up to the one that opens the window</summary>
    private static async Task<string[]> UseAsync(HeadlessClient bot, SetItem item, CancellationToken ct)
    {
        await DoubleClickAsync(bot, item, ct);
        var commands = new List<string>();
        do
        {
            commands.Add((await bot.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.COMMAND &&
                (m.Message == "OpenPrivateShop" || m.Message.StartsWith("MyShopPriceList", StringComparison.Ordinal)), Timeout, ct)).Message);
        } while (commands[^1] != "OpenPrivateShop");

        return [.. commands];
    }

    [Fact]
    public async Task WithTheShopOpen_NothingIsGivenToAnNpcAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var given = 0;
        const uint npc = 20999;
        server.Services.GetRequiredService<Pallasite.Game.GameEventManager>().RegisterNpcGiveEvent("test", npc, (_, _, _) =>
        {
            Interlocked.Increment(ref given);
            return Task.CompletedTask;
        });
        var (bot, _) = await server.EnterGameAsync("lojista", "Lojista", ct);
        await using var __ = bot;
        var player = (PlayerEntity)server.Player("Lojista");
        var person = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, npc);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == person.Vid, Timeout, ct);
        await server.GiveItemAsync(player, TestServer.Sword);
        var sword = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);
        await server.GiveItemAsync(player, TestServer.Armour);
        var other = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Armour, Timeout, ct);
        await bot.SendAsync(new MyShopBuild
        {
            Sign = "Loja", Items = [new MyShopItem { ItemId = sword.ItemId, Count = 1, Window = sword.Window, Position = sword.Position, Price = 300, DisplayPosition = 0 }]
        }, ct);
        await bot.WaitForAsync<ShopSign>(s => s.Vid == player.Vid, Timeout, ct);

        await bot.SendAsync(new ItemGive { TargetVid = person.Vid, Window = other.Window, Position = other.Position, Count = 1 }, ct);
        await bot.SendAsync(new TargetChange { TargetVid = player.Vid }, ct); // a later packet: the give was handled
        await bot.WaitForAsync<SetTarget>(t => t.TargetVid == player.Vid, Timeout, ct);

        await server.OnTheTickAsync(() => given.Should().Be(0));
    }

    [Fact]
    public async Task WithTheBodyArmourOn_TheWindowDoesNotOpenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => (o.PrivateShops.RequiredItem, o.PrivateShops.BodyArmourOff) = (TestServer.Bundle, true) };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("armado", "Armado", ct);
        await using var __ = bot;
        var player = (PlayerEntity)server.Player("Armado");
        await server.GiveItemAsync(player, TestServer.Bundle);
        var bundle = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Bundle, Timeout, ct);
        await server.GiveItemAsync(player, TestServer.Armour);
        var armour = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Armour, Timeout, ct);
        await DoubleClickAsync(bot, armour, ct);
        await server.WaitOnTheTickAsync(() => player.Inventory.EquipmentWindow.Body is not null, "the armour worn", ct);

        var told = ToldAsync(bot, Texts.PrivateShops.ArmourOn, ct);
        await DoubleClickAsync(bot, bundle, ct);
        await told;
    }
}

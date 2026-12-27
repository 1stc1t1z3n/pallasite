using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.API.Packets.Shop;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>S2-62: a private shop with two bots</summary>
public sealed class PrivateShopTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private async Task<(HeadlessClient Bot, IPlayerEntity Player)> EnterAsync(string name, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        return (bot, server.Player(name));
    }

    [Fact]
    public async Task Open_Visit_Buy_SoldOut_Close_AndTheDatabaseHasTheSaleAfterARelogAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (seller, ps) = await EnterAsync("Vendedor1", ct);
        var (buyer, pb) = await EnterAsync("Comprador1", ct);
        await server.OnTheTickAsync(() =>
        {
            ps.SetPoint(EPoint.GOLD, 100);
            pb.SetPoint(EPoint.GOLD, 1_000);
        });
        await server.GiveItemAsync(ps, TestServer.Sword);
        var sword = await seller.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);
        await server.GiveItemAsync(ps, TestServer.AddBonus);
        var spare = await seller.WaitForAsync<SetItem>(i => i.ItemId == TestServer.AddBonus, Timeout, ct);
        await buyer.WaitForAsync<SpawnCharacter>(s => s.Vid == ps.Vid, Timeout, ct);

        // the shop opens: the sign goes to the seller and to who sees him
        await seller.SendAsync(new MyShopBuild
        {
            Sign = "Espadas", Items =
            [
                new MyShopItem { ItemId = sword.ItemId, Count = 1, Window = sword.Window, Position = sword.Position, Price = 300, DisplayPosition = 0 },
                new MyShopItem { ItemId = spare.ItemId, Count = 1, Window = spare.Window, Position = spare.Position, Price = 5, DisplayPosition = 7 },
            ]
        }, ct);
        await seller.WaitForAsync<ShopSign>(s => s.Vid == ps.Vid && s.Sign == "Espadas", Timeout, ct);
        await buyer.WaitForAsync<ShopSign>(s => s.Vid == ps.Vid && s.Sign == "Espadas", Timeout, ct);

        // the buyer looks and buys the sword
        await buyer.SendAsync(new ClickNpc { Vid = ps.Vid }, ct);
        var window = await buyer.WaitForAsync<ShopOpen>(o => o.Vid == ps.Vid, Timeout, ct);
        (window.Items[0].ItemId, window.Items[0].Price, window.Items[7].Price).Should().Be((TestServer.Sword, 300u, 5u));
        await buyer.SendAsync(new ShopBuy { Position = 0, Count = 1 }, ct);
        await buyer.WaitForAsync<ShopOk>(null, Timeout, ct);
        await buyer.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);
        await buyer.WaitForAsync<ShopUpdateItem>(u => u.Position == 0 && u.Item.ItemId == 0, Timeout, ct);
        await seller.WaitForAsync<ShopUpdatePrice>(u => u.Gold == 400, Timeout, ct);

        // the slot is empty now, and a second buy of it says so
        await buyer.SendAsync(new ShopBuy { Position = 0, Count = 1 }, ct);
        await buyer.WaitForAsync<ShopSoldOut>(null, Timeout, ct);

        // the seller closes: the visitor's window ends, the sign comes down, the unsold item is still his
        await seller.SendAsync(new ShopClose(), ct);
        await buyer.WaitForAsync<ShopEnd>(null, Timeout, ct);
        await seller.WaitForAsync<ShopSign>(s => s.Vid == ps.Vid && string.IsNullOrEmpty(s.Sign), Timeout, ct);
        await server.OnTheTickAsync(() => ps.Inventory.Items.Select(x => x.ItemId).Should().Equal(TestServer.AddBonus));
        await server.OnTheTickAsync(() => pb.Inventory.Items.Select(x => x.ItemId).Should().Equal(TestServer.Sword));
        (ps.GetPoint(EPoint.GOLD), pb.GetPoint(EPoint.GOLD)).Should().Be((400u, 700u));

        // what the database has: both log out and back in
        await seller.DisposeAsync();
        await buyer.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Vendedor1") is null &&
                                                              server.World.GetPlayer("Comprador1") is null),
            "both left the world", ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        var (s2, ps2) = await EnterAsync("Vendedor1", ct);
        await using var _ = s2;
        var (b2, pb2) = await EnterAsync("Comprador1", ct);
        await using var __ = b2;
        await server.OnTheTickAsync(() => ps2.Inventory.Items.Select(x => x.ItemId).Should().Equal(TestServer.AddBonus));
        await server.OnTheTickAsync(() => pb2.Inventory.Items.Select(x => x.ItemId).Should().Equal(TestServer.Sword));
        (ps2.GetPoint(EPoint.GOLD), pb2.GetPoint(EPoint.GOLD)).Should().Be((400u, 700u));
    }

    [Fact]
    public async Task ASellerWhoLogsOut_TakesTheShopDown_AndKeepsTheItemsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (seller, ps) = await EnterAsync("Vendedor2", ct);
        var (buyer, _) = await EnterAsync("Comprador2", ct);
        await server.GiveItemAsync(ps, TestServer.Sword);
        var sword = await seller.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);
        await buyer.WaitForAsync<SpawnCharacter>(s => s.Vid == ps.Vid, Timeout, ct);
        await seller.SendAsync(new MyShopBuild
        {
            Sign = "Fecha",
            Items = [new MyShopItem { ItemId = sword.ItemId, Count = 1, Window = sword.Window, Position = sword.Position, Price = 10 }]
        }, ct);
        await buyer.WaitForAsync<ShopSign>(s => s.Sign == "Fecha", Timeout, ct);
        await buyer.SendAsync(new ClickNpc { Vid = ps.Vid }, ct);
        await buyer.WaitForAsync<ShopOpen>(null, Timeout, ct);

        await seller.DisposeAsync();

        await buyer.WaitForAsync<ShopEnd>(null, Timeout, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Vendedor2") is null), "left", ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        var (again, back) = await EnterAsync("Vendedor2", ct);
        await using var _ = again;
        await server.OnTheTickAsync(() => back.Inventory.Items.Select(x => x.ItemId).Should().Equal(TestServer.Sword));
    }

    [Fact]
    public async Task TheOwnerClicksHisShop_SeesTheSale_AndClosesItFromTheWindowAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (seller, ps) = await EnterAsync("Vendedor3", ct);
        var (buyer, _) = await EnterAsync("Comprador3", ct);
        await server.OnTheTickAsync(() => server.Player("Comprador3").SetPoint(EPoint.GOLD, 1_000));
        await server.GiveItemAsync(ps, TestServer.Sword);
        var sword = await seller.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);
        await server.GiveItemAsync(ps, TestServer.AddBonus);
        var spare = await seller.WaitForAsync<SetItem>(i => i.ItemId == TestServer.AddBonus, Timeout, ct);
        await buyer.WaitForAsync<SpawnCharacter>(s => s.Vid == ps.Vid, Timeout, ct);
        await seller.SendAsync(new MyShopBuild
        {
            Sign = "Minha",
            Items =
            [
                new MyShopItem { ItemId = sword.ItemId, Count = 1, Window = sword.Window, Position = sword.Position, Price = 20, DisplayPosition = 0 },
                new MyShopItem { ItemId = spare.ItemId, Count = 1, Window = spare.Window, Position = spare.Position, Price = 5, DisplayPosition = 1 },
            ]
        }, ct);
        await seller.WaitForAsync<ShopSign>(s => s.Vid == ps.Vid && s.Sign == "Minha", Timeout, ct);

        // the owner clicks on his own shop: the window with what is left
        await seller.SendAsync(new ClickNpc { Vid = ps.Vid }, ct);
        var view = await seller.WaitForAsync<ShopOpen>(o => o.Vid == ps.Vid, Timeout, ct);
        (view.Items[0].ItemId, view.Items[1].ItemId).Should().Be((TestServer.Sword, TestServer.AddBonus));

        // a sale shows in his window at once
        await buyer.SendAsync(new ClickNpc { Vid = ps.Vid }, ct);
        await buyer.WaitForAsync<ShopOpen>(null, Timeout, ct);
        await buyer.SendAsync(new ShopBuy { Position = 0, Count = 1 }, ct);
        await buyer.WaitForAsync<ShopOk>(null, Timeout, ct);
        await seller.WaitForAsync<ShopUpdateItem>(u => u.Position == 0 && u.Item.ItemId == 0, Timeout, ct);

        // the owner closes from the window
        await seller.SendAsync(new ShopClose(), ct);
        await seller.WaitForAsync<ShopSign>(s => s.Vid == ps.Vid && string.IsNullOrEmpty(s.Sign), Timeout, ct);
        await buyer.WaitForAsync<ShopEnd>(null, Timeout, ct);
        await server.OnTheTickAsync(() => ps.Inventory.Items.Select(x => x.ItemId).Should().Equal(TestServer.AddBonus));
        await seller.DisposeAsync();
        await buyer.DisposeAsync();
    }

    [Fact]
    public async Task AVisitorGoesFromOneShopToAnother_WithoutClosingTheFirstAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (sellerA, pa) = await EnterAsync("VendedorA", ct);
        var (sellerB, pb) = await EnterAsync("VendedorB", ct);
        var (visitor, _) = await EnterAsync("Visitante1", ct);
        foreach (var (bot, p, sign) in new[] { (sellerA, pa, "LojaA"), (sellerB, pb, "LojaB") })
        {
            await server.GiveItemAsync(p, TestServer.Sword);
            var sword = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);
            await bot.SendAsync(new MyShopBuild
            {
                Sign = sign,
                Items = [new MyShopItem { ItemId = sword.ItemId, Count = 1, Window = sword.Window, Position = sword.Position, Price = 20, DisplayPosition = 0 }]
            }, ct);
            await visitor.WaitForAsync<ShopSign>(s => s.Vid == p.Vid && s.Sign == sign, Timeout, ct);
        }

        await visitor.SendAsync(new ClickNpc { Vid = pa.Vid }, ct);
        await visitor.WaitForAsync<ShopOpen>(o => o.Vid == pa.Vid, Timeout, ct);
        await visitor.SendAsync(new ClickNpc { Vid = pb.Vid }, ct); // the first window is still open
        await visitor.WaitForAsync<ShopOpen>(o => o.Vid == pb.Vid, Timeout, ct);
        await sellerA.DisposeAsync();
        await sellerB.DisposeAsync();
        await visitor.DisposeAsync();
    }

    /// <summary>A hit given or taken: the shop does not open and he is told; after the wait it does</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RightAfterAHit_TheShopWaitsAsync(bool given)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var quick = new TestServer { GameSettings = o => o.Portals.FightSeconds = 3 };
        await quick.InitializeAsync();
        var (seller, _) = await quick.EnterGameAsync("lutador", "Lutador", ct);
        await using var _s = seller;
        var player = (PlayerEntity)quick.Player("Lutador");
        var dog = quick.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await quick.GiveItemAsync(player, TestServer.Sword);
        var sword = await seller.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);
        var shop = new MyShopBuild
        {
            Sign = "Espadas", Items = [new MyShopItem { ItemId = sword.ItemId, Count = 1, Window = sword.Window, Position = sword.Position, Price = 300 }]
        };
        await quick.OnTheTickAsync(() =>
        {
            if (given) dog.Damage(player, EDamageType.NORMAL, 1_000_000); // dead: it does not hit back
            else player.Damage(dog, EDamageType.NORMAL, 1);
        });

        await seller.SendAsync(shop, ct);

        await seller.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Refusal.Fight.Format(player.Language), Timeout, ct);
        player.OwnShop.Should().BeNull();
        await quick.OnTheTickAsync(() => { if (!dog.Dead) dog.Die(); });
        await TestServer.WaitUntilAsync(() => Task.FromResult(!player.InFight(3)), "the wait is over", ct);
        await seller.SendAsync(shop, ct);
        await seller.WaitForAsync<ShopSign>(x => x.Vid == player.Vid && x.Sign == "Espadas", Timeout, ct);
    }
}

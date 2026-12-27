using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets.Shop;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.Game;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A chest opened by dragging its key onto it (docs/design/item-boxes.md)</summary>
public sealed class ChestKeyTests
{
    private static readonly TimeSpan Wait = HeadlessClient.DefaultTimeout;

    private sealed record Setup(TestServer Server, HeadlessClient Bot, PlayerEntity Player, ItemInstance Key, ItemInstance Chest) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Bot.DisposeAsync();
            await Server.DisposeAsync();
        }

        public Task DragAsync(CancellationToken ct, ItemInstance? from = null, ItemInstance? onto = null) => Bot.SendAsync(new ItemUseToItem
        {
            SourceWindow = WindowType.INVENTORY, SourcePosition = (ushort)(from ?? Key).Position,
            TargetWindow = WindowType.INVENTORY, TargetPosition = (ushort)(onto ?? Chest).Position,
        }, ct);

        public Task<ChatOutcoming> ToldAsync(Text text, CancellationToken ct) =>
            Bot.WaitForAsync<ChatOutcoming>(m => m.Message == text.Format(Player.Language), Wait, ct);

        /// <summary>A later packet: what was sent before it was handled</summary>
        public async Task HandledAsync(CancellationToken ct)
        {
            await Bot.SendAsync(new TargetChange { TargetVid = Player.Vid }, ct);
            await Bot.WaitForAsync<SetTarget>(t => t.TargetVid == Player.Vid, Wait, ct);
        }

        public Task NothingSpentAsync(byte keys = 2, byte chests = 2) => Server.OnTheTickAsync(() =>
        {
            Key.Count.Should().Be(keys);
            Chest.Count.Should().Be(chests);
            Player.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.Sword);
        });
    }

    private static async Task<Setup> StartAsync(CancellationToken ct, uint key = TestServer.GoldKey, uint chest = TestServer.GoldChest)
    {
#pragma warning disable CA2000 // the Setup disposes it
        var server = new TestServer();
#pragma warning restore CA2000
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("chave", "Chave", ct);
        var player = (PlayerEntity)server.Player("Chave");
        var first = await server.GiveItemAsync(player, key, i => i.Count = 2);
        var second = await server.GiveItemAsync(player, chest, i => i.Count = 2);
        await bot.WaitForAsync<SetItem>(i => i.ItemId == chest, Wait, ct);
        return new Setup(server, bot, player, first, second);
    }

    [Fact]
    public async Task TheKeyOnItsChest_SpendsOneOfEach_AndGivesThePrizeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);

        await s.DragAsync(ct);
        await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Wait, ct);
        await s.HandledAsync(ct);

        await s.Server.OnTheTickAsync(() =>
        {
            s.Key.Count.Should().Be(1);
            s.Chest.Count.Should().Be(1);
            s.Player.Inventory.Items.Count(i => i.ItemId == TestServer.Sword).Should().Be(1);
        });
    }

    [Theory]
    [InlineData("the wrong key")]
    [InlineData("no chest")]
    [InlineData("a full bag")]
    [InlineData("too much yang")]
    [InlineData("a trade")]
    [InlineData("a shop")]
    [InlineData("dead")]
    [InlineData("itself")]
    public async Task ARefusedDrag_SpendsNothingAsync(string what)
    {
        var ct = TestContext.Current.CancellationToken;
        var yang = what == "too much yang";
        await using var s = await StartAsync(ct, what == "the wrong key" || yang ? TestServer.SilverKey : TestServer.GoldKey,
            yang ? TestServer.SilverChest : TestServer.GoldChest);
        var (other, _) = await s.Server.EnterGameAsync("parceiro", "Parceiro", ct);
        await using var _o = other;
        var partner = s.Server.Player("Parceiro");
        Text? line = null;
        ItemInstance? from = null, onto = null;
        switch (what)
        {
            case "the wrong key":
                line = Texts.Boxes.WrongKey;
                break;
            case "no chest":
                onto = await s.Server.GiveItemAsync(s.Player, TestServer.Sword);
                line = Texts.Boxes.WrongKey;
                break;
            case "a full bag":
                await s.Server.OnTheTickAsync(async () =>
                {
                    while (await s.Player.Inventory.PlaceItemAsync(s.Server.Services.GetRequiredService<Pallasite.API.IItemManager>()
                               .CreateItem(s.Server.Services.GetRequiredService<Pallasite.API.IItemManager>().GetItem(TestServer.PrizeBox)!)))
                    {
                    }
                });
                line = Texts.Boxes.NoSpace;
                break;
            case "too much yang":
                await s.Server.OnTheTickAsync(() => s.Player.Player.Gold = 1_999_999_900);
                line = Texts.Boxes.TooMuchYang;
                break;
            case "a trade":
                await s.Bot.WaitForAsync<SpawnCharacter>(x => x.Vid == partner.Vid, Wait, ct);
                await s.Bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = partner.Vid }, ct);
                await s.Bot.WaitForAsync<ExchangeReply>(r => r.Event == ExchangeEvent.Start, Wait, ct);
                line = Texts.Boxes.NotWhileTrading;
                break;
            case "a shop":
                var sword = await s.Server.GiveItemAsync(s.Player, TestServer.Sword);
                var bundle = await s.Server.GiveItemAsync(s.Player, 50200);
                _ = bundle;
                await s.Bot.SendAsync(new MyShopBuild
                {
                    Sign = "Loja", Items = [new MyShopItem { ItemId = sword.ItemId, Count = 1, Window = sword.Window, Position = (ushort)sword.Position, Price = 300, DisplayPosition = 0 }]
                }, ct);
                await s.Bot.WaitForAsync<ShopSign>(x => x.Vid == s.Player.Vid, Wait, ct);
                line = Texts.Items.CloseShopFirst;
                break;
            case "dead":
                await s.Server.OnTheTickAsync(() => s.Player.Die());
                break;
            case "itself":
                onto = s.Key;
                line = Texts.Items.ItemOnItself;
                break;
        }

        await s.DragAsync(ct, from, onto);
        if (line is not null) await s.ToldAsync(line, ct);
        await s.HandledAsync(ct);

        await s.Server.OnTheTickAsync(() =>
        {
            s.Key.Count.Should().Be(2);
            s.Chest.Count.Should().Be(2);
        });
    }

    [Fact]
    public async Task ADoubleClickOnAChest_AsksForAKey_EvenWithABoxGroupAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);

        await s.Bot.SendAsync(new ItemUse { Window = WindowType.INVENTORY, Position = (ushort)s.Chest.Position }, ct);
        await s.ToldAsync(Texts.Boxes.NeedsKey, ct);
        await s.HandledAsync(ct);

        await s.NothingSpentAsync();
    }

    [Fact]
    public async Task ASaleThatPassesTheYangLimit_IsRefused_AndTheItemStaysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await StartAsync(ct);
        var keeper = s.Server.SpawnMonster(TestServer.WildDog, s.Player.PositionX + 100, s.Player.PositionY);
        await s.Bot.WaitForAsync<SpawnCharacter>(x => x.Vid == keeper.Vid, Wait, ct);
        var shop = new Shop(s.Server.Services.GetRequiredService<Pallasite.API.IItemManager>(),
            s.Server.Services.GetRequiredService<ILogger<ChestKeyTests>>());
        shop.AddItem(TestServer.Sword, 1, 100);
        await s.Server.OnTheTickAsync(() =>
        {
            s.Player.Player.Gold = 1_999_999_900;
            shop.Open(s.Player, keeper.Vid);
        });
        await s.Bot.WaitForAsync<ShopOpen>(o => o.Vid == keeper.Vid, Wait, ct);

        await s.Server.OnTheTickAsync(() => _ = shop.SellAsync(s.Player, (byte)s.Key.Position));
        await s.ToldAsync(Texts.Shops.SellTooMuchYang, ct);

        await s.Server.OnTheTickAsync(() =>
        {
            s.Key.Count.Should().Be(2);
            s.Player.Player.Gold.Should().Be(1_999_999_900u);
        });
    }
}

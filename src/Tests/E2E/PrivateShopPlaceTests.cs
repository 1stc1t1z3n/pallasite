using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>ME1: where a private shop may open (the safe zone of a village, from a level, away from NPCs and other shops)</summary>
public sealed class PrivateShopPlaceTests
{
    private const int ZoneStartX = TestServer.StartX + 100; // everything east of this is a zone without PvP
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private sealed class Zone : IMapAttributeProvider
    {
        public Task<IMapAttributeSet?> GetAttributesAsync(string mapName, Coordinates position, uint mapWidth,
            uint mapHeight, CancellationToken cancellationToken = default) =>
            Task.FromResult<IMapAttributeSet?>(new Set());

        private sealed class Set : IMapAttributeSet
        {
            public EMapAttributes GetAttributesAt(Coordinates coords) =>
                coords.X >= ZoneStartX ? EMapAttributes.NON_PVP : EMapAttributes.NONE;
        }
    }

    private static async Task<TestServer> StartAsync(Action<PrivateShopOptions> rules)
    {
        var server = new TestServer
        {
            GameSettings = opts =>
            {
                opts.PrivateShops.SafeZoneOnly = true;
                opts.PrivateShops.MinLevel = 0;
                opts.PrivateShops.RequiredItem = 0;
                opts.PrivateShops.MinDistance = 200;
                rules(opts.PrivateShops);
            },
            ReplaceServices = services =>
            {
                services.RemoveAll<IMapAttributeProvider>();
                services.AddSingleton<IMapAttributeProvider, Zone>();
            },
        };
        await server.InitializeAsync();
        return server;
    }

    private static async Task<(HeadlessClient Bot, PlayerEntity Player, SetItem Sword)> SellerAsync(TestServer server,
        string name, int x, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        var player = (PlayerEntity)server.Player(name);
        await server.GiveItemAsync(player, TestServer.Sword);
        var sword = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.PositionX = x;
            player.PositionY = TestServer.StartY;
        });
        return (bot, player, sword);
    }

    private static Task OpenAsync(HeadlessClient bot, SetItem sword, CancellationToken ct) =>
        bot.SendAsync(new MyShopBuild
        {
            Sign = "Loja", Items =
            [
                new MyShopItem { ItemId = sword.ItemId, Count = 1, Window = sword.Window, Position = sword.Position, Price = 300, DisplayPosition = 0 },
            ]
        }, ct);

    private static Task<ChatOutcoming> WaitToldAsync(HeadlessClient bot, PlayerEntity reader, Text text, object? arg,
        CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == (arg is null ? text.Format(reader.Language) : text.Format(reader.Language, arg)),
            Timeout, ct);

    [Fact]
    public async Task OutsideTheSafeZone_TheShopDoesNotOpenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(_ => { });
        var (bot, player, sword) = await SellerAsync(server, "Lojaf1", TestServer.StartX, ct);
        await using var _ = bot;

        await OpenAsync(bot, sword, ct);

        await WaitToldAsync(bot, player, Texts.PrivateShops.NotHere, null, ct);
        await server.OnTheTickAsync(() => player.OwnShop.Should().BeNull());
    }

    [Fact]
    public async Task WithTheDefaults_TheShopOpensOnAnyMap_ButNotWithTheBodyArmourOnAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var defaults = new PrivateShopOptions();
        (defaults.SafeZoneOnly, defaults.BodyArmourOff).Should().Be((false, true));
        await using var server = await StartAsync(r => r.SafeZoneOnly = false);
        var (bot, player, sword) = await SellerAsync(server, "Lojaa1", TestServer.StartX, ct); // outside the zone
        await using var _ = bot;
        await server.GiveItemAsync(player, TestServer.Armour);
        var bag = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Armour, Timeout, ct);
        await bot.SendAsync(new ItemUse { Window = bag.Window, Position = bag.Position }, ct);
        await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Armour && i.Position != bag.Position, Timeout, ct);

        await OpenAsync(bot, sword, ct);

        await WaitToldAsync(bot, player, Texts.PrivateShops.ArmourOn, null, ct);
        await server.OnTheTickAsync(() => player.OwnShop.Should().BeNull());

        var worn = player.Inventory.EquipmentWindow.Body!.Position; // the armour off again: the shop opens here
        await bot.SendAsync(new ItemUse { Window = WindowType.INVENTORY, Position = (ushort)worn }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.Inventory.EquipmentWindow.Body is null), "the armour taken off", ct);
        await OpenAsync(bot, sword, ct);
        await bot.WaitForAsync<ShopSign>(s => s.Vid == player.Vid && s.Sign == "Loja", Timeout, ct);
    }

    [Fact]
    public async Task BelowTheLevel_TheShopDoesNotOpenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(r => r.MinLevel = 99);
        var (bot, player, sword) = await SellerAsync(server, "Lojal1", ZoneStartX + 50, ct);
        await using var _ = bot;

        await OpenAsync(bot, sword, ct);

        await WaitToldAsync(bot, player, Texts.PrivateShops.Level, 99, ct);
        await server.OnTheTickAsync(() => player.OwnShop.Should().BeNull());
    }

    [Fact]
    public async Task NearAnotherShop_Refused_AtTwoHundredUnits_AllowedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(_ => { });
        var (first, p1, sword1) = await SellerAsync(server, "Lojad1", ZoneStartX + 50, ct);
        await using var _ = first;
        var (second, p2, sword2) = await SellerAsync(server, "Lojad2", ZoneStartX + 50 + 199, ct);
        await using var __ = second;
        await OpenAsync(first, sword1, ct);
        await first.WaitForAsync<ShopSign>(s => s.Vid == p1.Vid && s.Sign == "Loja", Timeout, ct);

        await OpenAsync(second, sword2, ct);
        await WaitToldAsync(second, p2, Texts.PrivateShops.TooNear, 200, ct);
        await server.OnTheTickAsync(() =>
        {
            p2.OwnShop.Should().BeNull();
            p2.PositionX = ZoneStartX + 50 + 200;
        });
        await OpenAsync(second, sword2, ct);

        await second.WaitForAsync<ShopSign>(s => s.Vid == p2.Vid && s.Sign == "Loja", Timeout, ct);
    }
}

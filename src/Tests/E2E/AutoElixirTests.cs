using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The elixirs that drink by themselves (docs/design/auto-elixirs.md)</summary>
public sealed class AutoElixirTests
{
    private static ItemUse Use(ItemInstance item) => new() { Window = item.Window, Position = (ushort)item.Position };

    [Fact]
    public async Task ASunElixir_PoursTheMissingLifeFromItsCharge_AndIsRemovedWhenEmptyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("sol", "Sol", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Sol");
        var small = await server.GiveItemAsync(player, TestServer.SunElixir);
        var medium = await server.GiveItemAsync(player, TestServer.SunElixirMedium);

        await bot.SendAsync(Use(medium), ct);
        await bot.WaitForAsync<AffectAdd>(a => a.Type == 534 && a.PointApplyOn == 0, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(Use(small), ct); // the other goes off
        await server.WaitOnTheTickAsync(() => small.Sockets[0] == 1 && medium.Sockets[0] == 0, "one at a time", ct);
        await server.OnTheTickAsync(() => player.IsHeld(small).Should().BeTrue("on, it is not handed over"));

        var position = small.Position;
        await bot.SendAsync(new ItemMove
        {
            FromWindow = small.Window, FromPosition = (ushort)position, ToWindow = WindowType.INVENTORY, ToPosition = 20
        }, ct);
        await bot.SyncAsync(ct);

        await server.OnTheTickAsync(() =>
        {
            small.Position.Should().Be(position, "on, it does not move");
            player.Health -= 30; // less than the charge
        });
        await server.WaitOnTheTickAsync(() => small.Sockets[1] > 0, "drunk", ct);
        await server.OnTheTickAsync(() => small.Sockets[2].Should().Be(100));

        // the charge of the test elixir is 100: enough losses empty it
        await server.WaitOnTheTickAsync(() =>
        {
            if (player.Inventory.Items.All(i => i.ItemId != TestServer.SunElixir)) return true;
            player.Health = 1;
            return false;
        }, "empty and gone", ct);
        await bot.WaitForAsync<AffectRemove>(a => a.Type == 534, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() => player.Inventory.Items.Should().Contain(i => i.ItemId == TestServer.SunElixirMedium, "it was off"));
    }

    [Fact]
    public async Task TheLargestOfAPile_IsSetApart_AddsOnePercent_AndComesBackAfterARelogAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, character) = await server.EnterGameAsync("lua", "Lua", ct);
        Guid accountId;
        await using (bot)
        {
            var player = (PlayerEntity)server.Player("Lua");
            accountId = player.Player.AccountId;
            var pile = await server.GiveItemAsync(player, TestServer.SunElixirLargest, i => i.Count = 2);
            uint before = 0;
            await server.OnTheTickAsync(() => before = player.GetPoint(EPoint.MAX_HP));

            await bot.SendAsync(Use(pile), ct);

            await bot.WaitForAsync<AffectAdd>(a => a.Type == 534 && a.PointApplyOn == 119 && a.ApplyValue == 1, HeadlessClient.DefaultTimeout, ct);
            await server.OnTheTickAsync(() =>
            {
                pile.Count.Should().Be(1);
                pile.Sockets[0].Should().Be(0, "the one set apart is on");
                player.GetPoint(EPoint.MAX_HP).Should().Be(before + before / 100);
            });
            await server.WaitOnTheTickAsync(() => player.Inventory.Items.Any(i => i.ItemId == TestServer.SunElixirLargest && i.Sockets[1] > 0), "drunk", ct);
        }

        await TestServer.WaitUntilAsync(async () =>
        {
            using var scope = server.Services.CreateScope();
            var items = await scope.ServiceProvider.GetRequiredService<IItemRepository>().GetItemsForPlayerAsync(character.Id, WindowType.INVENTORY);
            return server.World.GetPlayer("Lua") is null && items.Any(i => i.Sockets[0] == 1 && i.Sockets[1] > 0);
        }, "on, with the amount used, after the logout", ct);
        await server.WaitForTheSessionToEndAsync("lua", ct);

        var (again, _) = await server.EnterGameAsync("lua", "Lua", ct);
        await using var _a = again;
        await again.WaitForAsync<AffectAdd>(a => a.Type == 534, HeadlessClient.DefaultTimeout, ct);
    }
}

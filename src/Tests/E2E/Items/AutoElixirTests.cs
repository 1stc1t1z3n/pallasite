using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Features;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game.Matches;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The elixirs that drink by themselves (docs/design/items/auto-elixirs.md)</summary>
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
        var (watcher, _) = await server.EnterGameAsync("solve", "SolVe", ct);
        await using var _w = watcher;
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
        foreach (var sees in new[] { bot, watcher })
            await sees.WaitForAsync<SpecialEffect>(e => e.Vid == player.Vid && e.Effect == ESpecialEffect.AUTO_HP_RESTORED, HeadlessClient.DefaultTimeout, ct);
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

    [Fact]
    public async Task AnElixirWithNoCharge_IsNotSwitchedOn_AndIsKeptAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("vazio", "Vazio", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Vazio");
        var empty = await server.GiveItemAsync(player, TestServer.SunElixirNoCharge);
        var seeded = await server.GiveItemAsync(player, TestServer.SunElixirNoCharge, i => i.Sockets = [1, 0, 0]); // as if on already
        await server.OnTheTickAsync(() => player.Health = 1);

        await bot.SendAsync(Use(empty), ct);

        await server.WaitOnTheTickAsync(() => seeded.Sockets[0] == 0, "one already on is switched off", ct);
        await bot.SyncAsync(ct);
        await server.OnTheTickAsync(() =>
        {
            empty.Sockets[0].Should().Be(0);
            player.Inventory.Items.Count(i => i.ItemId == TestServer.SunElixirNoCharge).Should().Be(2, "both kept");
        });
    }

    [Fact]
    public async Task TwoUsesOfOnePileAtOnce_LeaveOneOn_AndNothingIsLost_AndSortingKeepsAUsedOneApartAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("monte", "Monte", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Monte");
        var pile = await server.GiveItemAsync(player, TestServer.SunElixirLargest, i => i.Count = 3);

        await bot.SendAsync(Use(pile), ct);
        await bot.SendAsync(Use(pile), ct);
        await bot.SyncAsync(ct);

        List<ItemInstance> Elixirs() => [.. player.Inventory.Items.Where(i => i.ItemId == TestServer.SunElixirLargest)];
        await server.WaitOnTheTickAsync(() => Elixirs().Any(i => i.Sockets[0] == 1), "on", ct);
        await server.OnTheTickAsync(() =>
        {
            Elixirs().Sum(i => i.Count).Should().Be(3);
            var on = Elixirs().Where(i => i.Sockets[0] == 1).ToList();
            on.Should().ContainSingle().Which.Count.Should().Be(1);
        });

        ItemInstance used = null!;
        await server.OnTheTickAsync(() =>
        {
            used = Elixirs().Single(i => i.Sockets[0] == 1);
            used.Sockets[1] = 40;
        });
        await bot.SendAsync(Use(used), ct); // off, with 40 used
        await server.WaitOnTheTickAsync(() => used.Sockets[0] == 0, "off", ct);
        Task sorted = Task.CompletedTask;
        await server.OnTheTickAsync(() => sorted = player.SortBagAsync());
        await sorted;
        await server.OnTheTickAsync(() =>
        {
            Elixirs().Sum(i => i.Count).Should().Be(3);
            used.Count.Should().Be(1, "what was used does not join the pile");
            used.Sockets[1].Should().BeGreaterThanOrEqualTo(40);
        });
    }

    [Fact]
    public async Task NothingIsDraggedOntoAnElixirThatIsOnAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("arrasta", "Arrasta", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Arrasta");
        var on = await server.GiveItemAsync(player, TestServer.SunElixirLargest);
        var other = await server.GiveItemAsync(player, TestServer.SunElixirLargest);
        var book = await server.GiveItemAsync(player, TestServer.StoneHandbook);
        await bot.SendAsync(Use(on), ct);
        await server.WaitOnTheTickAsync(() => on.Sockets[0] == 1, "on", ct);

        await bot.SendAsync(new ItemUseToItem
        {
            SourceWindow = book.Window, SourcePosition = (ushort)book.Position, TargetWindow = on.Window, TargetPosition = (ushort)on.Position
        }, ct);
        await bot.SendAsync(new ItemMove
        {
            FromWindow = other.Window, FromPosition = (ushort)other.Position, ToWindow = on.Window, ToPosition = (ushort)on.Position, Count = 1
        }, ct);
        await bot.SyncAsync(ct);

        await server.OnTheTickAsync(() =>
        {
            on.Count.Should().Be(1);
            other.Count.Should().Be(1);
            player.Inventory.Items.Should().Contain([on, other, book]);
        });
    }

    [Fact]
    public async Task AnArenaMatch_SwitchesTheElixirOff_AndRefusesItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("sol1", "Sol1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("sol2", "Sol2", ct);
        await using var _b = b;
        var given = await server.GiveItemAsync(server.Player("Sol1"), TestServer.SunElixir);
        await a.SendAsync(Use(given), ct);
        await server.WaitOnTheTickAsync(() => given.Sockets[0] == 1, "on", ct);

        var service = server.Services.GetRequiredService<ArenaService>();
        var site = new ArenaSite(TestServer.MapName, [(800, 800), (802, 800)], [(810, 800), (812, 800)]);
        var result = default(MatchStartResult);
        await server.OnTheTickAsync(() => result = service.TryStart([server.Player("Sol1").Player.Id], [server.Player("Sol2").Player.Id], 20, site));
        result.Started.Should().BeTrue($"{result.Why}");
        await Task.WhenAll(server.FollowWarpAsync("sol1", a, "Sol1", ct), server.FollowWarpAsync("sol2", b, "Sol2", ct));

        await TestServer.WaitUntilAsync(async () =>
        {
            var off = false;
            await server.OnTheTickAsync(() => off = server.Player("Sol1").Inventory.Items.Any(i => i.ItemId == TestServer.SunElixir && i.Sockets[0] == 0));
            return off;
        }, "switched off in the match", TimeSpan.FromSeconds(30), ct);
        ItemInstance again = null!;
        await server.OnTheTickAsync(() => again = server.Player("Sol1").Inventory.Items.Single(i => i.ItemId == TestServer.SunElixir));
        await a.SendAsync(Use(again), ct);
        await a.SyncAsync(ct);
        await server.OnTheTickAsync(() => again.Sockets[0].Should().Be(0, "nothing is used in a match"));
    }
}

using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// The scroll of return: the first use marks where the player stands (in the item's sockets) and the scroll stays; the second brings him back and uses it up.
/// A stack splits one off to mark it; every scroll has its own mark, and the mark survives a relogin
/// </summary>
public sealed class ReturnScrollTests
{
    private static async Task<SetItem> GiveAsync(TestServer server, HeadlessClient bot, PlayerEntity player, Action<ItemInstance>? setup, CancellationToken ct)
    {
        await server.GiveItemAsync(player, TestServer.ReturnScroll, setup);
        return await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.ReturnScroll, HeadlessClient.DefaultTimeout, ct);
    }

    private static async Task UseAsync(HeadlessClient bot, SetItem slot, CancellationToken ct) =>
        await bot.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);

    private static List<int[]> SocketsOf(PlayerEntity player) =>
        [.. player.Inventory.Items.Where(i => i.ItemId == TestServer.ReturnScroll).OrderBy(i => i.Position).Select(i => (int[])i.Sockets.Clone())];

    private static async Task WaitMarkedAsync(TestServer server, PlayerEntity player, int count, CancellationToken ct) =>
        await TestServer.WaitUntilAsync(() =>
        {
            var marked = 0;
            return server.OnTheTickAsync(() => marked = player.Inventory.Items.Count(PlayerEntity.IsMarked)).ContinueWith(_ => marked == count, TaskScheduler.Default);
        }, "the scroll is marked", ct);

    [Fact]
    public async Task TheFirstUseMarks_TheMarkSurvivesARelogin_AndTheSecondBringsHimBackAndUsesTheScrollUpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("regresso", "Regresso", ct);
        var player = (PlayerEntity)server.Player("Regresso");
        var slot = await GiveAsync(server, bot, player, null, ct);
        (int, int) mark = (0, 0);
        await server.OnTheTickAsync(() => mark = (player.PositionX, player.PositionY));

        await UseAsync(bot, slot, ct);
        await WaitMarkedAsync(server, player, 1, ct);
        SocketsOf(player).Should().Equal([new[] { PlayerEntity.ScrollMarkSign, mark.Item1, mark.Item2 }], (a, b) => a.SequenceEqual(b), "it stays in the bag, marked");

        // the mark is the item's: it is there after the player leaves and comes back
        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Regresso") is null), "he left the world", ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        var (bot2, _) = await server.EnterGameAsync("regresso", "Regresso", ct);
        await using var _b = bot2;
        player = (PlayerEntity)server.Player("Regresso");
        SocketsOf(player).Should().Equal([new[] { PlayerEntity.ScrollMarkSign, mark.Item1, mark.Item2 }], (a, b) => a.SequenceEqual(b));

        // away from the mark, and after the wait that follows a warp: the second use brings him back and the scroll is gone
        await server.OnTheTickAsync(() => player.PositionX += 3_000);
        await TestServer.WaitUntilAsync(async () =>
        {
            var free = false;
            await server.OnTheTickAsync(() => free = player.WhyNotTravel(afterFight: true) is null);
            return free;
        }, "the wait is over", ct);
        var again = await bot2.WaitForAsync<SetItem>(i => i.ItemId == TestServer.ReturnScroll, HeadlessClient.DefaultTimeout, ct);
        await UseAsync(bot2, again, ct);
        await server.FollowWarpAsync("regresso", bot2, "Regresso", ct);

        var arrived = (PlayerEntity)server.Player("Regresso");
        var (at, left) = ((0, 0), true);
        await server.OnTheTickAsync(() =>
        {
            at = (arrived.PositionX, arrived.PositionY);
            left = arrived.Inventory.Items.Any(i => i.ItemId == TestServer.ReturnScroll);
        });
        at.Should().Be(mark);
        left.Should().BeFalse("used up by the journey");
    }

    [Fact]
    public async Task AStack_SplitsOneOffToMark_AndEveryScrollHasItsOwnMarkAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("pilha", "Pilha", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Pilha");
        var slot = await GiveAsync(server, bot, player, i => i.Count = 3, ct);
        (int, int) first = (0, 0), second = (0, 0);

        await server.OnTheTickAsync(() => first = (player.PositionX, player.PositionY));
        await UseAsync(bot, slot, ct);
        await WaitMarkedAsync(server, player, 1, ct);
        var counts = new List<(byte Count, bool Marked)>();
        await server.OnTheTickAsync(() => counts = [.. player.Inventory.Items.Where(i => i.ItemId == TestServer.ReturnScroll).Select(i => (i.Count, PlayerEntity.IsMarked(i)))]);
        counts.Should().BeEquivalentTo([((byte)2, false), ((byte)1, true)], "one split off the stack of three, and that one marked");

        // the stack's next use marks another one at another place; the first keeps its own
        await server.OnTheTickAsync(() =>
        {
            player.PositionX += 700;
            second = (player.PositionX, player.PositionY);
        });
        await UseAsync(bot, slot, ct);
        await WaitMarkedAsync(server, player, 2, ct);
        var marks = new List<(int, int)>();
        await server.OnTheTickAsync(() => marks = [.. player.Inventory.Items.Where(PlayerEntity.IsMarked).Select(i => (i.Sockets[1], i.Sockets[2]))]);
        marks.Should().BeEquivalentTo([first, second]);
    }

    [Fact]
    public async Task SocketsOfNobodysMaking_AreNoMark_AndAMarkOnAMapThatIsGoneIsClearedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("forjado", "Forjado", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Forjado");

        // sockets a table or a client could put there: without the sign it is a plain scroll, and the use marks it
        var plain = await GiveAsync(server, bot, player, i => i.Sockets = [1, 7, 7], ct);
        await UseAsync(bot, plain, ct);
        await WaitMarkedAsync(server, player, 1, ct);
        var marked = new int[3];
        await server.OnTheTickAsync(() => marked = (int[])player.Inventory.Items.Single(PlayerEntity.IsMarked).Sockets.Clone());
        marked[0].Should().Be(PlayerEntity.ScrollMarkSign);
        marked[1].Should().NotBe(7);

        // a mark whose place is on no map of this world: told, cleared, the scroll stays
        var gone = await server.GiveItemAsync(player, TestServer.ReturnScroll, i => i.Sockets = [PlayerEntity.ScrollMarkSign, 2_000_000_000, 2_000_000_000]);
        await bot.SendAsync(new ItemUse { Window = gone.Window, Position = (ushort)gone.Position }, ct);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Items.ScrollMarkGone.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        var left = (Marked: 0, Scrolls: 0);
        await server.OnTheTickAsync(() => left = (player.Inventory.Items.Count(PlayerEntity.IsMarked), player.Inventory.Items.Count(i => i.ItemId == TestServer.ReturnScroll)));
        left.Should().Be((1, 2), "only the one marked above is still marked; the other is plain again, and nothing was used up");
    }
}

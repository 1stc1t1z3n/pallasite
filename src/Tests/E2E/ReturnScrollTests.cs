using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Storage;
using Pallasite.API.Packets.Market;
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
        (await server.ReadAsync(() => SocketsOf(player))).Should().Equal([new[] { PlayerEntity.ScrollMarkSign, mark.Item1, mark.Item2 }], (a, b) => a.SequenceEqual(b), "it stays in the bag, marked");
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        using (var scope = server.Services.CreateScope())
        {
            var scrollId = await server.ReadAsync(() => player.Inventory.Items.Single(PlayerEntity.IsMarked).Id);
            var trail = await scope.ServiceProvider.GetRequiredService<IMovementRepository>().GetItemTrailAsync(scrollId, token: ct);
            trail[^1].Reason.Should().Be((short)MoveReason.ReturnScrollMarked, "the log tells the mark from an upgrade");
        }

        // the mark is the item's: it is there after the player leaves and comes back
        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Regresso") is null), "he left the world", ct);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        var (bot2, _) = await server.EnterGameAsync("regresso", "Regresso", ct);
        await using var _b = bot2;
        player = (PlayerEntity)server.Player("Regresso");
        (await server.ReadAsync(() => SocketsOf(player))).Should().Equal([new[] { PlayerEntity.ScrollMarkSign, mark.Item1, mark.Item2 }], (a, b) => a.SequenceEqual(b));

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

    private static readonly int[] TestMark = [PlayerEntity.ScrollMarkSign, 409600 + 4_000, 896000 + 5_000];

    [Fact]
    public async Task TheMark_GoesIntoTheStorageAndComesOutWithTheScrollAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        server.Services.GetRequiredService<GameEventManager>().RegisterNpcClickEvent("E2E storage of the mark", TestServer.WildDog, (p, vid) =>
        {
            if (p is PlayerEntity player && player.Map?.GetEntity(vid) is { } npc) player.Storage.Open(player, npc);
            return Task.CompletedTask;
        }, p => p.Name is "CofreMarca");
        var (bot, _) = await server.EnterGameAsync("cofremarca", "CofreMarca", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("CofreMarca");
        var scroll = await server.GiveItemAsync(player, TestServer.ReturnScroll, i => i.Sockets = [.. TestMark]);
        var keeper = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == keeper.Vid, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ClickNpc { Vid = keeper.Vid }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == "ShowMeSafeboxPassword", HeadlessClient.DefaultTimeout, ct);
        await bot.ChatAsync("/safebox_password 000000", ct);
        await bot.WaitForAsync<SafeboxSize>(s => s.WindowSize == 9, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new SafeboxCheckin { StoragePosition = 5, Window = WindowType.INVENTORY, Position = (ushort)scroll.Position }, ct);
        var inside = await bot.WaitForAsync<SafeboxSetItem>(i => i.Position == 5 && i.ItemId == TestServer.ReturnScroll, HeadlessClient.DefaultTimeout, ct);
        inside.Sockets.Should().Equal(TestMark, "the storage keeps the sockets of the item");
        await bot.SendAsync(new SafeboxCheckout { StoragePosition = 5, Window = WindowType.INVENTORY, Position = 3 }, ct);
        await bot.WaitForAsync<SafeboxDelItem>(d => d.Position == 5, HeadlessClient.DefaultTimeout, ct);
        await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.ReturnScroll, HeadlessClient.DefaultTimeout, ct);
        await bot.SyncAsync(ct);

        await server.OnTheTickAsync(() => PlayerEntity.IsMarked(player.Inventory.Items.Single(i => i.ItemId == TestServer.ReturnScroll)).Should().BeTrue());
        await server.OnTheTickAsync(() => player.Inventory.Items.Single(i => i.ItemId == TestServer.ReturnScroll).Sockets.Should().Equal(TestMark));
    }

    [Fact]
    public async Task TheMark_GoesThroughTheMarketToTheBuyerAsync()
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
        var (seller, _) = await server.EnterGameAsync("vendedormarca", "VendedorMarca", ct);
        await using var _s = seller;
        var (buyer, _) = await server.EnterGameAsync("compradormarca", "CompradorMarca", ct);
        await using var _b = buyer;
        var sellerEntity = server.Player("VendedorMarca");
        var buyerEntity = server.Player("CompradorMarca");
        await server.OnTheTickAsync(() =>
        {
            sellerEntity.Player.Gold = 100_000;
            buyerEntity.Player.Gold = 1_000_000;
        });
        var scroll = await server.GiveItemAsync(sellerEntity, TestServer.ReturnScroll, i => i.Sockets = [.. TestMark]);

        await seller.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = $"/market_sell {scroll.Position} 100000 1" }, ct);
        uint number = 0;
        await TestServer.WaitUntilAsync(async () =>
        {
            using var scope = server.Services.CreateScope();
            number = await scope.ServiceProvider.GetRequiredService<GameDbContext>().MarketListings.Select(x => x.Number).FirstOrDefaultAsync(ct);
            return number != 0;
        }, "the listing is written", ct);
        await buyer.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = $"/market_buy {number} 100000" }, ct);
        await server.WaitOnTheTickAsync(() => buyerEntity.Inventory.Items.Any(i => i.ItemId == TestServer.ReturnScroll), "the scroll is the buyer's", ct);

        await server.OnTheTickAsync(() => buyerEntity.Inventory.Items.Single(i => i.ItemId == TestServer.ReturnScroll).Sockets.Should().Equal(TestMark, "the mark went with the item"));
    }

    [Fact]
    public async Task AMapThatCannotBeEntered_RefusesTheReturn_AndTheScrollAndItsMarkStayAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { RemoteMaps = ["remote_a"] };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("fechado", "Fechado", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Fechado");
        // a mark on a map of another process: nobody serves it here, so there is no journey
        int[] mark = [PlayerEntity.ScrollMarkSign, 819200 + 1_000, 896000 + 1_000];
        var scroll = await server.GiveItemAsync(player, TestServer.ReturnScroll, i => i.Sockets = [.. mark]);
        await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.ReturnScroll, HeadlessClient.DefaultTimeout, ct);
        var use = new ItemUse { Window = scroll.Window, Position = (ushort)scroll.Position };

        await bot.SendAsync(use, ct);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Travel.CannotTravel.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        await AssertKeptAsync(server, player, mark);

        // and the same map closed after the mark
        server.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Pallasite.Game.Extensions.GameOptions>>().Value.Maps.Closed.Add("remote_a");
        await bot.SendAsync(use, ct);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Travel.MapClosed.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        await AssertKeptAsync(server, player, mark);
    }

    private static async Task AssertKeptAsync(TestServer server, PlayerEntity player, int[] mark)
    {
        var after = (Scrolls: 0, Sockets: new int[3], Warping: true);
        await server.OnTheTickAsync(() => after = (player.Inventory.Items.Count(i => i.ItemId == TestServer.ReturnScroll),
            (int[])player.Inventory.Items.Single(i => i.ItemId == TestServer.ReturnScroll).Sockets.Clone(), player.WarpTo is not null));
        after.Scrolls.Should().Be(1, "not used up");
        after.Sockets.Should().Equal(mark, "the mark is kept");
        after.Warping.Should().BeFalse("no journey began");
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

        // sockets a table or a client could put there: without the sign they are no mark, and they are not written over: told, and nothing changes
        var plain = await GiveAsync(server, bot, player, i => i.Sockets = [1, 7, 7], ct);
        await UseAsync(bot, plain, ct);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Items.ScrollCannotMark.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        var kept = new int[3];
        await server.OnTheTickAsync(() => kept = (int[])player.Inventory.Items.Single(i => i.ItemId == TestServer.ReturnScroll).Sockets.Clone());
        kept.Should().Equal(1, 7, 7);

        // a clean scroll takes a mark
        var clean = await server.GiveItemAsync(player, TestServer.ReturnScroll);
        await bot.SendAsync(new ItemUse { Window = clean.Window, Position = (ushort)clean.Position }, ct);
        await WaitMarkedAsync(server, player, 1, ct);

        // a mark whose place is on no map of this world: told, cleared, the scroll stays
        var gone = await server.GiveItemAsync(player, TestServer.ReturnScroll, i => i.Sockets = [PlayerEntity.ScrollMarkSign, 2_000_000_000, 2_000_000_000]);
        await bot.SendAsync(new ItemUse { Window = gone.Window, Position = (ushort)gone.Position }, ct);
        await bot.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Items.ScrollMarkGone.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        var left = (Marked: 0, Scrolls: 0);
        await server.OnTheTickAsync(() => left = (player.Inventory.Items.Count(PlayerEntity.IsMarked), player.Inventory.Items.Count(i => i.ItemId == TestServer.ReturnScroll)));
        left.Should().Be((1, 3), "only the clean one is marked; the cleared one is plain again, the forged one is as it was, and nothing was used up");
    }
}

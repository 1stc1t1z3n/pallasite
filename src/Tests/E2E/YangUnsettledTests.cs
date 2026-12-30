using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The session ends when the outcome of a yang write is not known in time (a unit held open, and a wait of one second)</summary>
public sealed class YangUnsettledTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task APickupThatWaitsTooLong_EndsTheSession_AndThePileIsPickedUpOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, player, gold) = await RicoAsync(server, ct);
        await using var _ = bot;
        await server.OnTheTickAsync(() => player.Map!.AddGroundItem(new ItemInstance { ItemId = 1 }, player.PositionX, player.PositionY, 1000));
        var pile = await bot.WaitForAsync<GroundItemAdd>(g => g.ItemId == 1, Timeout, ct);

        await server.OnTheTickAsync(player.BeginYang);
        var busy = bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Market.Busy.Format(Language.Pt), Timeout, ct);
        await bot.SendAsync(new ItemDrop { Gold = 500 }, ct); // a drop does not wait: it is refused, and nothing moves
        await busy;
        await bot.SendAsync(new ItemPickup { Vid = pile.Vid }, ct);

        await server.WaitOnTheTickAsync(() => server.World.GetPlayer("Rico") is null, "the session ends", ct);
        var (again, back, had) = await RicoAsync(server, ct);
        await using var __ = again;
        had.Should().Be(gold, "nothing was dropped and nothing picked up");
        var still = await again.WaitForAsync<GroundItemAdd>(g => g.ItemId == 1, Timeout, ct);
        still.Vid.Should().Be(pile.Vid, "the one pile, still on the ground");
        await again.SendAsync(new ItemPickup { Vid = still.Vid }, ct);
        await server.WaitOnTheTickAsync(() => back.GetPoint(EPoint.GOLD) == gold + 1000, "picked up once", ct);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AWarpOrALogoutThatWaitsTooLong_EndsTheSession_WithNoWarpAsync(bool warp)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, player, gold) = await RicoAsync(server, ct);
        await using var _ = bot;
        var x = player.PositionX;

        await server.OnTheTickAsync(() =>
        {
            player.BeginYang();
            if (warp) player.Teleport(player.PositionX + 3000, player.PositionY);
        });
        if (!warp) await bot.DisposeAsync();

        await server.WaitOnTheTickAsync(() => server.World.GetPlayer("Rico") is null, "the session ends", ct);
        if (warp) bot.PacketLog.Should().NotContain(e => e.Packet is Warp);
        var (again, back, had) = await RicoAsync(server, ct); // the account is free: the logout ran all its steps
        await using var __ = again;
        had.Should().Be(gold);
        back.PositionX.Should().Be(x);
    }

    private static async Task<(HeadlessClient Bot, PlayerEntity Player, uint Gold)> RicoAsync(TestServer server, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync("rico", "Rico", ct);
        var player = (PlayerEntity)server.Player("Rico");
        var gold = await server.ReadAsync(() =>
        {
            player.YangWaitSeconds = 1;
            return player.GetPoint(EPoint.GOLD);
        });
        return (bot, player, gold);
    }
}

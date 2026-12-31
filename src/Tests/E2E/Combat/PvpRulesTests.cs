using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>S2-53: who may be challenged, refusing, the wait per target, and what ends a duel (docs/design/combat/pvp-duels.md)</summary>
public sealed class PvpRulesTests(TestServer server) : IClassFixture<TestServer>
{
    private async Task<(HeadlessClient Red, HeadlessClient Blue, IPlayerEntity RedPlayer, IPlayerEntity BluePlayer)>
        PairAsync(string tag, CancellationToken ct)
    {
        var (red, _) = await server.EnterGameAsync("pr" + tag, "Pr" + tag, ct);
        var (blue, _) = await server.EnterGameAsync("pb" + tag, "Pb" + tag, ct);
        return (red, blue, server.Player("Pr" + tag), server.Player("Pb" + tag));
    }

    private static Task<ChatOutcoming> WaitToldAsync(HeadlessClient bot, IPlayerEntity reader, Text text, string name,
        CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.Message == text.Format(reader.Language, name),
            HeadlessClient.DefaultTimeout, ct);

    private static async Task StartDuelAsync(HeadlessClient red, HeadlessClient blue, string redName, string blueName,
        CancellationToken ct)
    {
        await red.ChatAsync("/pvp " + blueName, ct);
        await blue.WaitForAsync<Pvp>(p => p.Mode == 1, HeadlessClient.DefaultTimeout, ct);
        await blue.ChatAsync("/pvp " + redName, ct);
        await red.WaitForAsync<Pvp>(p => p.Mode == 2, HeadlessClient.DefaultTimeout, ct);
    }

    [Fact]
    public async Task Challenge_OfAPlayerFarAway_IsRefusedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (red, blue, redPlayer, bluePlayer) = await PairAsync("1", ct);
        await using var _ = red;
        await using var __ = blue;
        await server.OnTheTickAsync(() => ((PlayerEntity)bluePlayer).PositionX += Entity.VIEW_DISTANCE + 100);

        await red.ChatAsync("/pvp Pb1", ct);

        await WaitToldAsync(red, redPlayer, Texts.Duels.TooFar, "Pb1", ct);
        await blue.SyncAsync(ct);
        blue.PacketLog.Select(p => p.Packet).OfType<Pvp>().Should().BeEmpty();
    }

    [Fact]
    public async Task Refusal_TellsTheChallenger_AndNoHitLandsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (red, blue, redPlayer, bluePlayer) = await PairAsync("2", ct);
        await using var _ = red;
        await using var __ = blue;
        var health = bluePlayer.Health;
        await red.ChatAsync("/pvp Pb2", ct);
        await blue.WaitForAsync<Pvp>(p => p.Mode == 1, HeadlessClient.DefaultTimeout, ct);

        await blue.ChatAsync("/pvp_refuse Pr2", ct);

        await red.WaitForAsync<Pvp>(p => p.Mode == 0, HeadlessClient.DefaultTimeout, ct);
        await WaitToldAsync(red, redPlayer, Texts.Duels.Refused, "Pb2", ct);
        await red.SendAsync(new Attack { Vid = bluePlayer.Vid }, ct);
        await red.SyncAsync(ct);
        bluePlayer.Health.Should().Be(health);

        // asked again at once: the pause of the asker holds
        await red.ChatAsync("/pvp Pb2", ct);
        await WaitToldAsync(red, redPlayer, Texts.Duels.AskerBusy, "", ct);
    }

    [Fact]
    public async Task Blocked_NobodyCanChallenge_AndTheAskerIsToldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (red, blue, redPlayer, bluePlayer) = await PairAsync("7", ct);
        await using var _ = red;
        await using var __ = blue;

        await blue.ChatAsync("/pvp_block on", ct);
        await WaitToldAsync(blue, bluePlayer, Texts.Duels.BlockOn, "", ct);
        await red.ChatAsync("/pvp Pb7", ct);

        await WaitToldAsync(red, redPlayer, Texts.Duels.Blocked, "Pb7", ct);
        await Task.Delay(TimeSpan.FromMilliseconds(2200), ct); // the block changes once per pace
        await blue.ChatAsync("/pvp_block off", ct);
        await WaitToldAsync(blue, bluePlayer, Texts.Duels.BlockOff, "", ct);
    }

    [Fact]
    public async Task Duel_EndsWhenOneLogsOutAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (red, blue, _, _) = await PairAsync("3", ct);
        await using var _ = red;
        await StartDuelAsync(red, blue, "Pr3", "Pb3", ct);

        await blue.DisposeAsync();

        await red.WaitForAsync<Pvp>(p => p.Mode == 0, HeadlessClient.DefaultTimeout, ct);
    }

    [Fact]
    public async Task Duel_EndsWhenOneWarpsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (red, blue, _, bluePlayer) = await PairAsync("4", ct);
        await using var _ = red;
        await using var __ = blue;
        await StartDuelAsync(red, blue, "Pr4", "Pb4", ct);

        await server.OnTheTickAsync(() => ((PlayerEntity)bluePlayer).Teleport(TestServer.StartX + 3000,
            TestServer.StartY + 2000));

        await red.WaitForAsync<Pvp>(p => p.Mode == 0, HeadlessClient.DefaultTimeout, ct);
    }

    [Fact]
    public async Task Duel_GoesOn_WhenSomebodyElseKillsOneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (red, blue, _, bluePlayer) = await PairAsync("5", ct);
        await using var _ = red;
        await using var __ = blue;
        await StartDuelAsync(red, blue, "Pr5", "Pb5", ct);

        await server.OnTheTickAsync(() => ((PlayerEntity)bluePlayer).Die()); // a death by nobody: no killer
        await red.SyncAsync(ct);

        red.PacketLog.Select(p => p.Packet).OfType<Pvp>().Should().NotContain(p => p.Mode == 0 || p.Mode == 3);
    }
}

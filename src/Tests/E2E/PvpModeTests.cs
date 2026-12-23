using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The PvP modes with three bots of one kingdom on a map of their kingdom (docs/design/pvp-modes.md)</summary>
public sealed class PvpModeTests
{
    private static async Task<TestServer> StartAsync()
    {
        var server = new TestServer { GameSettings = o => o.Pvp.Modes = true };
        await server.InitializeAsync();
        return server;
    }

    private static Task GrownAsync(TestServer server, params IPlayerEntity[] players) =>
        server.OnTheTickAsync(() =>
        {
            foreach (var player in players) player.Player.Level = 50; // the test data's experience table stops before
        });

    [Fact]
    public async Task Free_HitsAPeacefulOne_IsMarked_AThirdHitsAndKillsIt_ForNoAlignmentAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var (free, _) = await server.EnterGameAsync("modo1", "Modo1", ct);
        await using var _1 = free;
        var (peaceful, _) = await server.EnterGameAsync("modo2", "Modo2", ct);
        await using var _2 = peaceful;
        var (third, _) = await server.EnterGameAsync("modo3", "Modo3", ct);
        await using var _3 = third;
        var (a, b, c) = (server.Player("Modo1"), server.Player("Modo2"), server.Player("Modo3"));
        (a.Empire, b.Empire, c.Empire).Should().Be((a.Empire, a.Empire, a.Empire));
        await GrownAsync(server, a, b, c);
        var health = b.Health;

        // peaceful: no hit on one of the kingdom
        await free.SendAsync(new Attack { Vid = b.Vid }, ct);
        await free.SyncAsync(ct);
        b.Health.Should().Be(health);

        await free.ChatAsync("/pkmode 2", ct);
        await peaceful.WaitForAsync<CharacterUpdate>(u => u.Vid == a.Vid && u.PvpMode == EPvpMode.FREE,
            HeadlessClient.DefaultTimeout, ct);
        var hit = await free.AttackAsync(b.Vid, ct);

        hit.Damage.Should().BePositive();
        await third.WaitForAsync<CharacterUpdate>(u => u.Vid == a.Vid && u.State == ESpawnStateFlags.HOSTILE_PV_P,
            HeadlessClient.DefaultTimeout, ct);

        // the third, peaceful, hits the marked one and kills it: the death costs it nothing
        await server.OnTheTickAsync(() => a.Health = 1);
        var kill = await third.AttackAsync(a.Vid, ct);
        kill.Damage.Should().BePositive();
        await third.WaitForAsync<CharacterDead>(d => d.Vid == a.Vid, HeadlessClient.DefaultTimeout, ct);
        c.Alignment.Should().Be(0);
        a.Marked.Should().BeFalse();
    }

    [Fact]
    public async Task BelowTheLevel_IsProtectedAtHome_AndCannotChangeTheModeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var (low, _) = await server.EnterGameAsync("modo4", "Modo4", ct);
        await using var _1 = low;
        var (free, _) = await server.EnterGameAsync("modo5", "Modo5", ct);
        await using var _2 = free;
        var (l, f) = (server.Player("Modo4"), server.Player("Modo5"));
        await GrownAsync(server, f);
        await free.ChatAsync("/pkmode 2", ct);
        await free.WaitForAsync<CharacterUpdate>(u => u.Vid == f.Vid && u.PvpMode == EPvpMode.FREE,
            HeadlessClient.DefaultTimeout, ct);

        await low.ChatAsync("/pkmode 2", ct);
        await low.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.PvpModes.TooLow.Format(l.Language, 30),
            HeadlessClient.DefaultTimeout, ct);
        l.PvpMode.Should().Be(EPvpMode.PROTECTED);

        var health = l.Health;
        await free.SendAsync(new Attack { Vid = l.Vid }, ct);
        await free.SyncAsync(ct);
        l.Health.Should().Be(health);
        f.Marked.Should().BeFalse();
    }
}

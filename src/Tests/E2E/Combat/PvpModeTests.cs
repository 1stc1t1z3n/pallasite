using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The PvP modes with three bots of one kingdom on a map of their kingdom (docs/design/combat/pvp-modes.md)</summary>
public sealed class PvpModeTests
{
    private static async Task<TestServer> StartAsync(Action<Pallasite.Game.Extensions.PvpOptions>? more = null)
    {
        var server = new TestServer
        {
            GameSettings = o =>
            {
                o.Pvp.Modes = true;
                more?.Invoke(o.Pvp);
            }
        };
        await server.InitializeAsync();
        return server;
    }

    /// <summary>The first marks itself by a hit on the second, both grown and of one kingdom, the first free</summary>
    private static async Task MarkAsync(TestServer server, HeadlessClient bot, IPlayerEntity attacker, IPlayerEntity victim,
        CancellationToken ct)
    {
        await GrownAsync(server, attacker, victim);
        await bot.ChatAsync("/pkmode 2", ct);
        await bot.WaitForAsync<CharacterUpdate>(u => u.Vid == attacker.Vid && u.PvpMode == EPvpMode.FREE,
            HeadlessClient.DefaultTimeout, ct);
        await bot.AttackAsync(victim.Vid, ct);
        await bot.WaitForAsync<CharacterUpdate>(u => u.Vid == attacker.Vid && u.State == ESpawnStateFlags.HOSTILE_PV_P,
            HeadlessClient.DefaultTimeout, ct);
    }

    [Fact]
    public async Task TheMark_GoesThroughAPortalAndARelog_TheModeDoesNotAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var (free, _) = await server.EnterGameAsync("modo6", "Modo6", ct);
        var (victim, _) = await server.EnterGameAsync("modo7", "Modo7", ct);
        await using var _2 = victim;
        await MarkAsync(server, free, server.Player("Modo6"), server.Player("Modo7"), ct);

        var marked = (Pallasite.Game.World.Entities.PlayerEntity)server.Player("Modo6");
        await server.OnTheTickAsync(() => marked.Teleport(TestServer.StartX + 3000, TestServer.StartY + 2000));
        await server.FollowWarpAsync("modo6", free, "Modo6", ct);
        await free.WaitForAsync<CharacterUpdate>(u => u.State == ESpawnStateFlags.HOSTILE_PV_P, HeadlessClient.DefaultTimeout, ct);
        server.Player("Modo6").Marked.Should().BeTrue("the portal keeps what is left of it");
        server.Player("Modo6").PvpMode.Should().Be(EPvpMode.PEACEFUL);

        await free.DisposeAsync();
        var (again, _) = await server.EnterGameAsync("modo6", "Modo6", ct);
        await using var _1 = again;
        await again.WaitForAsync<CharacterUpdate>(u => u.State == ESpawnStateFlags.HOSTILE_PV_P, HeadlessClient.DefaultTimeout, ct);
        server.Player("Modo6").Marked.Should().BeTrue("and so does a relog");
    }

    [Fact]
    public async Task TheMark_ThatEndedWhileAway_IsGoneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(o => o.MarkSeconds = 2);
        var (free, _) = await server.EnterGameAsync("modo8", "Modo8", ct);
        var (victim, _) = await server.EnterGameAsync("modo9", "Modo9", ct);
        await using var _2 = victim;
        await MarkAsync(server, free, server.Player("Modo8"), server.Player("Modo9"), ct);

        await free.ChatAsync("/logout", ct);
        await server.WaitForTheSessionToEndAsync("modo8", ct);
        await free.DisposeAsync();
        await Task.Delay(TimeSpan.FromSeconds(2.5), ct);
        var (again, _) = await server.EnterGameAsync("modo8", "Modo8", ct);
        await using var _1 = again;
        await again.SyncAsync(ct);
        server.Player("Modo8").Marked.Should().BeFalse();
    }

    [Fact]
    public async Task TheEndOfTheProtection_IsSentAtTheLevelUpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(o => o.ProtectBelowLevel = 3);
        var (bot, _) = await server.EnterGameAsync("modo10", "Modo10", ct);
        await using var _1 = bot;
        var player = server.Player("Modo10");
        await server.OnTheTickAsync(() => player.SetPoint(EPoint.LEVEL, 2));
        player.PvpMode.Should().Be(EPvpMode.PROTECTED);

        await server.OnTheTickAsync(() => player.AddPoint(EPoint.LEVEL, 1));

        await bot.WaitForAsync<CharacterUpdate>(u => u.Vid == player.Vid && u.Level == 3 && u.PvpMode == EPvpMode.PEACEFUL,
            HeadlessClient.DefaultTimeout, ct);
    }

    private static Task GrownAsync(TestServer server, params IPlayerEntity[] players) =>
        server.OnTheTickAsync(() =>
        {
            foreach (var player in players)
            {
                player.Player.Level = 50; // the test data's experience table stops before: the level as it would be, and its mode
                ((PlayerEntity)player).RefreshPvpMode();
            }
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
        await server.OnTheTickAsync(() => (a.Empire, b.Empire, c.Empire).Should().Be((a.Empire, a.Empire, a.Empire)));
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
        await low.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.PvpModes.TooLow.Format(l.Language, 15),
            HeadlessClient.DefaultTimeout, ct);
        l.PvpMode.Should().Be(EPvpMode.PROTECTED);

        var health = l.Health;
        await free.SendAsync(new Attack { Vid = l.Vid }, ct);
        await free.SyncAsync(ct);
        l.Health.Should().Be(health);
        f.Marked.Should().BeFalse();
    }
}

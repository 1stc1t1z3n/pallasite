using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.Commands;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// The restart after a death waits (Game:Restart: 10 s here, 7 s in town) and says how long is left; leaving the game
/// dead counts as restarting on the spot (DeadLogoutTests: the wait goes on).
/// </summary>
public sealed class RestartTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task ARestartTooSoon_IsRefusedWithTheSecondsLeft_ThenGoesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("caido", "Caido", ct);
        await using var _ = bot;
        var player = server.Player("Caido");
        await KillAsync(player);

        await bot.ChatAsync("/restart_town", ct);
        // the seconds left, in the player's language
        var refused = await bot.WaitForAsync<ChatOutcoming>(c => c.Message.Contains("segundos", StringComparison.Ordinal) ||
            c.Message.Contains("seconds", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
        refused.Message.Should().MatchRegex("[1-7]");
        player.Dead.Should().BeTrue();

        await Task.Delay(TimeSpan.FromSeconds(7), ct);
        await bot.ChatAsync("/restart_town", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(!player.Dead), "the restart after the wait", ct);
    }

    private Task KillAsync(IPlayerEntity player) => server.OnTheTickAsync(() => new KillCommand().ExecuteAsync(
        new CommandContext<KillCommandOptions>(player, new KillCommandOptions { Player = player.Name })));
}

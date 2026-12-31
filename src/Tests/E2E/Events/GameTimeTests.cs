using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace E2E;

public sealed class GameTimeTests
{
    // the end of a timed item is a unix time of the server's clock: the client counts down on the same one
    [Fact]
    public async Task TheClientsClock_FollowsTheServers_FromEnteringTheGameAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var ahead = new ClockAhead(TimeSpan.FromDays(400)); // the client's is 400 days behind the server's
        await using var server = new TestServer { ReplaceServices = s => s.AddSingleton<TimeProvider>(ahead) };
        await server.InitializeAsync();

        var (bot, _) = await server.EnterGameAsync("relogio", "Atrasado", ct);
        await using var client = bot;

        bot.ServerNow.Should().BeCloseTo(ahead.GetUtcNow(), TimeSpan.FromSeconds(5));
        bot.ServerNow.Should().BeAfter(bot.Clock.GetUtcNow().AddDays(399));
    }

    private sealed class ClockAhead(TimeSpan by) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + by;
    }
}

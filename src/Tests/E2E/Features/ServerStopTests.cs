using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Features;
using Pallasite.Game.Features;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>ADR-001 at the end of the server: the players who are in the game leave it after the last tick, and still one at a time</summary>
public sealed class ServerStopTests
{
    private sealed class Leaving : IFeature
    {
        public static string Id => "leaving";
        public static void Configure(IFeatureBuilder feature) => feature.Add<Listener>();
    }

    private sealed class Listener : IOn<PlayerLeft>
    {
        private int _inside, _most, _left;
        public (int Left, int Most) Seen => (_left, _most);

        public void On(in PlayerLeft e)
        {
            var now = Interlocked.Increment(ref _inside);
            if (now > Volatile.Read(ref _most)) Volatile.Write(ref _most, now);
            Thread.Sleep(30); // room for another one to come in
            Interlocked.Decrement(ref _inside);
            Interlocked.Increment(ref _left);
        }
    }

    [Fact]
    public async Task TheStop_TakesThePlayersOutOfTheWorld_OneAtATimeAsync()
    {
        const int players = 6;
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Configuration = new Dictionary<string, string?> { ["Features:leaving:Enabled"] = "true" },
            ReplaceServices = services => services.AddFeature<Leaving>()
        };
        await server.InitializeAsync();
        var bots = new List<HeadlessClient>();
        try
        {
            for (var i = 0; i < players; i++) bots.Add((await server.EnterGameAsync($"fecho{i}", $"Fecho{i}", ct)).Item1);
            var listener = server.Services.GetRequiredService<Listener>();

            await server.RestartAsync();

            listener.Seen.Should().Be((players, 1));
        }
        finally
        {
            foreach (var bot in bots) await bot.DisposeAsync();
        }
    }
}

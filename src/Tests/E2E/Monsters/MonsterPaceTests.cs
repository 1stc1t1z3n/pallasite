using System.Diagnostics;
using AwesomeAssertions;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The classic's pace in a real fight: a bot next to a dog is hit at most once in every two seconds (at attack speed 100), not at the pace of its motion alone</summary>
public sealed class MonsterPaceTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task ABotNextToADog_IsHitNoOftenerThanEveryTwoSecondsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("ritmo", "Ritmo", ct);
        await using var _b = bot;
        var player = server.Player("Ritmo");
        await server.OnTheTickAsync(() => player.Health = int.MaxValue);
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() => dog.Target = player);

        await bot.WaitForAsync<DamageInfo>(d => d.Vid == player.Vid, HeadlessClient.DefaultTimeout, ct);
        var clock = Stopwatch.StartNew();
        var blows = 0;
        while (clock.Elapsed < TimeSpan.FromSeconds(6))
        {
            try
            {
                await bot.WaitForAsync<DamageInfo>(d => d.Vid == player.Vid, TimeSpan.FromSeconds(6) - clock.Elapsed, ct);
                blows++;
            }
            catch (TimeoutException)
            {
                break;
            }
        }

        await server.OnTheTickAsync(() => dog.Target = null);
        blows.Should().BeInRange(2, 4, "one every 2 s after the first: 3 in 6 s; the motion's pace alone would give 5 or more");
    }
}

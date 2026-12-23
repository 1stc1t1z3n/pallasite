using AwesomeAssertions;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Xunit;

namespace E2E;

/// <summary>The horse, piece 2a: the client's key mounts, the one who stands near sees the number come and go</summary>
public class HorseTests
{
    [Fact]
    public async Task WhoMounts_IsSeenWithTheNumberOfHisHorse_ByAnother_AndOnFootAgainWhenHeGetsOffAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("horse1", "Horse1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("horse2", "Horse2", ct);
        await using var _b = b;
        var vid = server.Player("Horse1").Vid;
        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player("Horse1")).GiveHorse(25));

        var comes = b.WaitForAsync<CharacterUpdate>(p => p.Vid == vid && p.MountVnum == 20107u, TimeSpan.FromSeconds(15), ct);
        var state = a.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("horse_state 2", StringComparison.Ordinal), TimeSpan.FromSeconds(15), ct);
        await a.ChatAsync("/user_horse_ride", ct);
        await comes;
        await state;

        var goes = b.WaitForAsync<CharacterUpdate>(p => p.Vid == vid && p.MountVnum == 0u, TimeSpan.FromSeconds(15), ct);
        await a.ChatAsync("/user_horse_ride", ct); // in the saddle the key gets him off
        await goes;
        ((PlayerEntity)server.Player("Horse1")).MountVnum.Should().Be(0u);
    }
}

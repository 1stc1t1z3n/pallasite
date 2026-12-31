using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Features;
using Pallasite.Game.Matches;
using Pallasite.Game.World.Entities;
using Xunit;

namespace E2E;

/// <summary>Two players in an arena match: the second stun on one of them lasts half as long and the third does nothing</summary>
public sealed class ArenaStunTests
{
    private static readonly ArenaSite Site = new(TestServer.MapName, [(800, 800), (802, 800)], [(810, 800), (812, 800)]);

    [Fact]
    public async Task InAMatch_TheSecondStunIsHalf_AndTheThirdDoesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("stun1", "Stun1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("stun2", "Stun2", ct);
        await using var _b = b;
        var service = server.Services.GetRequiredService<ArenaService>();
        var registry = server.Services.GetRequiredService<MatchRegistry>();
        uint idA = 0, idB = 0;
        var result = default(MatchStartResult);
        await server.OnTheTickAsync(() =>
        {
            (idA, idB) = (server.Player("Stun1").Player.Id, server.Player("Stun2").Player.Id);
            result = service.TryStart([idA], [idB], 20, Site);
        });
        result.Started.Should().BeTrue($"{result.Why}");
        await Task.WhenAll(server.FollowWarpAsync("stun1", a, "Stun1", ct), server.FollowWarpAsync("stun2", b, "Stun2", ct));
        var victim = (PlayerEntity)server.Player("Stun2");
        await TestServer.WaitUntilAsync(async () =>
        {
            var inRound = false;
            await server.OnTheTickAsync(() => inRound = registry.Of(idA)!.State == MatchState.Round);
            return inRound;
        }, "the first round", TimeSpan.FromSeconds(30), ct);

        var left = new List<TimeSpan>();
        await server.OnTheTickAsync(() =>
        {
            for (var i = 0; i < 3; i++)
            {
                victim.RemoveBadStatus();
                victim.StartStun(TimeSpan.FromSeconds(20));
                left.Add(victim.StunLeft);
            }
        });

        left[0].Should().Be(TimeSpan.FromSeconds(20));
        left[1].Should().Be(TimeSpan.FromSeconds(10));
        left[2].Should().Be(TimeSpan.Zero, "the third stun inside 10 seconds does nothing");
    }
}

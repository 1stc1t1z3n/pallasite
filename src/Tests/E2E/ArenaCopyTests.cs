using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Features;
using Pallasite.API.Game.Types.Combat;
using Pallasite.Game.Matches;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>AR-02: two players are put in the copy of the arena map, a round is played, the dead one stands up for the next, and both come out at the exit</summary>
public sealed class ArenaCopyTests
{
    // the cells of the corner (409600, 896000), as the dungeons' entries: two points for each team
    private static readonly ArenaSite Site = new(TestServer.MapName, [(800, 800), (802, 800)], [(810, 800), (812, 800)]);
    private const int EXIT_X = TestServer.StartX, EXIT_Y = TestServer.StartY;

    [Fact]
    public async Task TwoPlayersMeetInTheCopy_TheDeadStandsUpForTheNextRound_AndBothLeaveByTheExitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("arena1", "Arena1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("arena2", "Arena2", ct);
        await using var _b = b;
        var service = server.Services.GetRequiredService<ArenaService>();
        var matches = server.Services.GetRequiredService<MatchManager>();
        var registry = server.Services.GetRequiredService<MatchRegistry>();
        uint idA = 0, idB = 0;
        var result = default(MatchStartResult);
        await server.OnTheTickAsync(() =>
        {
            (idA, idB) = (server.Player("Arena1").Player.Id, server.Player("Arena2").Player.Id);
            result = service.TryStart([idA], [idB], 20, Site);
        });
        result.Started.Should().BeTrue($"{result.Why}");

        await Task.WhenAll(server.FollowWarpAsync("arena1", a, "Arena1", ct), server.FollowWarpAsync("arena2", b, "Arena2", ct));
        var (pa, pb) = ((PlayerEntity)server.Player("Arena1"), (PlayerEntity)server.Player("Arena2"));
        pa.SpawnedOn.Should().BeSameAs(pb.SpawnedOn);
        ((Pallasite.Game.World.Map)pa.SpawnedOn!).IsCopy.Should().BeTrue();
        (pa.PositionX, pa.PositionY).Should().Be((409600 + 80_000, 896000 + 80_000));
        (pb.PositionX, pb.PositionY).Should().Be((409600 + 81_000, 896000 + 80_000));

        // the round begins after the countdown
        Match match = null!;
        await TestServer.WaitUntilAsync(async () =>
        {
            await server.OnTheTickAsync(() => match = registry.Of(idA)!);
            return match.State == MatchState.Round;
        }, "the first round", TimeSpan.FromSeconds(30), ct);

        // one dies: the round ends, and the next one finds him up, with all his life, at his start point
        await server.OnTheTickAsync(() => pb.Damage(pa, EDamageType.NORMAL, int.MaxValue));
        await TestServer.WaitUntilAsync(async () =>
        {
            var ready = false;
            await server.OnTheTickAsync(() => ready = match.Round == 2 && match.State == MatchState.Countdown && !pb.Dead);
            return ready;
        }, "the second round, with the dead one up", TimeSpan.FromSeconds(40), ct);
        pb.Health.Should().Be(pb.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.MAX_HP));
        (pb.PositionX, pb.PositionY).Should().Be((409600 + 81_000, 896000 + 80_000));

        // one leaves and comes out at once; the match ends, and the other comes out when it closes (here: the server stops it)
        await server.OnTheTickAsync(() => matches.Leave(idB, matches.Now));
        await server.FollowWarpAsync("arena2", b, "Arena2", ct);
        await server.OnTheTickAsync(() => matches.Stop());
        await server.FollowWarpAsync("arena1", a, "Arena1", ct);
        foreach (var name in new[] { "Arena1", "Arena2" })
        {
            var p = (PlayerEntity)server.Player(name);
            (p.PositionX, p.PositionY).Should().Be((EXIT_X, EXIT_Y), name);
            p.CopyPlace.Should().BeNull(name);
        }

        await TestServer.WaitUntilAsync(async () =>
        {
            var copies = -1;
            await server.OnTheTickAsync(() => copies = ((Pallasite.Game.World.World)server.World).Copies.Count);
            return copies == 0;
        }, "the copy gone", ct);
    }

    [Fact]
    public async Task AStartWithNoSite_OrAPointOutsideTheMap_ChangesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("arena3", "Arena3", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("arena4", "Arena4", ct);
        await using var _b = b;
        var service = server.Services.GetRequiredService<ArenaService>();
        MatchStartResult none = default, outside = default;
        var copies = -1;
        await server.OnTheTickAsync(() =>
        {
            var (x, y) = (server.Player("Arena3").Player.Id, server.Player("Arena4").Player.Id);
            none = service.TryStart([x], [y], 20, null);
            outside = service.TryStart([x], [y], 20, new ArenaSite(TestServer.MapName, [(-5, 800)], [(810, 800)]));
            copies = ((Pallasite.Game.World.World)server.World).Copies.Count;
        });

        none.Started.Should().BeFalse();
        outside.Started.Should().BeFalse();
        copies.Should().Be(0, "no copy was made for a start that stopped");
    }

    [Fact]
    public async Task WhoLogsOutDeadInTheRound_IsOutOfTheMatch_AndComesBackAliveAtTheExit_NotInTheCopyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("arena5", "Arena5", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("arena6", "Arena6", ct);
        await using var _b = b;
        var service = server.Services.GetRequiredService<ArenaService>();
        var registry = server.Services.GetRequiredService<MatchRegistry>();
        uint idA = 0, idB = 0;
        var result = default(MatchStartResult);
        await server.OnTheTickAsync(() =>
        {
            (idA, idB) = (server.Player("Arena5").Player.Id, server.Player("Arena6").Player.Id);
            result = service.TryStart([idA], [idB], 60, Site);
        });
        result.Started.Should().BeTrue();
        await Task.WhenAll(server.FollowWarpAsync("arena5", a, "Arena5", ct), server.FollowWarpAsync("arena6", b, "Arena6", ct));
        var (pa, pb) = ((PlayerEntity)server.Player("Arena5"), (PlayerEntity)server.Player("Arena6"));
        Match match = null!;
        await TestServer.WaitUntilAsync(async () =>
        {
            await server.OnTheTickAsync(() => match = registry.Of(idA)!);
            return match.State == MatchState.Round;
        }, "the first round", TimeSpan.FromSeconds(30), ct);

        // he dies and logs out in the round: he is out of the match, and the next login finds him alive at the exit
        await server.OnTheTickAsync(() => pb.Damage(pa, EDamageType.NORMAL, int.MaxValue));
        await b.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("arena6", ct);
        var (b2, _) = await server.EnterGameAsync("arena6", "Arena6", ct);
        await using var _b2 = b2;
        pb = (PlayerEntity)server.Player("Arena6");
        pb.Dead.Should().BeFalse();
        pb.CopyPlace.Should().BeNull();
        (pb.PositionX, pb.PositionY).Should().Be((EXIT_X, EXIT_Y));
        pb.SpawnedOn.Should().BeSameAs(server.World.GetMapByName(TestServer.MapName), "not in the running round");
        match.Left.Should().Contain(idB);
    }
}

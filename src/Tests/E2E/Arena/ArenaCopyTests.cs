using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Features;
using Pallasite.API.Packets;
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
        await server.OnTheTickAsync(() => pa.LeaveByWill(10).Should().BeTrue());
        pa.CopyPlace.Should().NotBeNull("in the countdown /leave_copy is no way out of a match");
        ((Pallasite.Game.World.Map)pa.SpawnedOn!).IsCopy.Should().BeTrue();
        await server.OnTheTickAsync(() => (pa.PositionX, pa.PositionY).Should().Be((409600 + 80_000, 896000 + 80_000)));
        await server.OnTheTickAsync(() => (pb.PositionX, pb.PositionY).Should().Be((409600 + 81_000, 896000 + 80_000)));

        // the round begins after the countdown
        Match match = null!;
        await TestServer.WaitUntilAsync(async () =>
        {
            await server.OnTheTickAsync(() => match = registry.Of(idA)!);
            return match.State == MatchState.Round;
        }, "the first round", TimeSpan.FromSeconds(30), ct);
        await server.OnTheTickAsync(() => pa.LeaveByWill(10).Should().BeTrue());
        pa.CopyPlace.Should().NotBeNull("/leave_copy is no way out of a match: it is /arena leave");
        // the start of the round put them at their points: the first steps from there are accepted, not put back
        (await a.WalkAsync(cancellationToken: ct)).Should().BeTrue("the first steps in the copy are accepted, not put back");
        (await b.WalkAsync(cancellationToken: ct)).Should().BeTrue();


        // one dies: the round ends, and the next one finds him up, with all his life, at his start point
        // a rule of the place that restarts "here" at another point (a dungeon's, a war's): the round still puts him at his start point
        await server.OnTheTickAsync(() => pb.Restart = pb.Restart with { Here = (409600 + 90_000, 896000 + 90_000) });
        await server.OnTheTickAsync(() => pb.Damage(pa, EDamageType.NORMAL, int.MaxValue));
        await TestServer.WaitUntilAsync(async () =>
        {
            var ready = false;
            await server.OnTheTickAsync(() => ready = match.Round == 2 && match.State == MatchState.Countdown && !pb.Dead);
            return ready;
        }, "the second round, with the dead one up", TimeSpan.FromSeconds(40), ct);
        await server.OnTheTickAsync(() => pb.Health.Should().Be(pb.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.MAX_HP)));
        await server.OnTheTickAsync(() => pa.LeaveByWill(10).Should().BeTrue());
        pa.CopyPlace.Should().NotBeNull("nor between the rounds");
        await server.OnTheTickAsync(() => (pb.PositionX, pb.PositionY).Should().Be((409600 + 81_000, 896000 + 80_000)));
        (await b.WalkAsync(cancellationToken: ct)).Should().BeTrue("the first steps after a revive and a new round are accepted");

        // one leaves and comes out at once; the match ends, and the other comes out when it closes (here: the server stops it)
        // what the match put on him goes with him (poison, a team-mate's blessing), and the life he had at the entry is capped at his maximum now
        var maxHp = await server.ReadAsync(() => pb.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.MAX_HP));
        await server.OnTheTickAsync(() =>
        {
            pb.AddAffect(8, Pallasite.API.Game.Types.Items.EApplyType.NONE, 0, 0, 600, 0, evenIfZero: true);
            pb.SaveAffects(); // the warp reads the affects back from the saves
            pb.CopyPlace!.Brought = pb.NoteBrought(); // he brought a potion: it must stay
            pb.AddAffect(209, Pallasite.API.Game.Types.Items.EApplyType.NONE, 0, 0, 60, 0, evenIfZero: true);
            pb.AddAffect(7, Pallasite.API.Game.Types.Items.EApplyType.NONE, 0, 0, 60, 0, evenIfZero: true);
            pb.CopyPlace!.Restore = (maxHp + 1000, 0);
        });
        await server.OnTheTickAsync(() => matches.Leave(idB, matches.Now));
        await server.FollowWarpAsync("arena2", b, "Arena2", ct);
        var after = (PlayerEntity)server.Player("Arena2"); // the warp made a new entity: the old one has no affects left
        await server.OnTheTickAsync(() => after.HasAffect(8).Should().BeTrue("what he brought stays"));
        await server.OnTheTickAsync(() => after.HasAffect(209).Should().BeFalse("a match leaves nothing behind"));
        await server.OnTheTickAsync(() => after.HasAffect(7).Should().BeFalse("what a team-mate blessed him with goes too"));
        after.Health.Should().Be(maxHp, "the life of the entry never goes above his maximum");
        await server.OnTheTickAsync(() => matches.Stop());
        await server.FollowWarpAsync("arena1", a, "Arena1", ct);
        foreach (var name in new[] { "Arena1", "Arena2" })
        {
            var p = (PlayerEntity)server.Player(name);
            await server.OnTheTickAsync(() => (p.PositionX, p.PositionY).Should().Be((EXIT_X, EXIT_Y), name));
            p.CopyPlace.Should().BeNull(name);
        }
        (await a.WalkAsync(cancellationToken: ct)).Should().BeTrue("the first steps after the exit are accepted");
        (await b.WalkAsync(cancellationToken: ct)).Should().BeTrue();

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
        long hurt = 0;
        await server.OnTheTickAsync(() =>
        {
            (idA, idB) = (server.Player("Arena5").Player.Id, server.Player("Arena6").Player.Id);
            hurt = server.Player("Arena6").Health / 2; // what he has at the entry is what he has at the exit
            server.Player("Arena6").Health = hurt;
            ((PlayerEntity)server.Player("Arena6")).AddAffect(8, Pallasite.API.Game.Types.Items.EApplyType.NONE, 0, 0, 600, 0, evenIfZero: true); // brought
            ((PlayerEntity)server.Player("Arena6")).SaveAffects();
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
        await server.OnTheTickAsync(() =>
        {
            pb.AddAffect(7, Pallasite.API.Game.Types.Items.EApplyType.NONE, 0, 0, 600, 0, evenIfZero: true); // came inside
            pb.SaveAffects();
        });
        await server.OnTheTickAsync(() => pb.Damage(pa, EDamageType.NORMAL, int.MaxValue));
        await b.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("arena6", ct);
        var (b2, _) = await server.EnterGameAsync("arena6", "Arena6", ct);
        await using var _b2 = b2;
        pb = (PlayerEntity)server.Player("Arena6");
        pb.Dead.Should().BeFalse();
        pb.Health.Should().Be(hurt, "the match heals nobody, not even who died in it and left");
        await server.OnTheTickAsync(() => pb.HasAffect(8).Should().BeTrue("what he brought is saved"));
        await server.OnTheTickAsync(() => pb.HasAffect(7).Should().BeFalse("what came inside is not"));
        pb.CopyPlace.Should().BeNull();
        await server.OnTheTickAsync(() => (pb.PositionX, pb.PositionY).Should().Be((EXIT_X, EXIT_Y)));
        pb.SpawnedOn.Should().BeSameAs(server.World.GetMapByName(TestServer.MapName), "not in the running round");
        await server.OnTheTickAsync(() => match.Left.Should().Contain(idB));
    }

    [Fact]
    public async Task AClosedMap_CanBeCopiedAndEntered_AndLeftByAMatchAsync()
    {
        const string Arena = "metin2_map_arena";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { MoreMaps = [$"{Arena} 0 0 4 4"], GameSettings = o => o.Maps.Closed = [Arena] };
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("arena7", "Arena7", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("arena8", "Arena8", ct);
        await using var _b = b;
        var service = server.Services.GetRequiredService<ArenaService>();
        var site = new ArenaSite(Arena, [(100, 100), (102, 100)], [(110, 100), (112, 100)]);
        var result = default(MatchStartResult);
        await server.OnTheTickAsync(() => result = service.TryStart([server.Player("Arena7").Player.Id], [server.Player("Arena8").Player.Id], 20, site));
        result.Started.Should().BeTrue($"{result.Why}");

        await Task.WhenAll(server.FollowWarpAsync("arena7", a, "Arena7", ct), server.FollowWarpAsync("arena8", b, "Arena8", ct));
        var (pa, pb) = ((PlayerEntity)server.Player("Arena7"), (PlayerEntity)server.Player("Arena8"));
        var copy = (Pallasite.Game.World.Map)pa.SpawnedOn!;
        copy.IsCopy.Should().BeTrue();
        copy.Name.Should().Be(Arena);
        pb.SpawnedOn.Should().BeSameAs(copy);

        await server.OnTheTickAsync(() => server.Services.GetRequiredService<MatchManager>().Stop());
        await Task.WhenAll(server.FollowWarpAsync("arena7", a, "Arena7", ct), server.FollowWarpAsync("arena8", b, "Arena8", ct));
        foreach (var name in new[] { "Arena7", "Arena8" })
        {
            var p = (PlayerEntity)server.Player(name);
            await server.OnTheTickAsync(() => (p.PositionX, p.PositionY).Should().Be((EXIT_X, EXIT_Y), name));
            p.SpawnedOn.Should().BeSameAs(server.World.GetMapByName(TestServer.MapName), name);
        }
    }


    [Fact]
    public async Task WhoWinsARoundAlive_IsToldWhereHeStandsForTheNext_AndBothReadWhoWonAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("arena9", "Arena9", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("arena10", "Arena10", ct);
        await using var _b = b;
        var service = server.Services.GetRequiredService<ArenaService>();
        var registry = server.Services.GetRequiredService<MatchRegistry>();
        uint idA = 0, idB = 0;
        var result = default(MatchStartResult);
        Match match = null!;
        await server.OnTheTickAsync(() =>
        {
            (idA, idB) = (server.Player("Arena9").Player.Id, server.Player("Arena10").Player.Id);
            result = service.TryStart([idA], [idB], 60, Site);
            match = registry.Of(idA)!;
        });
        result.Started.Should().BeTrue($"{result.Why}");
        await Task.WhenAll(server.FollowWarpAsync("arena9", a, "Arena9", ct), server.FollowWarpAsync("arena10", b, "Arena10", ct));
        await server.WaitOnTheTickAsync(() => match.State == MatchState.Round, "the first round", TimeSpan.FromSeconds(30), ct);

        // he walks away from the start point, then wins the round standing
        var vidA = server.Player("Arena9").Vid;
        int OwnSpawns() => a.PacketLog.Count(e => !e.Sent && e.Packet is SpawnCharacter spawn && spawn.Vid == vidA);
        (await a.WalkAsync(cancellationToken: ct)).Should().BeTrue();
        var spawnsBefore = OwnSpawns();
        var heardA = a.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("(1-0)", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
        var heardB = b.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("(1-0)", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player("Arena10")).Damage((PlayerEntity)server.Player("Arena9"), EDamageType.NORMAL, int.MaxValue));
        (await heardA).Message.Should().Contain("Arena9", "the text names who won the round");
        await heardB;

        // the next round puts him back at the start point, and his client is told: it does not go on from where it walked to
        await server.WaitOnTheTickAsync(() => match.Round == 2, "the second round", TimeSpan.FromSeconds(30), ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(OwnSpawns() > spawnsBefore), "he is told where he stands", TimeSpan.FromSeconds(15), ct);
        a.Position.Should().Be((409600 + 80_000, 896000 + 80_000));
        await server.WaitOnTheTickAsync(() => match.State == MatchState.Round, "the second round begins", TimeSpan.FromSeconds(30), ct);
        (await a.WalkAsync(cancellationToken: ct)).Should().BeTrue("his first steps of the round are accepted: the client and the server agree on where he is");
        await a.SyncAsync(ct); // still connected

        // both were told the pair is a fight at each round, and that it is not at the end of the match
        foreach (var client in new[] { a, b })
        {
            client.PacketLog.Select(e => e.Packet).OfType<Pvp>().Should().Contain(p => p.Mode == 2);
        }

        await server.OnTheTickAsync(() => server.Services.GetRequiredService<MatchManager>().Stop());
        foreach (var client in new[] { a, b })
        {
            await client.WaitForAsync<Pvp>(p => p.Mode == 0, TimeSpan.FromSeconds(15), ct);
        }
    }

    [Theory]
    [InlineData(false)] // the second team wins both rounds
    [InlineData(true)] // it wins one, and the first team gives the match up
    public async Task TheScoreOfAResult_HasTheWinnersFirst_WhenTheSecondTeamWinsAsync(bool forfeit)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("arena15", "Arena15", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("arena16", "Arena16", ct);
        await using var _b = b;
        await a.ChatAsync("/language en", ct);
        // the answer first: a command still on the way when the match warps him is lost with the old connection, and he would read Portuguese
        await a.WaitForAsync<ChatOutcoming>(m => m.Message == "Language: English.", TimeSpan.FromSeconds(30), ct);
        var service = server.Services.GetRequiredService<ArenaService>();
        var registry = server.Services.GetRequiredService<MatchRegistry>();
        Match match = null!;
        await server.OnTheTickAsync(() =>
        {
            service.TryStart([server.Player("Arena15").Player.Id], [server.Player("Arena16").Player.Id], 60, Site).Started.Should().BeTrue();
            match = registry.Of(server.Player("Arena15").Player.Id)!;
        });
        await Task.WhenAll(server.FollowWarpAsync("arena15", a, "Arena15", ct), server.FollowWarpAsync("arena16", b, "Arena16", ct));

        for (var round = 1; round <= 2; round++)
        {
            var n = round;
            await server.WaitOnTheTickAsync(() => match.Round == n && match.State == MatchState.Round, $"round {n}", TimeSpan.FromSeconds(40), ct);
            var heardEn = a.WaitForAsync<ChatOutcoming>(m => m.Message.Contains($"Round {n} to Arena16", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
            var heardPt = b.WaitForAsync<ChatOutcoming>(m => m.Message.Contains($"Ronda {n} para Arena16", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
            var wonEn = n < 2 ? null : a.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("Match won by", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
            var wonPt = n < 2 ? null : b.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("Combate para", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
            await server.OnTheTickAsync(() => ((PlayerEntity)server.Player("Arena15")).Damage((PlayerEntity)server.Player("Arena16"), EDamageType.NORMAL, int.MaxValue));
            (await heardEn).Message.Should().EndWith($"({n}-0)");
            (await heardPt).Message.Should().EndWith($"({n}-0)");
            if (forfeit)
            {
                var given = b.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("Combate para", StringComparison.Ordinal), TimeSpan.FromSeconds(30), ct);
                await server.OnTheTickAsync(() =>
                {
                    var matches = server.Services.GetRequiredService<MatchManager>();
                    matches.Leave(server.Player("Arena15").Player.Id, matches.Now);
                });
                (await given).Message.Should().EndWith("Combate para Arena16 (1-0)");
                break;
            }

            if (wonEn is null) continue;
            (await wonEn).Message.Should().EndWith("Match won by Arena16 (2-0)");
            (await wonPt!).Message.Should().EndWith("Combate para Arena16 (2-0)");
        }

        await server.OnTheTickAsync(() => server.Services.GetRequiredService<MatchManager>().Stop());
    }

    // a death in a round is the match's: who logs out dead is not held at the next login (nor at a restart of the server)
    [Fact]
    public async Task WhoLogsOutDeadInARound_IsNotHeldDeadAtTheNextLoginAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Restart.HereSeconds = 60 };
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("arena11", "Arena11", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("arena12", "Arena12", ct);
        var service = server.Services.GetRequiredService<ArenaService>();
        var registry = server.Services.GetRequiredService<MatchRegistry>();
        var result = default(MatchStartResult);
        Match match = null!;
        await server.OnTheTickAsync(() =>
        {
            var (idA, idB) = (server.Player("Arena11").Player.Id, server.Player("Arena12").Player.Id);
            result = service.TryStart([idA], [idB], 60, Site);
            match = registry.Of(idA)!;
        });
        result.Started.Should().BeTrue($"{result.Why}");
        await Task.WhenAll(server.FollowWarpAsync("arena11", a, "Arena11", ct), server.FollowWarpAsync("arena12", b, "Arena12", ct));
        await server.WaitOnTheTickAsync(() => match.State == MatchState.Round, "the first round", TimeSpan.FromSeconds(30), ct);
        await server.OnTheTickAsync(() =>
        {
            var dead = (PlayerEntity)server.Player("Arena12");
            dead.Damage((PlayerEntity)server.Player("Arena11"), EDamageType.NORMAL, int.MaxValue);
            dead.Dead.Should().BeTrue();
        });

        await b.DisposeAsync();
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.World.GetPlayer("Arena12") is null), "he left", ct);
        var (again, _) = await server.EnterGameAsync("arena12", "Arena12", ct);
        await using var _b = again;
        var back = (PlayerEntity)server.Player("Arena12");

        await server.OnTheTickAsync(() =>
        {
            back.Dead.Should().BeFalse();
            (back.PositionX, back.PositionY).Should().Be((EXIT_X, EXIT_Y));
        });
    }

    // /arena leave in a match gives it up: it counts as lost for him, the other wins, and both are out
    [Theory]
    [InlineData("waiting")]
    [InlineData("countdown")]
    [InlineData("round")]
    [InlineData("between rounds")]
    public async Task ArenaLeave_InAMatch_GivesItUp_AndItCountsAsLostAsync(string when)
    {
        ArgumentNullException.ThrowIfNull(when);
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { Configuration = new Dictionary<string, string?> { ["Features:arena:Enabled"] = "true" } }; // the command is the feature's
        await server.InitializeAsync();
        var (nameA, nameB) = ($"Giveup{when.Length}A", $"Giveup{when.Length}B");
        var (a, _) = await server.EnterGameAsync(nameA.ToLowerInvariant(), nameA, ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync(nameB.ToLowerInvariant(), nameB, ct);
        await using var _b = b;
        var service = server.Services.GetRequiredService<ArenaService>();
        var registry = server.Services.GetRequiredService<MatchRegistry>();
        uint idA = 0, idB = 0;
        var result = default(MatchStartResult);
        Match match = null!;
        await server.OnTheTickAsync(() =>
        {
            (idA, idB) = (server.Player(nameA).Player.Id, server.Player(nameB).Player.Id);
            result = service.TryStart([idA], [idB], 60, Site);
            match = registry.Of(idA)!;
        });
        result.Started.Should().BeTrue($"{result.Why}");

        // waiting: he has come and the other has not, so the match still waits
        if (when == "waiting") await server.FollowWarpAsync(nameA.ToLowerInvariant(), a, nameA, ct);
        else await Task.WhenAll(server.FollowWarpAsync(nameA.ToLowerInvariant(), a, nameA, ct), server.FollowWarpAsync(nameB.ToLowerInvariant(), b, nameB, ct));
        if (when == "waiting") match.State.Should().Be(MatchState.Waiting);

        if (when is "round" or "between rounds")
        {
            await server.WaitOnTheTickAsync(() => match.State == MatchState.Round, "the first round", TimeSpan.FromSeconds(30), ct);
        }

        if (when == "between rounds")
        {
            var pb = (PlayerEntity)server.Player(nameB);
            await server.OnTheTickAsync(() => pb.Damage((PlayerEntity)server.Player(nameA), EDamageType.NORMAL, int.MaxValue));
            await server.WaitOnTheTickAsync(() => match.Round == 2 && match.State == MatchState.Countdown, "between the rounds", TimeSpan.FromSeconds(40), ct);
        }

        await a.ChatAsync("/arena leave", ct);

        // the result is known at once (Ended); the copy closes a little later
        await server.WaitOnTheTickAsync(() => match.State is MatchState.Ended or MatchState.Closed, "the result", TimeSpan.FromSeconds(30), ct);
        await server.OnTheTickAsync(() => match.Left.Should().Contain(idA, "he gave it up"));
        match.Winner.Should().Be(1, "the one who gave up lost, the other won");
        await server.WaitOnTheTickAsync(() => match.State == MatchState.Closed, "the match closed", TimeSpan.FromSeconds(60), ct);
        // the exit: each who was in the copy follows his warp out
        await server.FollowWarpAsync(nameA.ToLowerInvariant(), a, nameA, ct);
        if (when != "waiting") await server.FollowWarpAsync(nameB.ToLowerInvariant(), b, nameB, ct);
        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player(nameA)).CopyPlace.Should().BeNull("he is out"));
        if (when != "waiting") await server.OnTheTickAsync(() => ((PlayerEntity)server.Player(nameB)).CopyPlace.Should().BeNull("the winner is out too"));
    }
}

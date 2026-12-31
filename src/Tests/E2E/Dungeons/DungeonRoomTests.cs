using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Packets;
using Pallasite.Game.Dungeons;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>What stands in the rooms of a floor (docs/design/dungeons/catacomb-pieces.md, M9 to M12)</summary>
public sealed class DungeonRoomTests
{
    private const uint Keeper = 21_112, Boss = 9902;

    private const string All = """ "until": { "killed": "all" } """;

    private static string Cave(params string[] phases) => $$"""
        {
          "id": "boss_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 3600,
          "phases": [ {{string.Join(",", phases.Select(p => $$"""{ "at": { "x": 800, "y": 800 }, {{p}} }"""))}} ]
        }
        """;

    private sealed class RoomClock : TimeProvider
    {
        private long _ahead;

        public void Advance(TimeSpan by) => Interlocked.Add(ref _ahead, (long)(by.TotalSeconds * TimestampFrequency));

        public override long GetTimestamp() => base.GetTimestamp() + Interlocked.Read(ref _ahead);
    }

    private sealed record Inside(TestServer Server, HeadlessClient Bot, PlayerEntity Player, Map Copy, DungeonRun Run, RoomClock Clock) : IAsyncDisposable
    {
        public Task<T> ReadAsync<T>(Func<T> read) => Server.ReadAsync(read);

        public Task KillAsync(Func<MonsterEntity, bool> which) =>
            Server.OnTheTickAsync(() => Run.AliveMonsters.First(which).Damage(Player, EDamageType.NORMAL, 1_000_000));

        public Task UntilAsync(Func<bool> done, string what) =>
            TestServer.WaitUntilAsync(async () => await Server.ReadAsync(done), what, TestContext.Current.CancellationToken);

        public async ValueTask DisposeAsync()
        {
            await Bot.DisposeAsync();
            await Server.DisposeAsync();
        }
    }

    private static async Task<Inside> InsideAsync(string file, string name, CancellationToken ct, byte level = 1)
    {
        var clock = new RoomClock();
#pragma warning disable CA2000 // what is returned disposes it
        var server = new TestServer
#pragma warning restore CA2000
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = file },
            Npcs = [Keeper],
            Copies = [Boss, TestServer.GateMonster],
            ReplaceServices = s => s.AddSingleton<TimeProvider>(clock),
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Dungeons.NoActCloseSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var character = char.ToUpperInvariant(name[0]) + name[1..];
        var (bot, _) = await server.EnterGameAsync(name, character, ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.Player(character).Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player(character)).Player.Level = level);
        await bot.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync(name, bot, character, ct);
        var player = (PlayerEntity)server.Player(character);
        var (copy, run) = await server.RunOfAsync(player);
        return new Inside(server, bot, player, copy, run, clock);
    }

    /// <summary>M9: monsters in a rest, and no clock but that of the copy</summary>
    [Fact]
    public async Task ARestWithNoClock_HasItsMonsters_AndGoesOnOnlyByItsNpcAsync()
    {
        var file = Cave($$""" "goOn": { "npc": {{Keeper}}, "x": 803, "y": 800, "noClock": true }, "spawn": [ { "monster": 101, "x": 860, "y": 860, "count": 2 } ] """,
            $$""" "spawn": [ { "monster": 101, "x": 860, "y": 800 } ], {{All}} """);
        await using var inside = await InsideAsync(file, "sala1", TestContext.Current.CancellationToken);
        var run = inside.Run;
        await inside.UntilAsync(() => run.GoOnNpc is not null && run.Alive == 2, "the room");

        await inside.KillAsync(_ => true);
        inside.Clock.Advance(TimeSpan.FromSeconds(DungeonFile.MaxRestSeconds + 100));
        await inside.Server.OnTheTickAsync(() => { });
        await inside.Server.OnTheTickAsync(() => { });
        (await inside.ReadAsync(() => (run.Phase, run.Alive))).Should().Be((0, 1), "nobody goes on by waiting");

        await inside.Server.OnTheTickAsync(() => run.SaidGoOn(inside.Player));
        await inside.UntilAsync(() => run.Phase == 1, "the next floor");
        (await inside.ReadAsync(() => (run.Alive, inside.Copy.Entities.OfType<MonsterEntity>().Count(m => m.Proto.Id == 101))))
            .Should().Be((1, 1), "what was left in the room is gone");
    }

    /// <summary>M9: a rest with no clock that nobody can end any more ends the run</summary>
    [Fact]
    public async Task ARestWithNoClock_WithNobodyOfTheLevelLeft_ClosesTheCopyAsync()
    {
        var file = Cave($$""" "goOn": { "npc": {{Keeper}}, "x": 803, "y": 800, "noClock": true, "minLevel": 50 } """, $$""" "spawn": [ { "monster": 101, "x": 860, "y": 800 } ], {{All}} """);
        await using var inside = await InsideAsync(file, "sala5", TestContext.Current.CancellationToken, level: 50);
        await inside.UntilAsync(() => inside.Run.GoOnNpc is not null, "the room");

        // he is here and no longer of the level: nobody is left who could say. Not before: the copy would close under the test
        await inside.Server.OnTheTickAsync(() => inside.Player.Player.Level = 1);
        await inside.UntilAsync(() => inside.Copy.Closing, "the copy closing");
    }

    /// <summary>M9 and M10: one that rises, in a rest or beside the true one, rises once and goes with its phase</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AMonsterThatRises_RisesOnceAndGoesWithItsPhaseAsync(bool rest)
    {
        const string two = """ "spawn": [ { "monster": 101, "x": 860, "y": 860, "count": 2 } ] """;
        var first = rest
            ? $$""" "goOn": { "npc": {{Keeper}}, "x": 803, "y": 800, "noClock": true }, {{two}} """
            : $$""" "trueOne": { "monster": {{TestServer.GateMonster}}, "places": [ { "x": 815, "y": 800 }, { "x": 800, "y": 815 } ] }, {{two}}, "until": { "killed": "true" } """;
        var file = Cave(first, $$""" "spawn": [ { "monster": {{TestServer.GateMonster}}, "x": 860, "y": 800 } ], {{All}} """)
            .Replace("\"timeLimitSeconds\"", $"\"rises\": {{ \"101\": {Boss} }}, \"timeLimitSeconds\"", StringComparison.Ordinal);
        await using var inside = await InsideAsync(file, rest ? "sala6" : "sala7", TestContext.Current.CancellationToken);
        var run = inside.Run;
        int Of(uint vnum) => run.AliveMonsters.Count(m => m.Proto.Id == vnum);
        await inside.UntilAsync(() => Of(101) == 2, "the room");

        await inside.KillAsync(m => m.Proto.Id == 101);
        await inside.UntilAsync(() => (Of(101), Of(Boss)) == (1, 1), "one up again");
        await inside.KillAsync(m => m.Proto.Id == Boss);
        await inside.Server.OnTheTickAsync(() => { });
        (await inside.ReadAsync(() => (Of(101), Of(Boss)))).Should().Be((1, 0), "who got up does not get up again");

        await inside.KillAsync(m => m.Proto.Id == 101);
        await inside.UntilAsync(() => Of(Boss) == 1, "the other, up again");
        if (rest) await inside.Server.OnTheTickAsync(() => run.SaidGoOn(inside.Player));
        else await inside.KillAsync(m => ReferenceEquals(m, run.TrueOne));
        // Without a rest the next phase begins on the tick after this one ends: a state that lasts one tick is no thing to wait for. Its end is
        // counted and stays (the next phase has a gate, which does not rise). Looked for on the map: the run forgets its monsters when a phase begins
        await inside.UntilAsync(() => run.PhasesOver == 1 && (!rest || run.Phase == 1) &&
            !inside.Copy.Entities.OfType<MonsterEntity>().Any(m => m.Proto.Id == Boss), "it goes with the phase");
        if (rest) (await inside.ReadAsync(() => run.PhasesOver)).Should().Be(1, "what lay in the rest is not revived in the next floor");
    }

    /// <summary>M10: monsters round the stones are no part of the end</summary>
    [Fact]
    public async Task MonstersBesideTheTrueOne_AreNotOfTheEndAsync()
    {
        var file = Cave($$"""
             "trueOne": { "monster": {{TestServer.GateMonster}}, "places": [ { "x": 815, "y": 800 }, { "x": 800, "y": 815 } ] },
             "spawn": [ { "monster": 101, "x": 860, "y": 860, "count": 2 } ], "until": { "killed": "true" }
            """);
        await using var inside = await InsideAsync(file, "sala2", TestContext.Current.CancellationToken);
        var run = inside.Run;
        await inside.UntilAsync(() => run.TrueOne is not null && run.Alive == 4, "the room");
        (await inside.ReadAsync(() => run.TrueOne!.Proto.Id)).Should().Be(TestServer.GateMonster);

        await inside.KillAsync(m => m.Proto.Id == 101);
        await inside.Server.OnTheTickAsync(() => { });
        (await inside.ReadAsync(() => (run.Now, run.Alive))).Should().Be((DungeonRun.Stage.Fighting, 3));

        await inside.KillAsync(m => ReferenceEquals(m, run.TrueOne));
        await inside.UntilAsync(() => run is { Now: DungeonRun.Stage.Won, Alive: 0 }, "the end, with one of the others standing");
    }

    /// <summary>M11: a line that draws its place</summary>
    [Fact]
    public async Task ALineWithPlaces_StandsAtOneOfThemAsync()
    {
        var file = Cave($$""" "spawn": [ { "monster": {{TestServer.GateMonster}}, "places": [ { "x": 815, "y": 800 }, { "x": 800, "y": 815 } ] } ], {{All}} """);
        await using var inside = await InsideAsync(file, "sala3", TestContext.Current.CancellationToken);
        var run = inside.Run;
        await inside.UntilAsync(() => run.Alive == 1, "the boss");

        var at = await inside.ReadAsync(() => run.AliveMonsters.Select(m => (m.PositionX - (int)inside.Copy.Position.X, m.PositionY - (int)inside.Copy.Position.Y)).Single());

        at.Should().BeOneOf((81_500, 80_000), (80_000, 81_500));
    }

    /// <summary>M12: the helpers of a boss count only each other, so they come into a full room</summary>
    [Fact]
    public async Task HelpersComeIntoAFullRoom_UpToTheirOwnLimitAsync()
    {
        var file = Cave($$"""
             "spawn": [ { "monster": {{Boss}}, "x": 815, "y": 800 }, { "monster": {{TestServer.GateMonster}}, "x": 860, "y": 860, "count": 3 } ],
             "waves": { "spawn": [ { "monster": 101 } ], "everySeconds": 5, "maxAlive": 2, "around": {{Boss}}, "experienceFor": 1 }, "until": { "killed": {{Boss}} }
            """);
        await using var inside = await InsideAsync(file, "sala4", TestContext.Current.CancellationToken);
        var run = inside.Run;
        await inside.UntilAsync(() => run.Alive == 4, "the room");
        await inside.Server.OnTheTickAsync(() => run.AliveMonsters.Single(m => m.Proto.Id == Boss).Damage(inside.Player, EDamageType.NORMAL, 1));
        await inside.UntilAsync(() => run.Alive == 5, "a helper, with more in the room than maxAlive");

        inside.Clock.Advance(TimeSpan.FromSeconds(6));
        await inside.UntilAsync(() => run.Alive == 6, "the second");
        inside.Clock.Advance(TimeSpan.FromSeconds(6));
        await inside.Server.OnTheTickAsync(() => { });
        await inside.Server.OnTheTickAsync(() => { });
        (await inside.ReadAsync(() => run.Alive)).Should().Be(6, "two helpers is the most");

        await inside.KillAsync(m => m.Proto.Id == 101);
        inside.Clock.Advance(TimeSpan.FromSeconds(6));
        await inside.UntilAsync(() => run.Alive == 6, "one in the place of the dead one");
    }
}

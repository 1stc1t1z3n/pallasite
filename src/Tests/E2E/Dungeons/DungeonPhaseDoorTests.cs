using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Packets;
using Pallasite.Game.Dungeons;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>One-way doors and the lines of the clock of a copy (docs/design/dungeons/catacomb-pieces.md, M6 and section 3)</summary>
public sealed class DungeonPhaseDoorTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private const string Doors = """
        {
          "id": "boss_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 900,
          "phases": [
            { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 101, "x": 860, "y": 860 } ], "until": { "killed": "all" },
              "doors": [ { "x": 806, "y": 800, "to": [ { "x": 830, "y": 800 }, { "x": 800, "y": 830 } ] },
                         { "x": 830, "y": 800, "to": [ { "x": 850, "y": 800 }, { "x": 850, "y": 800 } ] },
                         { "x": 800, "y": 830, "to": [ { "x": 800, "y": 850 }, { "x": 800, "y": 850 } ] } ] }
          ]
        }
        """;

    private sealed class LineClock : TimeProvider
    {
        private long _ahead;

        public void Advance(TimeSpan by) => Interlocked.Add(ref _ahead, (long)(by.TotalSeconds * TimestampFrequency));

        public override long GetTimestamp() => base.GetTimestamp() + Interlocked.Read(ref _ahead);
    }

    private static async Task<(TestServer, HeadlessClient, PlayerEntity)> InsideAsync(TimeProvider? clock, string name, CancellationToken ct, string? file = null)
    {
        var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = file ?? Doors },
            Copies = [TestServer.GateMonster],
            ReplaceServices = s =>
            {
                if (clock is not null) s.AddSingleton(clock);
            },
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var character = char.ToUpperInvariant(name[0]) + name[1..];
        var (bot, _) = await server.EnterGameAsync(name, character, ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.Player(character).Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await bot.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync(name, bot, character, ct);
        return (server, bot, (PlayerEntity)server.Player(character));
    }

    [Fact]
    public async Task ADoorTakesWhoStepsOnIt_ToTheEndOfTheLayout_AndNotTheDeadAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, a, player) = await InsideAsync(null, "portal1", ct);
        await using var _server = server;
        await using var _a = a;
        var (copy, run) = await server.RunOfAsync(player);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run is { Phase: 0, Alive: 1 }), "the floor", ct);
        (int X, int Y) At(int x, int y) => ((int)copy.Position.X + x * 100, (int)copy.Position.Y + y * 100);
        var door = At(806, 800);
        var end = await server.ReadAsync(() => run.DoorLayout) == 0 ? At(830, 800) : At(800, 830);
        var beyond = end == At(830, 800) ? At(850, 800) : At(800, 850);
        Task<(int, int)> WhereAsync() => server.ReadAsync(() => (player.PositionX, player.PositionY));

        await a.MoveToAsync(door.X, door.Y, ct);
        await TestServer.WaitUntilAsync(async () => await WhereAsync() == end, "through the door", ct);
        await a.WaitForAsync<RemoveCharacter>(r => r.Vid == player.Vid, Timeout, ct); // shown again

        // he arrived on a door: it takes him only after he has stepped off
        await server.OnTheTickAsync(() => { });
        (await WhereAsync()).Should().Be(end);
        await server.OnTheTickAsync(() => player.PlaceAt(end.X + 1000, end.Y + 1000));
        await server.OnTheTickAsync(() => { });
        await server.OnTheTickAsync(() => player.PlaceAt(end.X, end.Y));
        await TestServer.WaitUntilAsync(async () => await WhereAsync() == beyond, "the door he had arrived on", ct);

        await server.OnTheTickAsync(() =>
        {
            player.Die();
            player.PlaceAt(door.X, door.Y);
        });
        await server.OnTheTickAsync(() => { });
        await server.OnTheTickAsync(() => { });
        (await WhereAsync()).Should().Be(door, "the dead are not moved");
    }

    [Fact]
    public async Task TheClockOfTheCopy_SaysWhatIsLeftAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new LineClock();
        var (server, a, _) = await InsideAsync(clock, "relogio1", ct);
        await using var _server = server;
        await using var _a = a;

        clock.Advance(TimeSpan.FromSeconds(301));
        await a.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("Faltam 10 min nesta cópia", StringComparison.Ordinal), Timeout, ct);
        clock.Advance(TimeSpan.FromSeconds(300));
        await a.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("Faltam 5 min nesta cópia", StringComparison.Ordinal), Timeout, ct);
    }
    private static string Gated => $$"""
        {
          "id": "boss_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 900,
          "phases": [
            { "at": { "x": 800, "y": 800 },
              "spawn": [ { "monster": {{TestServer.GateMonster}}, "x": 820, "y": 800, "closes": [ { "x": 820, "y": 780 }, { "x": 820, "y": 820 } ] },
                         { "monster": 101, "x": 860, "y": 860 } ],
              "until": { "killed": "all" }, "doors": [ { "x": 806, "y": 800, "to": [ { "x": 830, "y": 800 } ] } ] }
          ]
        }
        """;

    /// <summary>M6 with M2: a gate holds a door as it holds a walk</summary>
    [Fact]
    public async Task ADoorAcrossAShutGate_WorksWhenTheGateFallsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, a, player) = await InsideAsync(null, "portao1", ct, Gated);
        await using var _server = server;
        await using var _a = a;
        var (copy, run) = await server.RunOfAsync(player);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run is { Phase: 0, Alive: 2 }), "the floor", ct);
        (int X, int Y) At(int x, int y) => ((int)copy.Position.X + x * 100, (int)copy.Position.Y + y * 100);
        var door = At(806, 800);
        Task<(int, int)> WhereAsync() => server.ReadAsync(() => (player.PositionX, player.PositionY));

        await a.MoveToAsync(door.X, door.Y, ct);
        await TestServer.WaitUntilAsync(async () => await WhereAsync() == door, "on the door", ct);
        await server.OnTheTickAsync(() => { });
        await server.OnTheTickAsync(() => { });
        (await WhereAsync()).Should().Be(door, "the gate holds");

        await server.OnTheTickAsync(() => run.AliveMonsters.Single(m => m.Proto.Id == TestServer.GateMonster).Damage(player, Pallasite.API.Game.Types.Combat.EDamageType.NORMAL, 1_000_000));
        await TestServer.WaitUntilAsync(async () => await WhereAsync() == At(830, 800), "through the door", ct);
    }
}


using Microsoft.Extensions.DependencyInjection;
using Pallasite.Game.Dungeons;
using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A boss with moves (docs/design/dungeons/dungeon-pieces.md, P17), on a made-up dungeon with made-up numbers</summary>
public sealed class DungeonBossMovesTests
{
    private const uint Boss = 21_101, Stone = 21_103, Other = 21_104;

    private static readonly string Held = $$"""
        {
          "id": "test_held", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600, "wonSeconds": 2,
          "phases": [
            { "at": { "x": 800, "y": 800 }, "until": { "killed": {{Boss}} }, "limitSeconds": 600,
              "spawn": [ { "monster": {{Boss}}, "x": 812, "y": 812 }, { "oneOf": [{{Stone}}, {{Other}}], "x": 825, "y": 825, "count": 2 } ],
              "lifeBack": [ { "monster": {{Boss}}, "percent": 100, "every": 3 } ],
              "bossAids": [ { "monster": {{Stone}}, "strengthOf": 6 }, { "monster": {{Other}}, "strengthOf": 6 } ] }
          ]
        }
        """;

    /// <summary>Two stones drawn from two kinds, one aid for each: the hurt boss gets his life back, and takes more for each stone broken</summary>
    [Fact]
    public async Task DrawnStonesHoldTheBossAndHisLifeComesBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["test_held.json"] = Held },
            Copies = [Boss, Stone, Other],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("pedras1", "Pedras1", ct);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.Player("Pedras1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("pedras1", a, "Pedras1", ct);
        var player = (PlayerEntity)server.Player("Pedras1");
        var (_, run) = await server.RunOfAsync(player);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run is { Phase: 0, Alive: 3 }), "the boss and two stones", ct);

        var (boss, whole, first, second) = await server.ReadAsync(() =>
        {
            var monster = run.AliveMonsters.Single(m => m.Proto.Id == Boss);
            var full = monster.Health;
            monster.Damage(player, EDamageType.NORMAL, 10);
            var two = full - monster.Health; // 10 x 6 / 3
            run.AliveMonsters.First(m => m.Proto.Id != Boss).Damage(player, EDamageType.NORMAL, 1_000_000);
            var before = monster.Health;
            monster.Damage(player, EDamageType.NORMAL, 10); // 10 x 6 / 2
            return (monster, full, two, before - monster.Health);
        });

        (first, second).Should().Be((20L, 30L));
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => boss.Health == whole), "his life back", ct);
        await server.OnTheTickAsync(() => boss.Damage(player, EDamageType.NORMAL, 1_000_000));
        var dungeons = server.Services.GetRequiredService<DungeonManager>();
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => dungeons.RunningCount == 0), "won, and gone by the wonSeconds of the file and not by the 60 of the server",
            TimeSpan.FromSeconds(25), ct);
    }

    private static readonly string File = $$"""
        {
          "id": "test_moves", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "phases": [
            { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": {{Boss}}, "x": 812, "y": 812 } ], "until": { "killed": {{Boss}} },
              "boss": { "plainBlows": false, "moves": [
                { "id": "blast", "slot": 2, "pause": [60, 60], "reach": 40, "kind": "magic", "damage": [50, 50], "hitAfter": 1, "hold": 2, "stun": [2, 2] } ] } }
          ]
        }
        """;

    /// <summary>The motion is shown, then the hit does its damage and stuns; the boss gives no other blow</summary>
    [Fact]
    public async Task TheBossFightsByItsMovesAloneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var timeout = HeadlessClient.DefaultTimeout;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["test_moves.json"] = File },
            Copies = [Boss],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("golpe1", "Golpe1", ct);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.Player("Golpe1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("golpe1", a, "Golpe1", ct);
        var player = (PlayerEntity)server.Player("Golpe1");
        var (_, run) = await server.RunOfAsync(player);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run is { Phase: 0, Alive: 1 }), "the boss", ct);

        var (boss, before) = await server.ReadAsync(() =>
        {
            var monster = run.AliveMonsters.Single();
            monster.Damage(player, EDamageType.NORMAL, 1); // the fight begins
            return (monster, player.Health);
        });

        var motion = await a.WaitForAsync<CharacterMoveOut>(m => m.Vid == boss.Vid && m.MovementType == CharacterMovementType.MOB_SKILL, timeout, ct);
        motion.Argument.Should().Be(2);
        long lost = 0;
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() =>
        {
            if (player.IsStunned) lost = before - player.Health; // read in the tick of the hit or right after it: life comes back by itself
            return player.IsStunned;
        }), "the stun of the hit", ct);
        lost.Should().Be(50);
        // longer than an interval between plain blows
        var plain = async () => await a.WaitForAsync<CharacterMoveOut>(m => m.Vid == boss.Vid && m.MovementType == CharacterMovementType.ATTACK, TimeSpan.FromSeconds(4), ct);
        await plain.Should().ThrowAsync<TimeoutException>();
    }
}

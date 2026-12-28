using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A boss with moves (docs/design/dungeon-pieces.md, P17), on a made-up dungeon with made-up numbers</summary>
public sealed class DungeonBossMovesTests
{
    private const uint Boss = 21_101;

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

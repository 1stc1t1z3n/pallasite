using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// Who comes into a dungeon, and who is put on its next floor, is turned toward the first thing the floor puts: the angle the server sends with
/// his own character (the packet always carried it; it was 0 for every player)
/// </summary>
public sealed class DungeonFacingTests
{
    private const string File = """
        {
          "id": "test_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "phases": [
            { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 101, "x": 830, "y": 800 } ], "until": { "killed": "all" } },
            { "at": { "x": 820, "y": 820 }, "spawn": [ { "monster": 101, "x": 820, "y": 780 } ], "until": { "killed": "all" } }
          ]
        }
        """;

    private static async Task<T> OnTheTickAsync<T>(TestServer server, Func<T> read)
    {
        var value = default(T)!;
        await server.OnTheTickAsync(() => value = read());
        return value;
    }

    [Fact]
    public async Task TheEntry_AndTheNextFloor_TurnTheCharacterTowardWhatTheFloorPutsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["test_cave.json"] = File },
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (bot, _) = await server.EnterGameAsync("face1", "Face1", ct);
        await using var _b = bot;
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => server.Player("Face1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);

        await bot.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("face1", bot, "Face1", ct);
        var player = (PlayerEntity)server.Player("Face1");
        var run = server.Services.GetRequiredService<DungeonManager>().RunOf((Map)player.SpawnedOn!)!;

        // east of the entry: 90 degrees, as the server sends it with the character that is shown
        float AngleSent() => bot.PacketLog.Select(e => e.Packet).OfType<SpawnCharacter>().Last(s => s.Vid == player.Vid).Angle;
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run.Phase == 0), "the first floor", ct);
        AngleSent().Should().BeApproximately(90, 1, "the first thing of the floor is east of the entry");

        await server.OnTheTickAsync(() =>
        {
            foreach (var m in run.AliveMonsters.ToList()) m.Damage(player, EDamageType.NORMAL, 1_000_000);
        });
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => run.Phase == 1), "the second floor", ct);

        // the first thing of the second floor is south of its start (+y is north in the units, so the angle is half a turn)
        await TestServer.WaitUntilAsync(() => Task.FromResult(Math.Abs(AngleSent() - 180) < 1), "turned on the second floor", ct);
    }
}

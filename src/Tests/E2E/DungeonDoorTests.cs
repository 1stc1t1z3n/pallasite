using System.Collections.Immutable;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// The old portal of a map that is entered only through a dungeon's guard takes nobody and says so once: who walks in reads where the guard is
/// (his name and the cells of the world under the minimap; no map is named, the data has no title for one), and no line comes for each step while he stands in it
/// </summary>
public sealed class DungeonDoorTests
{
    private const uint Door = 10_101;
    private const string Cave = "metin2_map_cave";

    private const string File = $$"""
        {
          "id": "door_cave", "map": "{{Cave}}",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 50, "y": 50, "map": "{{TestServer.MapName}}" },
          "exit": { "map": "{{TestServer.MapName}}", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "phases": [ { "at": { "x": 50, "y": 50 }, "spawn": [ { "monster": 101, "x": 50, "y": 50 } ], "until": { "killed": "all" } } ]
        }
        """;

    /// <summary>The seed's monsters and the old door: a WARP to a point of the cave map</summary>
    private sealed class WithDoor(IMonsterManager monsters) : IMonsterManager, ILoadable
    {
        private readonly MonsterData _door = new()
        {
            Id = Door, Name = "door 500 600", TranslatedName = "door", Type = EEntityType.WARP, Level = 70, Hp = 1, DamageRange = [1, 1],
            Enchantments = new byte[6], Resists = new byte[11]
        };

        public Task LoadAsync(CancellationToken token = default) => monsters.LoadAsync(token);
        public MonsterData? GetMonster(uint id) => id == Door ? _door : monsters.GetMonster(id);
        public ImmutableArray<MonsterData> GetMonsters() => [.. monsters.GetMonsters(), _door];
    }

    [Fact]
    public async Task WhoWalksIntoTheOldDoorOfADungeonMap_IsToldWhereTheGuardIs_OnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["door_cave.json"] = File },
            MoreMaps = [$"{Cave} 0 0 4 4"],
            GameSettings = o => o.Portals.WarpSeconds = 0,
            ReplaceServices = services =>
            {
                var monsters = services.Single(x => x.ServiceType == typeof(IMonsterManager) && !x.IsKeyedService);
                services.Remove(monsters);
                services.AddSingleton<IMonsterManager>(provider =>
                    new WithDoor((IMonsterManager)ActivatorUtilities.CreateInstance(provider, monsters.ImplementationType!)));
            },
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var door = server.SpawnMonster(Door, TestServer.StartX + 2_000, TestServer.StartY);
        var (bot, _) = await server.EnterGameAsync("door1", "Door1", ct);
        await using var _b = bot;
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = server.Player("Door1").Map?.GetEntity(door.Vid) is not null && server.Player("Door1").Map?.GetEntity(guard.Vid) is not null);
            return seen;
        }, "the door and the guard", ct);

        await bot.MoveToAsync(TestServer.StartX + 2_000, TestServer.StartY, ct);
        var line = await bot.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("falando com", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);

        line.Message.Should().Contain($"({guard.PositionX / 100}, {guard.PositionY / 100})");
        // no map is named: the data has no title for it, and an internal name (or its letters) is worse than none
        line.Message.Should().NotContainEquivalentOf("metin2").And.NotContainEquivalentOf("a1").And.NotContain("Yongan");
        await bot.MoveToAsync(TestServer.StartX + 2_050, TestServer.StartY, ct); // still in it
        await bot.SyncAsync(ct);
        bot.PacketLog.Select(e => e.Packet).OfType<ChatOutcoming>().Count(m => m.Message.Contains("falando com", StringComparison.Ordinal)).Should().Be(1, "one line, not one for each step");
        ((PlayerEntity)server.Player("Door1")).SpawnedOn!.Name.Should().Be(TestServer.MapName, "the door takes nobody");
        bot.PacketLog.Should().NotContain(x => x.Packet is Warp);
    }

    [Fact]
    public async Task TheLine_HasAPaceForEachPlayer_AndTheGuardThatIsPutAgainElsewhere_IsFoundAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["door_cave.json"] = File },
            MoreMaps = [$"{Cave} 0 0 4 4"],
            GameSettings = o => o.Portals.WarpSeconds = 0,
            ReplaceServices = services =>
            {
                var monsters = services.Single(x => x.ServiceType == typeof(IMonsterManager) && !x.IsKeyedService);
                services.Remove(monsters);
                services.AddSingleton<IMonsterManager>(provider =>
                    new WithDoor((IMonsterManager)ActivatorUtilities.CreateInstance(provider, monsters.ImplementationType!)));
            },
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var door = server.SpawnMonster(Door, TestServer.StartX + 2_000, TestServer.StartY);
        var (bot, _) = await server.EnterGameAsync("door2", "Door2", ct);
        await using var _b = bot;
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = server.Player("Door2").Map?.GetEntity(door.Vid) is not null && server.Player("Door2").Map?.GetEntity(guard.Vid) is not null);
            return seen;
        }, "the door and the guard", ct);
        // the walking of a bot is limited in speed: in steps of 50 units, with a short wait between them
        static async Task<T> OnTheTickAsync<T>(TestServer s, Func<T> read)
        {
            var value = default(T)!;
            await s.OnTheTickAsync(() => value = read());
            return value;
        }

        async Task PutAsync(int dx)
        {
            var target = TestServer.StartX + dx;
            var here = (await OnTheTickAsync(server, () => server.Player("Door2").PositionX));
            for (var n = 0; n < 40 && Math.Abs(here - target) > 25; n++)
            {
                here += Math.Clamp(target - here, -50, 50);
                await bot.MoveToAsync(here, TestServer.StartY, ct);
                await Task.Delay(250, ct);
            }
        }
        int Lines() => bot.PacketLog.Select(e => e.Packet).OfType<ChatOutcoming>().Count(m => m.Message.Contains("falando com", StringComparison.Ordinal));

        await bot.MoveToAsync(TestServer.StartX + 2_000, TestServer.StartY, ct);
        var first = await bot.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("falando com", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
        first.Message.Should().Contain($"({guard.PositionX / 100}, {guard.PositionY / 100})");

        // out and in again at once: the pace of the player holds the line back
        await PutAsync(2_400);
        await PutAsync(2_000);
        await bot.SyncAsync(ct);
        Lines().Should().Be(1, "5 seconds for each player");

        // the guard is put again elsewhere: the place that was kept is not the one that is told
        await server.OnTheTickAsync(() => guard.Map!.DespawnEntity(guard));
        var again = server.SpawnGuard(101, TestServer.StartX + 900, TestServer.StartY);
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = server.Player("Door2").Map?.GetEntity(again.Vid) is not null);
            return seen;
        }, "the guard put again", ct);
        await Task.Delay(TimeSpan.FromSeconds(5.3), ct);
        await PutAsync(2_400);
        await PutAsync(2_000);
        await bot.SyncAsync(ct);
        await Task.Delay(1_500, ct);
        Lines().Should().Be(2, "the second line after the pace; chat: " + string.Join(" | ", bot.PacketLog.Select(e => e.Packet).OfType<ChatOutcoming>().Select(m => m.Message)) + "; logs: " + string.Join(" | ", server.Logs.Where(l => l.Contains("Movement of", StringComparison.Ordinal)).TakeLast(3)));

        var second = bot.PacketLog.Select(e => e.Packet).OfType<ChatOutcoming>().Last(m => m.Message.Contains("falando com", StringComparison.Ordinal));
        second.Message.Should().Contain($"({again.PositionX / 100}, {again.PositionY / 100})").And.NotContain($"({guard.PositionX / 100}, {guard.PositionY / 100})");
    }
}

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
}

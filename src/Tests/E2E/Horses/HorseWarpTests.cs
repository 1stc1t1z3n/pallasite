using AwesomeAssertions;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A rider who warps arrives in the saddle only where he may ride</summary>
public sealed class HorseWarpTests
{
    private const string Dungeon = """
        {
          "id": "test_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "noHorses": true
        }
        """;

    [Fact]
    public async Task ARiderWhoEntersADungeonThatRefusesHorses_ArrivesOnFootAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["test_cave.json"] = Dungeon },
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Portals.WarpSeconds) = (0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (bot, _) = await server.EnterGameAsync("delver", "Delver", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Delver");
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == guard.Vid, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.GiveHorse(12);
            player.GetOnHorse(anywhere: true);
        });
        player.MountVnum.Should().NotBe(0u);

        await bot.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("delver", bot, "Delver", ct);

        var inside = (PlayerEntity)server.Player("Delver");
        await server.OnTheTickAsync(() =>
        {
            inside.SpawnedOn.Should().BeOfType<Pallasite.Game.World.Map>().Which.IsCopy.Should().BeTrue();
            inside.MountVnum.Should().Be(0u, "no horse in a copy");
        });
    }
}

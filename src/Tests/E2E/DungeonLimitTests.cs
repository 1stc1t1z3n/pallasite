using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The monsters that the copies of the server may hold together (docs/design/dungeon-pieces.md, P3)</summary>
public sealed class DungeonLimitTests
{
    private const string Cave = """
        {
          "id": "boss_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800, "takes": { "item": 27001, "count": 1 } },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "phases": [ { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 101, "x": 860, "y": 860 } ], "until": { "killed": "all" } } ]
        }
        """;

    [Fact]
    public async Task WithTheServerFull_NoNewCopyOpensAndNothingIsTaken_ButTheRunningOneTakesItsPlayerBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = Cave.Replace("27001", $"{TestServer.UselessItem}", StringComparison.Ordinal) },
            // room for one copy of the file, not for two
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds, o.Dungeons.MaxMonstersOfCopies) =
                (0, 0, 0, 0, 2 * DungeonFile.MaxMonstersAtOnce - 1),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);

        async Task<HeadlessClient> AtTheGuardAsync(string name, string character)
        {
            var (bot, _) = await server.EnterGameAsync(name, character, ct);
            await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.Player(character).Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
            await server.GiveItemAsync((PlayerEntity)server.Player(character), TestServer.UselessItem);
            return bot;
        }

        var first = await AtTheGuardAsync("cheio1", "Cheio1");
        await first.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("cheio1", first, "Cheio1", ct);
        var copy = await server.ReadAsync(() => ((PlayerEntity)server.Player("Cheio1")).SpawnedOn);

        await using var second = await AtTheGuardAsync("cheio2", "Cheio2");
        await second.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await second.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Dungeons.ServerBusy.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        var other = (PlayerEntity)server.Player("Cheio2");
        (await server.ReadAsync(() => (other.CopyPlace, other.SpendableOf(TestServer.UselessItem)))).Should().Be((null, 1));

        await first.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("cheio1", ct);
        var (again, _) = await server.EnterGameAsync("cheio1", "Cheio1", ct);
        await using var _again = again;
        (await server.ReadAsync(() => ((PlayerEntity)server.Player("Cheio1")).SpawnedOn)).Should().BeSameAs(copy, "who has a place is never refused");

        await server.OnTheTickAsync(() => ((Map)copy!).Closing = true);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.Services.GetRequiredService<DungeonManager>().RunningCount == 0), "the copy gone", ct);
        await second.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("cheio2", second, "Cheio2", ct);
    }
}

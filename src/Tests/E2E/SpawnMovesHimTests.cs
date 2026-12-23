using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>What the selection told the client and what the entry does can differ: the map closes in between. The client is told, not left standing at the old point</summary>
public sealed class SpawnMovesHimTests
{
    [Fact]
    public async Task APlaceThatEndsBetweenTheSelectionAndTheEntry_ShowsHimAgainAtTheExit_OnTheSameMapAsync()
    {
        const string File = """
            {
              "id": "test_cave", "map": "metin2_map_a1",
              "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
              "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
              "timeLimitSeconds": 600
            }
            """;
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["test_cave.json"] = File },
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Portals.WarpSeconds, o.Portals.FightSeconds) = (0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (first, _) = await server.EnterGameAsync("corre2", "Corre2", ct);
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = server.Player("Corre2").Map?.GetEntity(guard.Vid) is not null);
            return seen;
        }, "the guard", ct);
        await first.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("corre2", first, "Corre2", ct);
        await first.DisposeAsync(); // away from the copy, his place stays
        await server.WaitForTheSessionToEndAsync("corre2", ct);

        await using var bot = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "corre2", TestServer.Password, cancellationToken: ct);
        var character = await bot.CreateOrSelectCharacterAsync("Corre2", EPlayerClassGendered.SURA_MALE, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(bot.Position is not null), "the position of the selection", ct);
        var atTheEntry = bot.Position;
        await server.OnTheTickAsync(() => (server.Services.GetRequiredService<Pallasite.API.Game.World.IWorld>() as Pallasite.Game.World.World)!.RemovePlace(character.Id)); // the place ends
        await bot.EnterGameAsync(ct);

        await TestServer.WaitUntilAsync(() => Task.FromResult(bot.Position != atTheEntry), "the exit, told again", ct);
        var player = server.Player("Corre2");
        var where = (0, 0);
        await server.OnTheTickAsync(() => where = (player.PositionX, player.PositionY));
        bot.Position.Should().Be(where);
        (await bot.WalkAsync(cancellationToken: ct)).Should().BeTrue();
    }

    [Fact]
    public async Task AMapThatClosesBetweenTheSelectionAndTheEntry_WarpsTheClient_ToTheStartOfHisKingdomAsync()
    {
        const string Other = "metin2_map_other";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { MoreMaps = [$"{Other} 0 0 4 4"] };
        await server.InitializeAsync();
        var (first, _) = await server.EnterGameAsync("corre1", "Corre1", ct);
        await first.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("corre1", ct);
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.Where(p => p.Name == "Corre1")
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.PositionX, 50_000).SetProperty(p => p.PositionY, 60_000), ct);
        }

        await using var bot = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "corre1", TestServer.Password, cancellationToken: ct);
        await bot.CreateOrSelectCharacterAsync("Corre1", EPlayerClassGendered.SURA_MALE, ct);

        await TestServer.WaitUntilAsync(() => Task.FromResult(bot.Position is not null), "the position of the selection", ct); // handled: the map was open
        bot.Position.Should().Be((50_000, 60_000));
        await server.OnTheTickAsync(() => server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Maps.Closed = [Other]); // closed between the selection and the entry
        await bot.EnterGameAsync(ct);

        var warp = await server.FollowWarpAsync("corre1", bot, "Corre1", ct);
        (warp.PositionX, warp.PositionY).Should().Be((475_000, 966_100), "the start of his kingdom, not the point of a closed map");
        bot.Position.Should().Be((475_000, 966_100));
        (await bot.WalkAsync(cancellationToken: ct)).Should().BeTrue();
    }
}

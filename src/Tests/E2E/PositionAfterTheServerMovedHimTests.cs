using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Commands;
using Pallasite.Game.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// Every way in which the server puts a player somewhere (the way into a copy, a login that goes elsewhere, a restart) is followed by what a
/// client does next: it walks a few steps from where it was told it stands. The position the client was told is the server's, and the steps
/// are accepted (they are not "too far" from a place the movement check still holds from before)
/// </summary>
public sealed class PositionAfterTheServerMovedHimTests
{
    private const string File = """
        {
          "id": "test_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600
        }
        """;

    private static async Task AssertToldTheTruthAndWalksAsync(TestServer server, HeadlessClient bot, string name, CancellationToken ct)
    {
        var told = bot.Position ?? throw new InvalidOperationException("never told");
        var player = server.Player(name);
        var where = (0, 0);
        await server.OnTheTickAsync(() => where = (player.PositionX, player.PositionY));
        told.Should().Be(where, "the client is told where the server has it");

        (await bot.WalkAsync(cancellationToken: ct)).Should().BeTrue("the first steps from the new place are accepted, not put back");
        var after = (0, 0);
        await server.OnTheTickAsync(() => after = (player.PositionX, player.PositionY));
        after.Item2.Should().Be(told.Y);
        after.Item1.Should().BeInRange(told.X + 1, told.X + 400, "the server has him a few steps from where the client began, not back at an old place");
    }

    [Fact]
    public async Task TheWayIntoACopy_IsFollowedByAcceptedStepsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["test_cave.json"] = File },
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Portals.WarpSeconds, o.Portals.FightSeconds) = (0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (bot, _) = await server.EnterGameAsync("passo1", "Passo1", ct);
        await using var _a = bot;
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = server.Player("Passo1").Map?.GetEntity(guard.Vid) is not null);
            return seen;
        }, "the guard", ct);

        await bot.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("passo1", bot, "Passo1", ct);

        await AssertToldTheTruthAndWalksAsync(server, bot, "Passo1", ct);
    }

    [Fact]
    public async Task ALoginSavedOnTheBaseMapOfADungeon_TellsTheClientTheExit_AndTheStepsAreAcceptedAsync()
    {
        const string Base = "metin2_map_base";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string>
            {
                ["base.json"] = File.Replace("\"id\": \"test_cave\", \"map\": \"metin2_map_a1\"", $"\"id\": \"test_cave\", \"map\": \"{Base}\"").Replace("\"entry\": {", "\"entry\": { \"map\": \"metin2_map_a1\","),
            },
            MoreMaps = [$"{Base} 0 0 4 4"],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Portals.WarpSeconds) = (0, 0),
        };
        await server.InitializeAsync();
        var (first, _) = await server.EnterGameAsync("passo2", "Passo2", ct);
        await first.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("passo2", ct);
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.Where(p => p.Name == "Passo2")
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.PositionX, 50_000).SetProperty(p => p.PositionY, 50_000), ct);
        }

        var (again, _) = await server.EnterGameAsync("passo2", "Passo2", ct);
        await using var _b = again;

        await AssertToldTheTruthAndWalksAsync(server, again, "Passo2", ct);
    }

    [Fact]
    public async Task ALoginSavedOnAClosedMap_TellsTheClientTheStartOfHisKingdom_AndTheStepsAreAcceptedAsync()
    {
        const string Other = "metin2_map_other";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            GameSettings = o => o.Maps.Closed = [Other],
            MoreMaps = [$"{Other} 0 0 4 4"],
        };
        await server.InitializeAsync();
        var (first, _) = await server.EnterGameAsync("passo3", "Passo3", ct);
        await first.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("passo3", ct);
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.Where(p => p.Name == "Passo3")
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.PositionX, 50_000).SetProperty(p => p.PositionY, 60_000), ct);
        }

        var (again, _) = await server.EnterGameAsync("passo3", "Passo3", ct);
        await using var _c = again;

        await AssertToldTheTruthAndWalksAsync(server, again, "Passo3", ct);
    }

    [Fact]
    public async Task ARestartInTown_IsFollowedByAcceptedStepsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => (o.Restart.HereSeconds, o.Restart.TownSeconds) = (0, 0) };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("passo4", "Passo4", ct);
        await using var _d = bot;
        var player = server.Player("Passo4");
        await server.OnTheTickAsync(() => new KillCommand().ExecuteAsync(new CommandContext<KillCommandOptions>(player, new KillCommandOptions { Player = player.Name })));
        await bot.ChatAsync("/restart_town", ct);
        await TestServer.WaitUntilAsync(async () =>
        {
            var dead = true;
            await server.OnTheTickAsync(() => dead = player.Dead);
            return !dead;
        }, "up again", ct);
        await bot.SyncAsync(ct);

        await AssertToldTheTruthAndWalksAsync(server, bot, "Passo4", ct);
    }
}

using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>DG-10: the refusals of the way into a dungeon at run time: nothing is made, nobody is charged, nobody holds a place</summary>
public sealed class DungeonRefusalsTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private const string File = """
        {
          "id": "test_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600
        }
        """;

    private static TestServer NewServer(Action<DungeonOptions>? settings = null) => new()
    {
        Dungeons = new Dictionary<string, string> { ["test_cave.json"] = File },
        GameSettings = o =>
        {
            (o.Dungeons.EntryEverySeconds, o.Portals.WarpSeconds) = (0, 0);
            settings?.Invoke(o.Dungeons);
        },
    };

    [Fact]
    public async Task AMemberTooFarFromTheLeader_RefusesTheEntry_NoCopyIsMade_NobodyHoldsAPlaceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("recusa1", "Recusa1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("recusa2", "Recusa2", ct);
        await using var _b = b;
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = server.Player("Recusa1").Map?.GetEntity(guard.Vid) is not null);
            return seen;
        }, "the guard", ct);
        var (pa, pb) = (server.Player("Recusa1"), server.Player("Recusa2"));
        await a.SendAsync(new PartyInviteRequest { Vid = pb.Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == pa.Vid, Timeout, ct);
        await b.SendAsync(new PartyInviteAnswer { LeaderVid = pa.Vid, Accept = 1 }, ct);
        await a.WaitForAsync<PartyLink>(p => p.Pid == pb.Player.Id, Timeout, ct);
        await server.OnTheTickAsync(() => ((PlayerEntity)pb).PlaceAt(TestServer.StartX + 5000, TestServer.StartY)); // beyond what the leader may take along

        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);

        await a.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Dungeons.TooFar.Format(Language.Pt, "Recusa2"), Timeout, ct);
        var world = (Pallasite.Game.World.World)server.World;
        await server.OnTheTickAsync(() => world.Copies.Count.Should().Be(0, "no copy for a refused entry"));
        ((PlayerEntity)pa).CopyPlace.Should().BeNull();
        ((PlayerEntity)pb).CopyPlace.Should().BeNull();
    }

    [Fact]
    public async Task WithNoCopyFree_TheEntryIsRefused_AndNobodyHoldsAPlaceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer(d => d.MaxCopies = 0);
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("recusa3", "Recusa3", ct);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = server.Player("Recusa3").Map?.GetEntity(guard.Vid) is not null);
            return seen;
        }, "the guard", ct);

        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);

        await a.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Dungeons.NoFreeCopy.Format(Language.Pt), Timeout, ct);
        ((PlayerEntity)server.Player("Recusa3")).CopyPlace.Should().BeNull();
    }

    [Fact]
    public async Task TheExitOfACopyOnAMapThatIsClosed_StillTakesHimOut_AndHeComesBackInTownAsync()
    {
        const string Other = "metin2_map_other";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string>
            {
                ["test_cave.json"] = File.Replace("\"timeLimitSeconds\": 600", "\"timeLimitSeconds\": 10").Replace("\"exit\": { \"map\": \"metin2_map_a1\"", $"\"exit\": {{ \"map\": \"{Other}\""),
            },
            MoreMaps = [$"{Other} 0 0 4 4"],
            GameSettings = o =>
            {
                (o.Dungeons.EntryEverySeconds, o.Portals.WarpSeconds) = (0, 0);
                o.Maps.Closed = [Other];
            },
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("recusa4", "Recusa4", ct);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = server.Player("Recusa4").Map?.GetEntity(guard.Vid) is not null);
            return seen;
        }, "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("recusa4", a, "Recusa4", ct);

        await server.FollowWarpAsync("recusa4", a, "Recusa4", ct, TimeSpan.FromSeconds(60)); // the end of the copy's life (the server's clock: no race with the default wait): the exit is on a map nobody may enter, and the server's own way is not refused

        var player = (PlayerEntity)server.Player("Recusa4");
        player.SpawnedOn!.Name.Should().Be(TestServer.MapName, "the login on a closed map puts him where his kingdom starts");
        (await a.WalkAsync(cancellationToken: ct)).Should().BeTrue();
    }
}

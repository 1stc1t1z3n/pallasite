using System.Collections.Immutable;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Core.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>CT-09: a bot walks into a portal and is on the other map, or elsewhere on its own</summary>
public sealed class PortalTests
{
    private const uint ToTheOther = 10_001, Back = 10_002, Inside = 10_003, Nowhere = 10_004, Smith = 10_005, LongName = 10_006, NoName = 10_007;
    private const string Other = "metin2_map_other";
    private const int OtherX = 0, OtherY = 0; // the corner of the other map
    private const int ArriveX = 50_000, ArriveY = 60_000; // 400 units from the portal back, as in the usual data
    private const int InsideX = 409_600 + 70_000, InsideY = 896_000 + 75_000;

    /// <summary>The monsters of the seed and the portals of these tests</summary>
    private sealed class WithPortals(IMonsterManager monsters) : IMonsterManager, ILoadable
    {
        private static MonsterData Portal(uint id, EEntityType type, string name) => new()
        {
            Id = id, Name = name, TranslatedName = name, Type = type, Level = 70, Hp = 1, DamageRange = [1, 1], Enchantments = new byte[6],
            Resists = new byte[11]
        };

        private readonly MonsterData[] _portals =
        [
            Portal(ToTheOther, EEntityType.WARP, "a.500  600"), Portal(Back, EEntityType.WARP, "b 4750 9661"),
            Portal(Inside, EEntityType.GOTO, "c 700 750"), Portal(Nowhere, EEntityType.WARP, "d 90000 1"),
            Portal(Smith, EEntityType.NPC, "Ferreiro"), Portal(LongName, EEntityType.NPC, "Guardião do Portão do Sul"), Portal(NoName, EEntityType.NPC, ""),
        ];

        public Task LoadAsync(CancellationToken token = default) => monsters.LoadAsync(token);
        public MonsterData? GetMonster(uint id) => _portals.FirstOrDefault(x => x.Id == id) ?? monsters.GetMonster(id);
        public ImmutableArray<MonsterData> GetMonsters() => [.. monsters.GetMonsters(), .. _portals];
    }

    private static async Task<TestServer> StartAsync(Dictionary<string, string>? files = null)
    {
        var server = new TestServer
        {
            DataFiles = files ?? [],
            GameSettings = o => o.Portals.WarpSeconds = 0, // the wait has its own test
            MoreMaps = [$"{Other} {OtherX} {OtherY} 4 4"],
            ReplaceServices = services =>
            {
                var monsters = services.Single(x => x.ServiceType == typeof(IMonsterManager) && !x.IsKeyedService);
                services.Remove(monsters);
                services.AddSingleton<IMonsterManager>(provider =>
                    new WithPortals((IMonsterManager)ActivatorUtilities.CreateInstance(provider, monsters.ImplementationType!)));
            }
        };
        await server.InitializeAsync();
        return server;
    }

    private static async Task<PlayerEntity> OnTheMapAsync(TestServer server, string name, uint vid, CancellationToken ct)
    {
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = server.Player(name).Map?.GetEntity(vid) is not null);
            return seen;
        }, "the portal on the map", ct);
        return (PlayerEntity)server.Player(name);
    }

    /// <summary>S2-133: the big map gets the single NPCs and the open portals of the spawn files, before the game phase</summary>
    [Fact]
    public async Task AtTheEntry_TheMarksOfTheMapArrive_AndNoneForAMapWithoutThemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        static string Line(string type, int x, int y, uint vnum) => $"{type}\t{x}\t{y}\t0\t0\t0\t1\t1s\t100\t1\t{vnum}\n";
        await using var server = await StartAsync(new Dictionary<string, string>
        {
            ["group.txt"] = $"Group\tSmiths\n{{\n\tVnum\t900\n\tLeader\tSmith\t{Smith}\n\t1\tSmith\t{Smith}\n}}\n",
            [$"maps/{TestServer.MapName}/npc.txt"] = Line("m", 702, 700, Smith) + Line("m", 720, 700, ToTheOther) +
                Line("m", 700, 720, Inside) + Line("m", 710, 730, Nowhere) +
                Line("m", 690, 700, LongName) + Line("m", 690, 690, NoName) + Line("g", 680, 700, 900),
            [$"maps/{TestServer.MapName}/regen.txt"] = Line("m", 650, 650, TestServer.WildDog),
        });
        var (bot, _) = await server.EnterGameAsync("marks1", "Marks1", ct);
        await using var _ = bot;

        var log = bot.PacketLog.Where(e => !e.Sent).Select(e => e.Packet).ToList();
        var marks = log.OfType<NpcPositionList>().Should().ContainSingle().Subject;
        marks.Entries.Select(e => (e.Type, e.Name)).Should().Equal(((byte)1, "Ferreiro"), ((byte)3, "Portal"), ((byte)9, "Yongan"), ((byte)1, "Guardião do Portão do Su"));
        // from the corner of the map, in centimetres; what may walk stands up to 500 from its line
        foreach (var (entry, (x, y)) in marks.Entries.Zip(new[] { (70_200, 70_000), (72_000, 70_000), (70_000, 72_000), (69_000, 70_000) }))
        {
            entry.X.Should().BeInRange(x - 500, x + 500);
            entry.Y.Should().BeInRange(y - 500, y + 500);
        }
        log.IndexOf(marks).Should().BeLessThan(log.FindIndex(p => p is GcPhase { Phase: EPhase.GAME }));

        // the two of the group line stand there too, without a mark
        await server.OnTheTickAsync(() => server.Player("Marks1").Map!.Entities.OfType<MonsterEntity>().Count(m => m.Proto.Id == Smith).Should().Be(3));

        // the other map has no spawn file
        var portal = server.SpawnMonster(ToTheOther, TestServer.StartX + 2_000, TestServer.StartY);
        await OnTheMapAsync(server, "Marks1", portal.Vid, ct);
        var before = bot.PacketLog.Count;
        await bot.MoveToAsync(TestServer.StartX + 2_000, TestServer.StartY, ct);
        await server.FollowWarpAsync("marks1", bot, "Marks1", ct);
        await bot.SyncAsync(ct);
        ((PlayerEntity)server.Player("Marks1")).SpawnedOn!.Name.Should().Be(Other);
        bot.PacketLog.Skip(before).Should().NotContain(e => e.Packet is NpcPositionList);
    }

    /// <summary>He stands on a map that is not open, and so is the start of his kingdom: the entry is refused, and nothing of the map goes before it</summary>
    [Fact]
    public async Task WhoMayNotEnterTheMap_GetsNoMarks_AndTheStaffGetsThemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(new Dictionary<string, string>
        {
            [$"maps/{TestServer.MapName}/npc.txt"] = $"m\t702\t700\t0\t0\t0\t1\t1s\t100\t1\t{Smith}\n",
        });
        var (first, character) = await server.EnterGameAsync("marks3", "Marks3", ct);
        await first.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("marks3", ct);
        await server.OnTheTickAsync(() => server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Maps.Closed = [TestServer.MapName]);
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.PermissionUsers.Add(new PermUser { GroupId = PermGroup.OperatorGroup, PlayerId = character.Id });
            await db.SaveChangesAsync(ct);
        }

        var (staff, _) = await server.EnterGameAsync("marks3", "Marks3", ct);
        staff.PacketLog.Should().ContainSingle(e => e.Packet is NpcPositionList);
        await staff.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("marks3", ct);
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().PermissionUsers.Where(x => x.PlayerId == character.Id).ExecuteDeleteAsync(ct);
        }

        await using var refused = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "marks3", TestServer.Password, cancellationToken: ct);
        await refused.CreateOrSelectCharacterAsync("Marks3", EPlayerClassGendered.SURA_MALE, ct);
        await refused.EnterGameAsync(ct); // the game phase comes after the marks, so they would be in the log by now

        refused.PacketLog.Should().NotContain(e => e.Packet is NpcPositionList);
        await server.WaitOnTheTickAsync(() => server.World.GetPlayer("Marks3") is null, "nobody let in", ct);
    }

    /// <summary>S2-133: the map has marks, its copy at the same place has none</summary>
    [Fact]
    public async Task ACopyOfAMapWithMarks_SendsNoneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(new Dictionary<string, string>
        {
            [$"maps/{TestServer.MapName}/npc.txt"] = $"m\t702\t700\t0\t0\t0\t1\t1s\t100\t1\t{Smith}\n",
        });
        var (bot, _) = await server.EnterGameAsync("marks2", "Marks2", ct);
        await using var _ = bot;
        bot.PacketLog.Should().ContainSingle(e => e.Packet is NpcPositionList);
        var before = bot.PacketLog.Count;

        await server.WaitOnTheTickAsync(() => server.Player("Marks2").Map is not null, "on the map", ct);
        await server.OnTheTickAsync(() =>
        {
            var player = (PlayerEntity)server.Player("Marks2");
            var world = (World)server.World;
            var at = (TestServer.StartX, TestServer.StartY);
            world.Enter(player.Player.Id, world.MakeCopy(TestServer.MapName, owner: -1)!, at, at).Should().NotBeNull();
            player.EnterCopy(TestServer.StartX, TestServer.StartY);
        });
        await server.FollowWarpAsync("marks2", bot, "Marks2", ct);
        await bot.SyncAsync(ct);

        ((Map)((PlayerEntity)server.Player("Marks2")).SpawnedOn!).IsCopy.Should().BeTrue();
        bot.PacketLog.Skip(before).Should().NotContain(e => e.Packet is NpcPositionList);
    }

    [Fact]
    public async Task ABoundStack_IsShownAsBound_AgainOnTheOtherMapAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var portal = server.SpawnMonster(ToTheOther, TestServer.StartX + 2_000, TestServer.StartY);
        var (bot, _) = await server.EnterGameAsync("portal1", "Portal1", ct);
        await using var _ = bot;
        await OnTheMapAsync(server, "Portal1", portal.Vid, ct);
        await server.GiveItemAsync(server.Player("Portal1"), TestServer.StackPotion, i => (i.Count, i.Bound) = (7, true));
        await server.GiveItemAsync(server.Player("Portal1"), TestServer.StackPotion, i => (i.Count, i.Bound) = (3, false));
        await bot.SyncAsync(ct); // the two gifts have arrived: they are not counted as what the warp sends
        await bot.MoveToAsync(TestServer.StartX + 2_000, TestServer.StartY, ct);
        var before = bot.PacketLog.Count;
        await server.FollowWarpAsync("portal1", bot, "Portal1", ct);
        await bot.SyncAsync(ct);

        var after = bot.PacketLog.Skip(before).Where(e => !e.Sent && e.Packet is SetItem { ItemId: TestServer.StackPotion }).Select(e => (SetItem)e.Packet).ToList();
        after.Single(s => s.Count == 7).AntiFlags.Should().NotBe(0u);
        after.Single(s => s.Count == 3).AntiFlags.Should().Be(0u);
    }

    [Fact]
    public async Task WhoWalksIntoAWarp_IsOnTheOtherMap_StaysThere_AndCanComeBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var portal = server.SpawnMonster(ToTheOther, TestServer.StartX + 2_000, TestServer.StartY);
        server.SpawnMonster(Back, ArriveX + 400, ArriveY);
        server.SpawnMonster(Nowhere, TestServer.StartX, TestServer.StartY + 2_000);
        var (bot, _) = await server.EnterGameAsync("portal1", "Portal1", ct);
        await using var _ = bot;
        var (far, _) = await server.EnterGameAsync("portal2", "Portal2", ct);
        await using var __ = far;
        await OnTheMapAsync(server, "Portal1", portal.Vid, ct);

        await far.MoveToAsync(TestServer.StartX + 1_600, TestServer.StartY, ct); // 400 units from it
        await bot.MoveToAsync(TestServer.StartX + 2_000, TestServer.StartY, ct);
        var warp = await server.FollowWarpAsync("portal1", bot, "Portal1", ct);

        (warp.PositionX, warp.PositionY).Should().Be((ArriveX, ArriveY));
        var player = (PlayerEntity)server.Player("Portal1");
        player.SpawnedOn!.Name.Should().Be(Other);
        await server.OnTheTickAsync(() => (player.PositionX, player.PositionY).Should().Be((ArriveX, ArriveY)));
        await bot.MoveToAsync(ArriveX - 300, ArriveY, ct); // away from the portal back
        await bot.SyncAsync(ct);
        player.WarpTo.Should().BeNull("the arrival does not send him back");
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.Player("Portal2").PositionX == TestServer.StartX + 1_600), "the other bot arrived", ct);
        await far.SyncAsync(ct);
        far.PacketLog.Should().NotContain(x => x.Packet is Warp);
        server.Player("Portal2").Map!.Name.Should().Be(TestServer.MapName);

        await bot.MoveToAsync(ArriveX + 400, ArriveY, ct);
        await server.FollowWarpAsync("portal1", bot, "Portal1", ct);
        ((PlayerEntity)server.Player("Portal1")).SpawnedOn!.Name.Should().Be(TestServer.MapName);
        server.Logs.Should().ContainSingle(x => x.Contains("(d 90000 1)") && x.Contains(TestServer.MapName) && x.Contains("is closed"));
    }

    [Fact]
    public async Task WhoWalksIntoAGoto_IsElsewhereOnTheSameMap_WithNoReconnectionAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var portal = server.SpawnMonster(Inside, TestServer.StartX + 2_000, TestServer.StartY);
        var (bot, _) = await server.EnterGameAsync("portal3", "Portal3", ct);
        await using var _ = bot;
        var player = await OnTheMapAsync(server, "Portal3", portal.Vid, ct);

        await bot.MoveToAsync(TestServer.StartX + 2_000, TestServer.StartY, ct);

        var shown = await bot.WaitForAsync<SpawnCharacter>(x => x.Vid == player.Vid && x.PositionX == InsideX, HeadlessClient.DefaultTimeout, ct);
        shown.PositionY.Should().Be(InsideY);
        await bot.SyncAsync(ct);
        await server.OnTheTickAsync(() => (player.PositionX, player.PositionY, player.Map!.Name).Should().Be((InsideX, InsideY, TestServer.MapName)));
        bot.PacketLog.Should().NotContain(x => x.Packet is Warp);
        await bot.MoveToAsync(InsideX + 300, InsideY, ct); // the server and the client agree on where he is
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.PositionX == InsideX + 300), "he walks on from there", ct);
    }
}

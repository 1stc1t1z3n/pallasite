using System.Collections.Immutable;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.Teleporters;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A realm opens its maps one by one (Game:Maps:Closed): a portal answers, a teleporter does not offer, a login goes to the town</summary>
public sealed class ClosedMapsTests
{
    private const uint ToTheOther = 10_001;
    private const string Other = "metin2_map_other";

    private sealed class WithPortals(IMonsterManager monsters) : IMonsterManager, ILoadable
    {
        private readonly MonsterData[] _portals =
        [
            new() { Id = ToTheOther, Name = "a.500  600", TranslatedName = "a", Type = EEntityType.WARP, Level = 70, Hp = 1, DamageRange = [1, 1], Enchantments = new byte[6], Resists = new byte[11] }
        ];

        public Task LoadAsync(CancellationToken token = default) => monsters.LoadAsync(token);
        public MonsterData? GetMonster(uint id) => _portals.FirstOrDefault(x => x.Id == id) ?? monsters.GetMonster(id);
        public ImmutableArray<MonsterData> GetMonsters() => [.. monsters.GetMonsters(), .. _portals];
    }

    private static async Task<TestServer> StartAsync(bool closed = true, byte otherMinLevel = 0)
    {
        var server = new TestServer
        {
            GameSettings = o =>
            {
                o.Portals.WarpSeconds = 0;
                if (closed) o.Maps.Closed = [Other];
                if (otherMinLevel > 0) o.Portals.MinLevel[Other] = otherMinLevel;
            },
            MoreMaps = [$"{Other} 0 0 4 4"],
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

    private static Task<ChatOutcoming> TextAsync(HeadlessClient bot, string text, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.INFO && m.Message == text, HeadlessClient.DefaultTimeout, ct);

    [Fact]
    public async Task APortalToAClosedMap_Answers_LeavesThePlayerWhereHeIs_AndLetsTheStaffThroughAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var portal = server.SpawnMonster(ToTheOther, TestServer.StartX + 1_000, TestServer.StartY);
        var (bot, _) = await server.EnterGameAsync("closed1", "Closed1", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Closed1");
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = player.Map?.GetEntity(portal.Vid) is not null);
            return seen;
        }, "the portal on the map", ct);

        await bot.MoveToAsync(TestServer.StartX + 1_000, TestServer.StartY, ct);
        await TextAsync(bot, Texts.Travel.MapClosed.Format(Language.Pt), ct);
        await bot.SyncAsync(ct);

        player.WarpTo.Should().BeNull();
        bot.PacketLog.Should().NotContain(x => x.Packet is Warp);
        player.Map!.Name.Should().Be(TestServer.MapName);

        await server.OnTheTickAsync(() => player.Groups.Add(Guid.NewGuid())); // staff
        await bot.MoveToAsync(TestServer.StartX + 650, TestServer.StartY, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.PositionX == TestServer.StartX + 650), $"he walked out of the portal ({player.PositionX})", ct);
        await bot.MoveToAsync(TestServer.StartX + 1_000, TestServer.StartY, ct);
        await bot.WaitForAsync<Warp>(_ => true, HeadlessClient.DefaultTimeout, ct); // the staff is let through (the group is not saved: no reconnection here)
        player.WarpTo.Should().NotBeNull();
    }

    [Fact]
    public async Task ATeleporterDoesNotOfferAClosedMap_AndTakesNoYangAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        server.Services.GetRequiredService<TeleporterManager>().Set([TeleporterFile.Parse("guide.json", $$"""
            { "id": "guide", "npc": {{TestServer.WildDog}}, "destinations": [
              { "id": "open", "name": { "pt": "Aberto", "en": "Open" }, "map": "{{TestServer.MapName}}", "x": {{TeleporterServer.ArrivalX}}, "y": {{TeleporterServer.ArrivalY}}, "price": 10 },
              { "id": "shut", "name": { "pt": "Fechado", "en": "Shut" }, "map": "{{Other}}", "x": 500, "y": 600, "price": 10 }
            ] }
            """)]);
        var (bot, _) = await server.EnterGameAsync("closed2", "Closed2", ct);
        await using var _ = bot;
        var player = server.Player("Closed2");
        await server.OnTheTickAsync(() => player.SetPoint(EPoint.GOLD, 1000));
        var npc = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ClickNpc { Vid = npc.Vid }, ct);
        var menu = await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("[QUESTION", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);

        menu.Source.Should().Contain("Aberto").And.NotContain("Fechado");
        player.GetPoint(EPoint.GOLD).Should().Be(1000);
    }

    [Fact]
    public async Task ATeleporterAsksTheLimitsOfTheMapBeforeThePrice_AndTakesNoYangAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(closed: false, otherMinLevel: 50);
        server.Services.GetRequiredService<TeleporterManager>().Set([TeleporterFile.Parse("guide.json", $$"""
            { "id": "guide", "npc": {{TestServer.WildDog}}, "destinations": [
              { "id": "far", "name": { "pt": "Longe", "en": "Far" }, "map": "{{Other}}", "x": 500, "y": 600, "price": 10 }
            ] }
            """)]);
        var (bot, _) = await server.EnterGameAsync("closed4", "Closed4", ct);
        await using var _ = bot;
        var player = server.Player("Closed4");
        await server.OnTheTickAsync(() => player.SetPoint(EPoint.GOLD, 1000));
        var npc = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new ClickNpc { Vid = npc.Vid }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("[QUESTION", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);

        await TextAsync(bot, Texts.Travel.Level.Format(Language.Pt, 50), ct);
        player.GetPoint(EPoint.GOLD).Should().Be(1000, "the price is taken after the limits of the map");
    }

    [Fact]
    public async Task ACharacterSavedOnAClosedMap_LogsInAtTheTownAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var (bot, _) = await server.EnterGameAsync("closed3", "Closed3", ct);
        await bot.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("closed3", ct);
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.Where(x => x.Name == "Closed3")
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.PositionX, 50_000).SetProperty(p => p.PositionY, 60_000), ct);
        }

        var (again, _) = await server.EnterGameAsync("closed3", "Closed3", ct);
        await using var _ = again;

        var player = server.Player("Closed3");
        player.Map!.Name.Should().Be(TestServer.MapName);
        await server.OnTheTickAsync(() => (player.PositionX, player.PositionY).Should().Be((475_000, 966_100)));
    }

    [Fact]
    public async Task ADungeonGuideWhoseBaseMapIsClosed_RefusesTheLeaderAndTheMember_AndTheStaffLeaderWithAMemberToo_Async()
    {
        const string Base = "metin2_map_base";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string>
            {
                ["base.json"] = """
                    { "id": "test_cave", "map": "metin2_map_base",
                      "entry": { "map": "metin2_map_a1", "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
                      "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 }, "timeLimitSeconds": 600 }
                    """,
            },
            MoreMaps = [$"{Base} 0 0 4 4"],
            GameSettings = o =>
            {
                o.Dungeons.EntryEverySeconds = 0;
                o.Maps.Closed = [Base];
            },
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (lead, _) = await server.EnterGameAsync("closedg1", "ClosedG1", ct);
        await using var _a = lead;
        var (guest, _) = await server.EnterGameAsync("closedg2", "ClosedG2", ct);
        await using var _b = guest;
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = server.Player("ClosedG1").Map?.GetEntity(guard.Vid) is not null);
            return seen;
        }, "the guard on the map", ct);
        var closed = Texts.Travel.MapClosed.Format(Language.Pt);

        // alone, not staff
        await lead.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await TextAsync(lead, closed, ct);

        // staff, with a member who is not
        await server.OnTheTickAsync(() => server.Player("ClosedG1").Groups.Add(Guid.NewGuid()));
        await lead.SendAsync(new PartyInviteRequest { Vid = server.Player("ClosedG2").Vid }, ct);
        await guest.WaitForAsync<PartyInvite>(p => p.LeaderVid == server.Player("ClosedG1").Vid, HeadlessClient.DefaultTimeout, ct);
        await guest.SendAsync(new PartyInviteAnswer { LeaderVid = server.Player("ClosedG1").Vid, Accept = 1 }, ct);
        await lead.WaitForAsync<PartyLink>(p => p.Pid == server.Player("ClosedG2").Player.Id, HeadlessClient.DefaultTimeout, ct);
        await lead.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await lead.WaitForAsync<ChatOutcoming>(m => m.Message == closed && lead.PacketLog.Count(x => x.Packet is ChatOutcoming c && c.Message == closed) >= 2,
            HeadlessClient.DefaultTimeout, ct);

        lead.PacketLog.Should().NotContain(x => x.Packet is Warp);
        server.Player("ClosedG1").Map!.Name.Should().Be(TestServer.MapName);
    }

    [Fact]
    public async Task EveryOtherWayIn_IsRefused_TheStaffSummonsAndACopyOfAClosedMapAreNotAsync()
    {
        const string Base = "metin2_map_base";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { MoreMaps = [$"{Base} 0 0 4 4"], GameSettings = o => o.Maps.Closed = [Base] };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("closedw1", "ClosedW1", ct);
        await using var _a = bot;
        var player = (PlayerEntity)server.Player("ClosedW1");

        // a quest, a feature, /goto of a player: IPlayerEntity.Teleport
        await server.OnTheTickAsync(() => player.Teleport(50_000, 60_000));
        await TextAsync(bot, Texts.Travel.MapClosed.Format(Language.Pt), ct);
        player.WarpTo.Should().BeNull();

        // the copy of a closed map is entered as the server does
        await server.OnTheTickAsync(() =>
        {
            var world = (Pallasite.Game.World.World)server.World;
            var copy = world.MakeCopy(Base, owner: -1)!;
            world.Enter(player.Player.Id, copy, (50_000, 60_000), (TestServer.StartX, TestServer.StartY)).Should().NotBeNull();
            player.EnterCopy(50_000, 60_000);
        });
        player.WarpTo.Should().Be((50_000, 60_000));
    }

    [Fact]
    public async Task AStaffSummons_BringsAPlayerToAClosedMap_AndAnExitOnOneGoesToTheStartAsync()
    {
        const string Base = "metin2_map_base";
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { MoreMaps = [$"{Base} 0 0 4 4"], GameSettings = o => o.Maps.Closed = [Base] };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("closedw2", "ClosedW2", ct);
        await using var _a = bot;
        var (bot2, _) = await server.EnterGameAsync("closedw3", "ClosedW3", ct);
        await using var _b = bot2;
        var player = (PlayerEntity)server.Player("ClosedW2");
        var other = (PlayerEntity)server.Player("ClosedW3");

        await server.OnTheTickAsync(() => player.Summon(50_000, 60_000));
        player.WarpTo.Should().Be((50_000, 60_000));

        // the exit of a copy that is on a map that is not open: not the exit, the start of the kingdom
        await server.OnTheTickAsync(() =>
        {
            var world = (Pallasite.Game.World.World)server.World;
            var copy = world.MakeCopy(TestServer.MapName, owner: -2)!;
            world.Enter(other.Player.Id, copy, (TestServer.StartX + 100, TestServer.StartY), (50_000, 60_000)).Should().NotBeNull();
            other.LeaveToExit();
        });
        other.WarpTo.Should().NotBeNull().And.NotBe((50_000, 60_000));
    }

    [Fact]
    public async Task AMapThatNoMapHas_StopsTheStartAsync()
    {
#pragma warning disable CA2000 // disposed in the finally, where the host that stopped says its error again
        var server = new TestServer { GameSettings = o => o.Maps.Closed = ["no_such_map"] };
#pragma warning restore CA2000
        try
        {
            var act = async () => await server.InitializeAsync();

            (await act.Should().ThrowAsync<Exception>()).Which.ToString().Should().Contain("Game:Maps:Closed has no_such_map");
        }
        finally
        {
            try
            {
                await server.DisposeAsync();
            }
            catch (FatalLoadException)
            {
                // the host that stopped says it again
            }
        }
    }
}

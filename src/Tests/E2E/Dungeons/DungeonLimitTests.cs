using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Packets.Party;
using Pallasite.API.Packets.Quest;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Extensions;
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

/// <summary>The monsters that the copies of the server may hold together (docs/design/dungeons/dungeon-pieces.md, P3)</summary>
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

    private static TestServer NewServer(int ofCopies, int consent = 0) => new()
    {
        Dungeons = new Dictionary<string, string>
        {
            // 80 monsters of a number at once of 100: room to see both what lives and the half
            ["boss_cave.json"] = """
                {
                  "id": "boss_cave", "map": "metin2_map_a1",
                  "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
                  "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
                  "timeLimitSeconds": 600, "monstersAtOnce": 100,
                  "phases": [ { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 101, "x": 860, "y": 860, "count": 80 } ], "until": { "killed": "all" } } ]
                }
                """,
        },
        GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds, o.Dungeons.MaxMonstersOfCopies) =
            (0, consent, 0, 0, ofCopies),
    };

    private static async Task<(HeadlessClient Bot, PlayerEntity Player)> AtTheGuardAsync(TestServer server, uint guard, string name, string character, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name, character, ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.Player(character).Map?.GetEntity(guard) is not null), "the guard", ct);
        return (bot, (PlayerEntity)server.Player(character));
    }

    private static int Told(HeadlessClient bot, Func<string, bool> which) =>
        bot.PacketLog.Count(e => e.Packet is ChatOutcoming chat && which(chat.Message));

    [Fact]
    public async Task ACopyCountsWhatLivesInIt_NeverUnderHalf_AndNothingOnceWonOrClosingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer(1000);
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (bot, player) = await AtTheGuardAsync(server, guard.Vid, "conta1", "Conta1", ct);
        await using var _bot = bot;
        await bot.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("conta1", bot, "Conta1", ct);
        player = (PlayerEntity)server.Player("Conta1");
        var (copy, run) = await server.RunOfAsync(player);
        var dungeons = server.Services.GetRequiredService<DungeonManager>();
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run.Alive == 80), "the floor", ct);
        (await server.ReadAsync(dungeons.HeldMonsters)).Should().Be(80, "what lives in it");

        Task KillAsync(int count) => server.OnTheTickAsync(() =>
        {
            foreach (var monster in run.AliveMonsters.Take(count).ToList()) monster.Damage(player, EDamageType.NORMAL, 1_000_000);
        });

        await KillAsync(60);
        (await server.ReadAsync(dungeons.HeldMonsters)).Should().Be(50, "never under half its number at once");

        // a second copy counts whole: 50 and 100
        var (other, _) = await AtTheGuardAsync(server, guard.Vid, "conta2", "Conta2", ct);
        await using var _other = other;
        var options = server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Dungeons;
        await server.OnTheTickAsync(() => options.MaxMonstersOfCopies = 149);
        await other.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await other.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Dungeons.ServerBusy.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        (await server.ReadAsync(() => dungeons.RunningCount)).Should().Be(1);

        await KillAsync(20);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run.Now == DungeonRun.Stage.Won), "the win", ct);
        (await server.ReadAsync(dungeons.HeldMonsters)).Should().Be(0, "a won copy puts nothing more");

        await server.OnTheTickAsync(() => options.MaxMonstersOfCopies = 1000);
        await other.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("conta2", other, "Conta2", ct);
        var (second, _) = await server.RunOfAsync((PlayerEntity)server.Player("Conta2"));
        (await server.ReadAsync(() =>
        {
            second.Closing = true; // as a broken one, or one that nobody acts in
            return dungeons.HeldMonsters();
        })).Should().Be(0);
    }

    [Fact]
    public async Task TwoEntriesInOneTick_PassTheLimitByNoneAndTheStaffAreToldOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer(199);
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (staff, watcher) = await AtTheGuardAsync(server, guard.Vid, "vigia1", "Vigia1", ct);
        await using var _staff = staff;
        var (a, first) = await AtTheGuardAsync(server, guard.Vid, "par1", "Par1", ct);
        await using var _a = a;
        var (b, second) = await AtTheGuardAsync(server, guard.Vid, "par2", "Par2", ct);
        await using var _b = b;
        await server.OnTheTickAsync(() => watcher.Groups.Add(PermGroup.OperatorGroup));
        var dungeons = server.Services.GetRequiredService<DungeonManager>();
        var options = server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Dungeons;

        var went = await server.ReadAsync(() => (dungeons.TryEnter(first, dungeons.Get("boss_cave")!), dungeons.TryEnter(second, dungeons.Get("boss_cave")!)));

        went.Should().Be((true, false));
        await b.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Dungeons.ServerBusy.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        // 100 of 199 is not past four fifths: the refusal is what tells the staff
        await staff.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Dungeons.ServerFilling.Format(Language.Pt, 100, 199), HeadlessClient.DefaultTimeout, ct);

        // past four fifths a moment later: not said again within ten minutes
        await server.OnTheTickAsync(() => options.MaxMonstersOfCopies = 110);
        await server.ReadAsync(() => dungeons.TryEnter(second, dungeons.Get("boss_cave")!));
        await b.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Dungeons.ServerBusy.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        await staff.SyncAsync(ct);
        Told(staff, m => m.Contains("monstros ocupados", StringComparison.Ordinal)).Should().Be(1);
    }

    [Fact]
    public async Task TheMemberWhoSaidYes_ReadsThatTheServerIsBusyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer(1000, consent: 20);
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, leader) = await AtTheGuardAsync(server, guard.Vid, "sim1", "Sim1", ct);
        await using var _a = a;
        var (b, member) = await AtTheGuardAsync(server, guard.Vid, "sim2", "Sim2", ct);
        await using var _b = b;
        await a.SendAsync(new PartyInviteRequest { Vid = member.Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == leader.Vid, HeadlessClient.DefaultTimeout, ct);
        await b.SendAsync(new PartyInviteAnswer { LeaderVid = leader.Vid, Accept = 1 }, ct);
        await a.WaitForAsync<PartyLink>(p => p.Pid == member.Player.Id, HeadlessClient.DefaultTimeout, ct);

        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await b.WaitForAsync<QuestScript>(_ => true, HeadlessClient.DefaultTimeout, ct);
        // the server filled while he was thinking
        await server.OnTheTickAsync(() => server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Dungeons.MaxMonstersOfCopies = 99);
        await b.SendAsync(new QuestAnswer { Answer = 0 }, ct);

        await b.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Dungeons.ServerBusy.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        await a.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Dungeons.ServerBusy.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
    }

    [Fact]
    public async Task WithTheServerFull_NoNewCopyOpensAndNothingIsTaken_ButTheRunningOneTakesItsPlayerBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = Cave.Replace("27001", $"{TestServer.UselessItem}", StringComparison.Ordinal) },
            // room for one copy of the file, not for a second one beside the half of the first
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds, o.Dungeons.MaxMonstersOfCopies) =
                (0, 0, 0, 0, DungeonFile.MaxMonstersAtOnce * 3 / 2 - 1),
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

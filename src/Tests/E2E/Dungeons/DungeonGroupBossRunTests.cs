using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.Game.Dungeons;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;
using Texts = Pallasite.Game.Texts;

namespace E2E;

/// <summary>What the whole runs of DG-26 share: a clock both of the server's readings follow, and bots that play as a party</summary>
internal static class WholeRun
{
    public static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    public sealed class Clock : TimeProvider
    {
        private long _ahead;

        public void Advance(TimeSpan by) => Interlocked.Add(ref _ahead, by.Ticks);

        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + TimeSpan.FromTicks(Interlocked.Read(ref _ahead));

        public override long GetTimestamp() => base.GetTimestamp() + Interlocked.Read(ref _ahead) / TimeSpan.TicksPerSecond * TimestampFrequency;
    }

    public static Task UntilAsync(TestServer server, Func<bool> holds, string what) =>
        TestServer.WaitUntilAsync(async () => await server.ReadAsync(holds), what, TestContext.Current.CancellationToken);

    public static PlayerEntity Player(TestServer server, string name) => (PlayerEntity)server.Player(name);

    public static async Task<HeadlessClient> EnterAsync(TestServer server, string name, uint guard)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, TestContext.Current.CancellationToken);
        await UntilAsync(server, () => Player(server, name).Map?.GetEntity(guard) is not null, "the guard");
        return bot;
    }

    public static async Task InviteAsync(TestServer server, HeadlessClient leader, string leaderName, HeadlessClient member, string memberName)
    {
        var ct = TestContext.Current.CancellationToken;
        var (from, to) = (Player(server, leaderName), Player(server, memberName));
        await leader.SendAsync(new PartyInviteRequest { Vid = to.Vid }, ct);
        await member.WaitForAsync<PartyInvite>(p => p.LeaderVid == from.Vid, Timeout, ct);
        await member.SendAsync(new PartyInviteAnswer { LeaderVid = from.Vid, Accept = 1 }, ct);
        await leader.WaitForAsync<PartyLink>(p => p.Pid == to.Player.Id, Timeout, ct);
    }

    public static Task WarpAsync(TestServer server, params (HeadlessClient Bot, string Name)[] who) =>
        Task.WhenAll(who.Select(x => server.FollowWarpAsync(x.Name.ToLowerInvariant(), x.Bot, x.Name, TestContext.Current.CancellationToken,
            TimeSpan.FromSeconds(30))));

    /// <summary>Every living monster of the run that <paramref name="which"/> takes falls to <paramref name="by"/></summary>
    public static Task KillAsync(TestServer server, DungeonRun run, PlayerEntity by, Func<MonsterEntity, bool> which) =>
        server.OnTheTickAsync(() =>
        {
            foreach (var monster in run.AliveMonsters.Where(m => !m.Dead && which(m)).ToList()) monster.Damage(by, EDamageType.NORMAL, 1_000_000);
        });
}

/// <summary>
/// DG-26: two made-up group bosses with the pieces of docs/design/dungeons/dungeon-pieces.md one after another, each played by two bots from the guard to the
/// way out. Each piece has its own tests; here they are in one run
/// </summary>
public sealed class DungeonGroupBossRunTests
{
    private const uint Boss = 21_201, Shell = 21_202, Silk = 21_203, Egg = 21_204, Grunt = 21_205;
    private const uint Key = TestServer.UselessItem;

    private static string Temple => $$"""
        {
          "id": "made_up_temple", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 2, "maxPlayers": 8, "x": 800, "y": 800,
                     "takes": { "item": {{Key}}, "count": 1, "from": "each" }, "shutSeconds": 600 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 300, "wonSeconds": 2, "noDrops": [ {{Shell}}, {{Silk}} ],
          "phases": [
            { "at": { "x": 800, "y": 800 }, "until": { "killed": {{Boss}} }, "limitSeconds": 300,
              "spawn": [ { "monster": {{Boss}}, "x": 808, "y": 808 }, { "oneOf": [ {{Shell}}, {{Silk}} ], "x": 830, "y": 830, "count": 2, "backAfterSeconds": 30 } ],
              "bossAids": [ { "monster": {{Shell}}, "shields": true }, { "monster": {{Silk}}, "shields": true } ],
              "lifeBack": [ { "monster": {{Boss}}, "percent": 100, "every": 3 } ],
              "boss": { "plainBlows": false, "moves": [
                { "id": "sweep", "slot": 1, "pause": [120, 120], "reach": 40, "kind": "magic", "damage": [20, 20], "hitAfter": 1, "hold": 1 } ] } }
          ]
        }
        """;

    private static string Burrow => $$"""
        {
          "id": "made_up_burrow", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 2, "maxPlayers": 8, "x": 800, "y": 800,
                     "takes": { "item": {{Key}}, "count": 1, "from": "leader" }, "everyHours": 1, "everyHoursFor": "leader" },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 300, "wonSeconds": 2,
          "phases": [
            { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": {{Grunt}}, "x": 815, "y": 815, "count": 2 } ], "until": { "killed": "all" } },
            { "at": { "x": 830, "y": 800 }, "spawn": [ { "monster": {{Boss}}, "x": 842, "y": 800 }, { "monster": {{Egg}}, "x": 850, "y": 815, "count": 3 } ],
              "bossAids": [ { "monster": {{Egg}}, "strengthOf": 6 } ], "until": { "killed": {{Boss}} } }
          ]
        }
        """;

    private static async Task<(TestServer Server, WholeRun.Clock Clock, uint Guard)> StartAsync(string file)
    {
        var clock = new WholeRun.Clock();
#pragma warning disable CA2000 // the caller disposes it
        var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { [(file.Contains("temple", StringComparison.Ordinal) ? "made_up_temple" : "made_up_burrow") + ".json"] = file },
            Copies = [Boss, Shell, Silk, Egg, Grunt],
            ReplaceServices = s => s.AddSingleton<TimeProvider>(clock),
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
        };
#pragma warning restore CA2000
        await server.InitializeAsync();
        return (server, clock, server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY).Vid);
    }

    private static bool Out(TestServer server, string name, uint guard) =>
        WholeRun.Player(server, name) is { CopyPlace: null } p && p.Map?.GetEntity(guard) is not null;

    private static int Keys(TestServer server, string name) => WholeRun.Player(server, name).SpendableOf(Key);

    [Fact]
    public async Task AKeyFromEach_StonesAndMoves_AndThePlaceShutToTheNextGroupAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, clock, guard) = await StartAsync(Temple);
        await using var _server = server;
        await using var a = await WholeRun.EnterAsync(server, "Templo1", guard);
        await using var b = await WholeRun.EnterAsync(server, "Templo2", guard);
        await using var c = await WholeRun.EnterAsync(server, "Templo3", guard);
        await using var d = await WholeRun.EnterAsync(server, "Templo4", guard);
        await WholeRun.InviteAsync(server, a, "Templo1", b, "Templo2");
        await WholeRun.InviteAsync(server, c, "Templo3", d, "Templo4");
        foreach (var n in new[] { 1, 2, 3, 4 }) await server.GiveItemAsync(WholeRun.Player(server, "Templo" + n), Key);

        await a.SendAsync(new ClickNpc { Vid = guard }, ct);
        await WholeRun.WarpAsync(server, (a, "Templo1"), (b, "Templo2"));
        var (first, second) = (WholeRun.Player(server, "Templo1"), WholeRun.Player(server, "Templo2"));
        (await server.ReadAsync(() => (Keys(server, "Templo1"), Keys(server, "Templo2")))).Should().Be((0, 0));
        var (_, run) = await server.RunOfAsync(first);
        await WholeRun.UntilAsync(server, () => run is { Phase: 0, Alive: 3 }, "the boss and its two stones");
        var boss = await server.ReadAsync(() => run.AliveMonsters.Single(m => m.Proto.Id == Boss));
        var whole = await server.ReadAsync(() => boss.Health);
        bool Stone(MonsterEntity m) => m.Proto.Id != Boss;

        // the stones hold it, and its move reaches both
        await server.OnTheTickAsync(() => boss.Damage(first, EDamageType.NORMAL, 10));
        (await server.ReadAsync(() => boss.Health)).Should().Be(whole, "a stone stands");
        foreach (var (bot, player) in new[] { (a, first), (b, second) })
        {
            await bot.WaitForAsync<CharacterMoveOut>(m => m.Vid == boss.Vid && m.MovementType == CharacterMovementType.MOB_SKILL, WholeRun.Timeout, ct);
            await bot.WaitForAsync<DamageInfo>(x => x.Vid == player.Vid && x.Damage == 20, WholeRun.Timeout, ct);
        }

        // they come back, and the shield with them; broken again, a blow counts and the life comes back
        await WholeRun.KillAsync(server, run, first, Stone);
        clock.Advance(TimeSpan.FromSeconds(31));
        await WholeRun.UntilAsync(server, () => run.Alive == 3, "the stones again");
        await server.OnTheTickAsync(() => boss.Damage(second, EDamageType.NORMAL, 10));
        (await server.ReadAsync(() => boss.Health)).Should().Be(whole, "the stones are back");
        await WholeRun.KillAsync(server, run, second, Stone);
        var hurt = await server.ReadAsync(() =>
        {
            boss.Damage(second, EDamageType.NORMAL, 10);
            return boss.Health;
        });
        hurt.Should().BeLessThan(whole);
        clock.Advance(TimeSpan.FromSeconds(4));
        await WholeRun.UntilAsync(server, () => boss.Health == whole, "its life back");
        await WholeRun.KillAsync(server, run, first, m => m == boss);
        await WholeRun.UntilAsync(server, () => run.Now == DungeonRun.Stage.Won, "the win");
        await WholeRun.WarpAsync(server, (a, "Templo1"), (b, "Templo2"));
        (await server.ReadAsync(() => (WholeRun.Player(server, "Templo1").CopyPlace, WholeRun.Player(server, "Templo2").CopyPlace))).Should().Be((null, null));

        // one group at a time: the place stays shut after the first one left, and the next keeps its keys
        await WholeRun.UntilAsync(server, () => WholeRun.Player(server, "Templo3").Map?.GetEntity(guard) is not null, "the guard");
        await c.SendAsync(new ClickNpc { Vid = guard }, ct);
        await c.WaitForAsync<ChatOutcoming>(m => Enumerable.Range(1, 10).Any(n => m.Message == Texts.Dungeons.Shut.Format(Language.Pt, n)), WholeRun.Timeout, ct);
        (await server.ReadAsync(() => (Keys(server, "Templo3"), Keys(server, "Templo4")))).Should().Be((1, 1));

        clock.Advance(TimeSpan.FromSeconds(600));
        await c.SendAsync(new ClickNpc { Vid = guard }, ct);
        await WholeRun.WarpAsync(server, (c, "Templo3"), (d, "Templo4"));
        (await server.ReadAsync(() => (Keys(server, "Templo3"), Keys(server, "Templo4")))).Should().Be((0, 0));
    }

    [Fact]
    public async Task AKeyFromTheLeader_EggsThatCount_AndAWaitForTheLeaderAloneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, _, guard) = await StartAsync(Burrow);
        await using var _server = server;
        await using var a = await WholeRun.EnterAsync(server, "Toca1", guard);
        await using var b = await WholeRun.EnterAsync(server, "Toca2", guard);
        await WholeRun.InviteAsync(server, a, "Toca1", b, "Toca2");
        await server.GiveItemAsync(WholeRun.Player(server, "Toca1"), Key);

        await a.SendAsync(new ClickNpc { Vid = guard }, ct);
        await WholeRun.WarpAsync(server, (a, "Toca1"), (b, "Toca2"));
        var first = WholeRun.Player(server, "Toca1");
        (await server.ReadAsync(() => Keys(server, "Toca1"))).Should().Be(0);
        var (_, run) = await server.RunOfAsync(first);
        await WholeRun.UntilAsync(server, () => run is { Phase: 0, Alive: 2 }, "the first room");
        await WholeRun.KillAsync(server, run, first, _ => true);
        await WholeRun.UntilAsync(server, () => run is { Phase: 1, Alive: 4 }, "the boss and its eggs");

        var (boss, three, one) = await server.ReadAsync(() =>
        {
            var monster = run.AliveMonsters.Single(m => m.Proto.Id == Boss);
            var before = monster.Health;
            monster.Damage(first, EDamageType.NORMAL, 10); // 6 / (3 + 1)
            var standing = before - monster.Health;
            foreach (var egg in run.AliveMonsters.Where(m => m.Proto.Id == Egg).Take(2).ToList()) egg.Damage(first, EDamageType.NORMAL, 1_000_000);
            before = monster.Health;
            monster.Damage(first, EDamageType.NORMAL, 10); // 6 / (1 + 1)
            return (monster, standing, before - monster.Health);
        });
        (three, one).Should().Be((15L, 30L));
        await WholeRun.KillAsync(server, run, first, m => m == boss);
        await WholeRun.UntilAsync(server, () => run.Now == DungeonRun.Stage.Won, "the win");
        await WholeRun.WarpAsync(server, (a, "Toca1"), (b, "Toca2"));
        await WholeRun.UntilAsync(server, () => Out(server, "Toca1", guard) && Out(server, "Toca2", guard), "out");

        // the wait is the leader's: he cannot lead again, but goes as a member of the other, who never began one
        await server.GiveItemAsync(WholeRun.Player(server, "Toca1"), Key);
        await a.SendAsync(new ClickNpc { Vid = guard }, ct);
        await a.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("Toca1 só pode voltar a entrar daqui a ", StringComparison.Ordinal), WholeRun.Timeout, ct);
        await a.SendAsync(new PartyLeave(), ct);
        await a.SyncAsync(ct);
        await WholeRun.InviteAsync(server, b, "Toca2", a, "Toca1");
        await server.GiveItemAsync(WholeRun.Player(server, "Toca2"), Key);
        await b.SendAsync(new ClickNpc { Vid = guard }, ct);
        await WholeRun.WarpAsync(server, (a, "Toca1"), (b, "Toca2"));
        (await server.ReadAsync(() => (Keys(server, "Toca1"), Keys(server, "Toca2"), WholeRun.Player(server, "Toca1").CopyPlace is not null)))
            .Should().Be((1, 0, true));
    }
}

using Pallasite.Game.World;
using Pallasite.Game.Dungeons;
using Pallasite.API.Packets.Quest;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Game.Tests.Extensions;
using Microsoft.EntityFrameworkCore.Diagnostics;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.HeadlessClient;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Xunit;

namespace E2E;

/// <summary>
/// The pieces two short group bosses need (docs/design/dungeon-pieces.md, P13 to P15), on a made-up dungeon: the guard is the Wild Dog of the seed
/// </summary>
public sealed class DungeonBossTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static string File(string entryExtra) => $$"""
        {
          "id": "boss_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 2, "maxPlayers": 8, "x": 800, "y": 800{{entryExtra}} },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600
        }
        """;

    private static async Task<TestServer> NewServerAsync(string file, TimeProvider? clock = null)
    {
        var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = file },
            ReplaceServices = s =>
            {
                if (clock is not null) s.AddSingleton(clock);
            },
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        return server;
    }

    private sealed record Two(HeadlessClient A, HeadlessClient B, PlayerEntity Leader, PlayerEntity Member, uint Guard) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await A.DisposeAsync();
            await B.DisposeAsync();
        }
    }

    /// <summary>Two bots in a party beside the guard</summary>
    private static async Task<Two> PartyByTheGuardAsync(TestServer server, string leader, string member, CancellationToken ct)
    {
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (first, second) = (char.ToUpperInvariant(leader[0]) + leader[1..], char.ToUpperInvariant(member[0]) + member[1..]);
        var (a, _) = await server.EnterGameAsync(leader, first, ct);
        var (b, _) = await server.EnterGameAsync(member, second, ct);
        var (pa, pb) = ((PlayerEntity)server.Player(first), (PlayerEntity)server.Player(second));
        await a.SendAsync(new PartyInviteRequest { Vid = pb.Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == pa.Vid, Timeout, ct);
        await b.SendAsync(new PartyInviteAnswer { LeaderVid = pa.Vid, Accept = 1 }, ct);
        await a.WaitForAsync<PartyLink>(p => p.Pid == pb.Player.Id, Timeout, ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => pa.Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        return new Two(a, b, pa, pb, guard.Vid);
    }

    private static async Task<int> InTheDatabaseAsync(TestServer server, uint player, uint item, CancellationToken ct)
    {
        using var scope = server.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().Items.AsNoTracking().Where(x => x.PlayerId == player && x.ItemId == item).SumAsync(x => (int)x.Count, ct);
    }

    private static Task WaitForRowsAsync(TestServer server, PlayerEntity player, int count, CancellationToken ct) =>
        TestServer.WaitUntilAsync(async () => await InTheDatabaseAsync(server, player.Player.Id, TestServer.RefineMaterial, ct) == count, $"{count} in the database for {player.Name}", ct);

    /// <summary>The member is one short: nobody goes and nothing is taken; with it, both go and the database loses 5 of each</summary>
    [Fact]
    public async Task TheEntryTakesAThingFromEach_AllOrNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await NewServerAsync(File($", \"takes\": {{ \"item\": {TestServer.RefineMaterial}, \"count\": 5 }}"));
        await using var two = await PartyByTheGuardAsync(server, "paga1", "paga2", ct);
        await server.GiveItemAsync(two.Leader, TestServer.RefineMaterial, i => i.Count = 6);
        await server.GiveItemAsync(two.Member, TestServer.RefineMaterial, i => i.Count = 4);

        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        var name = await server.ReadAsync(() => server.Services.GetRequiredService<IItemManager>().GetItem(TestServer.RefineMaterial)!.TranslatedName);
        await two.A.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Dungeons.Lacks.Format(Language.Pt, "Paga2", 5, name), Timeout, ct);
        (await server.ReadAsync(() => (two.Leader.SpendableOf(TestServer.RefineMaterial), two.Member.SpendableOf(TestServer.RefineMaterial), two.Leader.CopyPlace)))
            .Should().Be((6, 4, null));

        await server.GiveItemAsync(two.Member, TestServer.RefineMaterial);
        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await Task.WhenAll(server.FollowWarpAsync("paga1", two.A, "Paga1", ct), server.FollowWarpAsync("paga2", two.B, "Paga2", ct));
        await WaitForRowsAsync(server, two.Leader, 1, ct);
        await WaitForRowsAsync(server, two.Member, 0, ct);
        var (leader, member) = ((PlayerEntity)server.Player("Paga1"), (PlayerEntity)server.Player("Paga2"));
        (await server.ReadAsync(() => (leader.SpendableOf(TestServer.RefineMaterial), member.SpendableOf(TestServer.RefineMaterial)))).Should().Be((1, 0));
    }

    [Fact]
    public async Task TheEntryTakesFromTheLeaderAloneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await NewServerAsync(File($", \"takes\": {{ \"item\": {TestServer.RefineMaterial}, \"count\": 2, \"from\": \"leader\" }}"));
        await using var two = await PartyByTheGuardAsync(server, "chefe1", "chefe2", ct);
        await server.GiveItemAsync(two.Leader, TestServer.RefineMaterial, i => i.Count = 3);

        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await Task.WhenAll(server.FollowWarpAsync("chefe1", two.A, "Chefe1", ct), server.FollowWarpAsync("chefe2", two.B, "Chefe2", ct));
        await WaitForRowsAsync(server, two.Leader, 1, ct);
    }

    /// <summary>The leader who pays cannot go: nobody goes, nothing is taken, the others are told, and the next try works</summary>
    [Fact]
    public async Task WhenTheLeaderWhoPaysCannotGo_NobodyGoesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = File($", \"takes\": {{ \"item\": {TestServer.RefineMaterial}, \"count\": 2, \"from\": \"leader\" }}") },
            // a long wait between two entries of an account: the one that did not happen must not have begun it
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (600, 0, 0, 0),
        };
        await server.InitializeAsync();
        await using var two = await PartyByTheGuardAsync(server, "parado1", "parado2", ct);
        await server.GiveItemAsync(two.Leader, TestServer.RefineMaterial, i => i.Count = 3);
        var dungeons = server.Services.GetRequiredService<DungeonManager>();

        var (went, copy) = await server.ReadAsync(() =>
        {
            two.Leader.LeftTheGame = true; // no travel begins for him; the checks before would name him, so the step after them is called
            var now = server.Services.GetRequiredService<Pallasite.API.Core.Timekeeping.ServerClock>().Now;
            var result = dungeons.Go(two.Leader, dungeons.Get("boss_cave")!, [two.Member, two.Leader], now);
            two.Leader.LeftTheGame = false;
            return (result, ((World)server.Services.GetRequiredService<IWorld>()).Copies.Single());
        });

        went.Should().BeFalse();
        (await server.ReadAsync(() => copy.Closing)).Should().BeTrue();
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => dungeons.RunningCount == 0), "the run gone", ct);
        await two.B.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Dungeons.Left.Format(Language.Pt, "Parado1"), Timeout, ct);
        (await server.ReadAsync(() => (two.Leader.CopyPlace, two.Member.CopyPlace, two.Member.WarpTo, two.Leader.SpendableOf(TestServer.RefineMaterial))))
            .Should().Be((null, null, null, 3));
        (await server.ReadAsync(() => EntryWait(server, two.Leader))).Should().BeInRange(1, 10, "a failed try is not free, and is not the whole wait");
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => EntryWait(server, two.Leader) == 0), "the short wait over", ct);
        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await Task.WhenAll(server.FollowWarpAsync("parado1", two.A, "Parado1", ct), server.FollowWarpAsync("parado2", two.B, "Parado2", ct));
        await WaitForRowsAsync(server, two.Leader, 1, ct);
        (await server.ReadAsync(() => EntryWait(server, two.Leader))).Should().BeGreaterThan(500, "an entry that went begins the whole wait");
    }

    private static int EntryWait(TestServer server, PlayerEntity leader) => server.Services.GetRequiredService<DungeonManager>()
        .EntryWaitSeconds(leader.Connection.AccountId!.Value, server.Services.GetRequiredService<Pallasite.API.Core.Timekeeping.ServerClock>().Now);

    /// <summary>
    /// The database refuses the write of what the entry took: the sessions in it end, the items are still theirs, and the run ends too, so
    /// nobody comes back to it with them. The same when the answer to the commit was lost and it is not known what was written
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARefusedWriteOfTheEntry_EndsTheRunAsync(bool committed)
    {
        var ct = TestContext.Current.CancellationToken;
        var (failures, commits) = (new WriteFailures(), new CommitHook());
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = File($", \"takes\": {{ \"item\": {TestServer.RefineMaterial}, \"count\": 5 }}") },
            ReplaceServices = s => s.AddSingleton<IInterceptor>(failures).AddSingleton<IInterceptor>(commits),
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (600, 0, 0, 0),
        };
        await server.InitializeAsync();
        await using var two = await PartyByTheGuardAsync(server, "recusa8", "recusa9", ct);
        await server.GiveItemAsync(two.Leader, TestServer.RefineMaterial, i => i.Count = 6);
        await server.GiveItemAsync(two.Member, TestServer.RefineMaterial, i => i.Count = 6);
        await WaitForRowsAsync(server, two.Leader, 6, ct);
        await WaitForRowsAsync(server, two.Member, 6, ct);

        if (committed)
        {
            // as the queue's own tests lose a commit: it landed, the answer did not, and the session number moved meanwhile
            commits.After = LoseAsync;
            async Task LoseAsync()
            {
                if (await InTheDatabaseAsync(server, two.Leader.Player.Id, TestServer.RefineMaterial, ct) != 1)
                {
                    commits.After = LoseAsync; // another write: wait for the one of the entry
                    return;
                }

                using var scope = server.Services.CreateScope();
                await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.Where(x => x.Id == two.Leader.Player.Id || x.Id == two.Member.Player.Id)
                    .ExecuteUpdateAsync(x => x.SetProperty(p => p.SessionNumber, p => p.SessionNumber + 1), ct);
                throw new IOException("the answer to the commit was lost");
            }
        }
        else failures.On("UPDATE", "Items");

        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => two.Leader.CopyPlace is not null), "the places", ct);
        var copy = await server.ReadAsync(() => two.Leader.CopyPlace!.Map);
        // the queue tries a few times before it gives the write up
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => copy.Closing), "the copy closing", TimeSpan.FromSeconds(60), ct);
        (await server.ReadAsync(() => EntryWait(server, two.Leader))).Should().BeInRange(0, 10, "the whole wait is only for an entry that went");
        failures.Stop();
        await two.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("recusa8", ct);
        await server.WaitForTheSessionToEndAsync("recusa9", ct);

        var left = committed ? 1 : 6;
        (await InTheDatabaseAsync(server, two.Leader.Player.Id, TestServer.RefineMaterial, ct)).Should().Be(left);
        (await InTheDatabaseAsync(server, two.Member.Player.Id, TestServer.RefineMaterial, ct)).Should().Be(left);
        var (a, _) = await server.EnterGameAsync("recusa8", "Recusa8", ct); // the party outlives the sessions
        var (b, _) = await server.EnterGameAsync("recusa9", "Recusa9", ct);
        await using var again = new Two(a, b, (PlayerEntity)server.Player("Recusa8"), (PlayerEntity)server.Player("Recusa9"), two.Guard);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => again.Leader.Map?.GetEntity(two.Guard) is not null), "the guard again", ct);
        again.Leader.Should().NotBeSameAs(two.Leader);
        (await server.ReadAsync(() => (again.Leader.SpendableOf(TestServer.RefineMaterial), ((Map)again.Leader.SpawnedOn!).IsCopy, again.Leader.CopyPlace))).Should().Be((left, false, null));

        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => EntryWait(server, again.Leader) == 0), "the short wait over", ct);
        await again.A.SendAsync(new ClickNpc { Vid = again.Guard }, ct);
        if (committed)
        {
            await again.A.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("Recusa8 precisa de ", StringComparison.Ordinal), Timeout, ct);
        }
        else
        {
            await Task.WhenAll(server.FollowWarpAsync("recusa8", again.A, "Recusa8", ct), server.FollowWarpAsync("recusa9", again.B, "Recusa9", ct));
            await WaitForRowsAsync(server, again.Leader, 1, ct);
        }
    }

    private const uint Elder = 21_110;

    private static TestServer NeedsQuestServer(string needs, string quest) => new()
    {
        Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = File($", \"needsQuest\": \"{needs}\"") },
        QuestTexts = new Dictionary<string, string> { ["shipped/proof.quest"] = quest },
        Npcs = [Elder],
        Configuration = new Dictionary<string, string?> // the period an 'each time' quest asks for
        {
            ["Game:Periods:Dates:halloween:Start"] = "2027-10-25 00:00",
            ["Game:Periods:Dates:halloween:End"] = "2027-10-26 00:00",
        },
        GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
    };

    /// <summary>The member has not finished the quest: he is named and nobody goes; finished, both go</summary>
    [Fact]
    public async Task EveryMemberMustHaveFinishedTheQuestAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NeedsQuestServer("proof", Newcomer.Stub("proof", Elder));
        await server.InitializeAsync();
        await using var two = await PartyByTheGuardAsync(server, "prova1", "prova2", ct);
        await server.OnTheTickAsync(() => two.Leader.QuestOf("proof").State.SetName("done"));

        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await two.A.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Dungeons.NeedsQuest.Format(Language.Pt, "Prova2"), Timeout, ct);
        (await server.ReadAsync(() => two.Leader.CopyPlace)).Should().BeNull();

        await server.OnTheTickAsync(() => two.Member.QuestOf("proof").State.SetName("done"));
        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await Task.WhenAll(server.FollowWarpAsync("prova1", two.A, "Prova1", ct), server.FollowWarpAsync("prova2", two.B, "Prova2", ct));
    }

    [Theory]
    [InlineData("nothing", "", "no quest with this id")]
    [InlineData("proof", "repeats", "does not stay finished")]
    [InlineData("proof", "daily \"Ja.\" | \"Done.\"", "does not stay finished")]
    [InlineData("proof", "during feast\n    each time", "does not stay finished")] // no words between two rounds: nothing but the word says it
    public async Task AQuestNobodyCanHaveFinished_StopsTheStartAsync(string needs, string word, string why)
    {
        ArgumentNullException.ThrowIfNull(word);
        var server = NeedsQuestServer(needs, Newcomer.Stub("proof", Elder, level: word).Replace("yang 1", word == "repeats" ? "" : "yang 1", StringComparison.Ordinal)
            .Replace("start {", "period feast = \"halloween\"\nstart {", StringComparison.Ordinal));
        try
        {
            var start = async () => await server.InitializeAsync();

            (await start.Should().ThrowAsync<FatalLoadException>()).Which.Message.Should().Contain(why);
        }
        finally
        {
            try
            {
                await server.DisposeAsync();
            }
            catch (FatalLoadException)
            {
                // the host that did not start says so again as it stops
            }
        }
    }

    private sealed class Clock : TimeProvider
    {
        private long _ahead;
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + TimeSpan.FromTicks(Interlocked.Read(ref _ahead));
        public void Advance(TimeSpan by) => Interlocked.Add(ref _ahead, by.Ticks);
    }

    /// <summary>Out after going in: refused for the rest of the day, with what is left said; the wait is in the database; after it he goes up again</summary>
    [Fact]
    public async Task TheSameDungeonOnceInTwentyFourHoursAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await NewServerAsync(File(", \"everyHours\": 24").Replace("\"minPlayers\": 2", "\"minPlayers\": 1"), clock);
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("dia1", "Dia1", ct);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.Player("Dia1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("dia1", a, "Dia1", ct);
        var inside = (PlayerEntity)server.Player("Dia1");
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            await TestServer.WaitUntilAsync(async () => await db.PlayerQuestFlags.AsNoTracking().AnyAsync(f => f.PlayerId == inside.Player.Id && f.Name == "in.boss_cave", ct), "the wait saved", ct);
        }

        await server.OnTheTickAsync(() => inside.Summon(TestServer.StartX, TestServer.StartY));
        await server.FollowWarpAsync("dia1", a, "Dia1", ct);
        var outside = (PlayerEntity)server.Player("Dia1");
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => outside.Map?.GetEntity(guard.Vid) is not null), "the guard again", ct);

        clock.Advance(TimeSpan.FromHours(22.5));
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await a.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("Dia1 só pode voltar a entrar daqui a 1 h e ", StringComparison.Ordinal), Timeout, ct);
        (await server.ReadAsync(() => outside.CopyPlace)).Should().BeNull();

        clock.Advance(TimeSpan.FromHours(2));
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("dia1", a, "Dia1", ct);
        (await server.ReadAsync(() => ((PlayerEntity)server.Player("Dia1")).CopyPlace)).Should().NotBeNull();
    }

    private const uint Whistle = TestServer.UselessItem, FirstBoss = 21_101, SecondBoss = 21_102, ShieldStone = 21_103, LifeStone = 21_104, Egg = 21_105;

    // the first boss leaves what calls the second one; two stones shield her, one gives life back, and each broken egg leaves her weaker and fiercer
    private static readonly string Nest = $$"""
        {
          "id": "test_nest", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600, "noDrops": [{{ShieldStone}}],
          "phases": [
            { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": {{FirstBoss}}, "x": 812, "y": 812 } ],
              "keys": [ { "item": {{Whistle}}, "from": [{{FirstBoss}}], "everyKills": [1, 1] } ], "until": { "used": { "item": {{Whistle}} } } },
            { "at": { "x": 800, "y": 800 }, "limitSeconds": 600, "until": { "killed": {{SecondBoss}} },
              "spawn": [ { "monster": {{SecondBoss}}, "x": 812, "y": 812 },
                         { "monster": {{ShieldStone}}, "x": 820, "y": 800, "count": 2, "backAfterSeconds": 8 },
                         { "monster": {{LifeStone}}, "x": 800, "y": 820 },
                         { "monster": {{Egg}}, "x": 825, "y": 825, "count": 2 } ],
              "bossAids": [ { "monster": {{ShieldStone}}, "shields": true },
                            { "monster": {{LifeStone}}, "lifeBackPercent": 10 },
                            { "monster": {{Egg}}, "fallen": true, "defencePercent": -100, "damagePercent": 100 } ] }
          ]
        }
        """;

    [Fact]
    public async Task AThingFromTheFirstBossCallsTheSecond_WhomStonesAndEggsHoldUpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["test_nest.json"] = Nest },
            Copies = [FirstBoss, SecondBoss, ShieldStone, LifeStone, Egg],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Dungeons.WonSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 30, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("ninho1", "Ninho1", ct);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.Player("Ninho1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("ninho1", a, "Ninho1", ct);
        var player = (PlayerEntity)server.Player("Ninho1");
        var (_, run) = await server.RunOfAsync(player);
        Task UntilAsync(Func<bool> holds, string what) => TestServer.WaitUntilAsync(async () => await server.ReadAsync(holds), what, ct);
        List<MonsterEntity> Standing(uint vnum) => run.AliveMonsters.Where(m => m.Proto.Id == vnum && !m.Dead).ToList();
        void Kill(uint vnum)
        {
            foreach (var monster in Standing(vnum)) monster.Damage(player, EDamageType.NORMAL, 1_000_000);
        }

        await UntilAsync(() => run is { Phase: 0, Alive: 1 }, "the first boss");
        await server.OnTheTickAsync(() => Kill(FirstBoss));
        var down = await a.WaitForAsync<GroundItemAdd>(g => g.ItemId == Whistle, Timeout, ct);
        await server.OnTheTickAsync(() => player.Move(down.PositionX, down.PositionY));
        await a.SendAsync(new ItemPickup { Vid = down.Vid }, ct);
        var got = await a.WaitForAsync<SetItem>(i => i.ItemId == Whistle, Timeout, ct);
        (await server.ReadAsync(() => run.Phase)).Should().Be(0, "nothing calls her before the thing is used");
        await a.SendAsync(new ItemUse { Window = got.Window, Position = got.Position }, ct);
        await UntilAsync(() => run is { Phase: 1, Alive: 6 }, "the second boss with her stones and eggs");
        (await server.ReadAsync(() => player.Inventory.Items.Any(i => i.IsKey))).Should().BeFalse("once: it went with its phase");

        var boss = await server.ReadAsync(() => Standing(SecondBoss).Single());
        var whole = await server.ReadAsync(() => boss.Health);

        // the shield: nothing while a stone stands, also with one of the two left
        await server.OnTheTickAsync(() => boss.Damage(player, EDamageType.NORMAL, 10));
        await a.WaitForAsync<DamageInfo>(d => d.Vid == boss.Vid && d.DamageFlags == EDamageFlags.BLOCKED, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            Standing(ShieldStone)[0].Damage(player, EDamageType.NORMAL, 1_000_000);
            boss.Damage(player, EDamageType.NORMAL, 10);
        });
        (await server.ReadAsync(() => boss.Health)).Should().Be(whole);

        // both broken: a blow counts; one egg broken: twice as much, and hers too
        var (plain, weaker, hers) = await server.ReadAsync(() =>
        {
            Kill(ShieldStone);
            var before = boss.Health;
            boss.Damage(player, EDamageType.NORMAL, 10);
            var first = before - boss.Health;
            Standing(Egg)[0].Damage(player, EDamageType.NORMAL, 1_000_000);
            before = boss.Health;
            boss.Damage(player, EDamageType.NORMAL, 10);
            var life = player.Health;
            player.Damage(boss, EDamageType.NORMAL, 10);
            return (first, before - boss.Health, life - player.Health);
        });
        (plain, weaker, hers).Should().Be((10L, 20L, 20L));

        // life back while the stone for it stands
        var hurt = await server.ReadAsync(() => boss.Health);
        await UntilAsync(() => boss.Health > hurt, "her life back");

        // the stones come back, and the shield with them
        await UntilAsync(() => Standing(ShieldStone).Count == 2, "the stones again");
        var (held, after) = await server.ReadAsync(() =>
        {
            var before = boss.Health;
            boss.Damage(player, EDamageType.NORMAL, 10);
            return (before, boss.Health);
        });
        after.Should().Be(held);

        await server.OnTheTickAsync(() =>
        {
            Kill(ShieldStone);
            Kill(SecondBoss);
        });
        await UntilAsync(() => run.Now == DungeonRun.Stage.Won, "the win");
    }
}

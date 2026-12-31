using System.Reflection;
using Pallasite.Game.World;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Quest;
using Pallasite.API.Packets.Quest;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Game.Tests.Extensions;
using Microsoft.EntityFrameworkCore.Diagnostics;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.World;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.HeadlessClient;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Xunit;

namespace E2E;

/// <summary>
/// The pieces two short group bosses need (docs/design/dungeons/dungeon-pieces.md, P13 to P15), on a made-up dungeon: the guard is the Wild Dog of the seed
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

    /// <summary>
    /// The checks before the take make this impossible today, so the step that takes is called with a leader who has too few (by reflection,
    /// no seam in the server): a later change that let him through would at least be written down
    /// </summary>
    [Fact]
    public async Task AnEntryThatTookLessThanAsked_IsLoggedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await NewServerAsync(File($", \"takes\": {{ \"item\": {TestServer.RefineMaterial}, \"count\": 5 }}"));
        await using var two = await PartyByTheGuardAsync(server, "pouco1", "pouco2", ct);
        await server.GiveItemAsync(two.Leader, TestServer.RefineMaterial, i => i.Count = 2);
        var dungeons = server.Services.GetRequiredService<DungeonManager>();
        var take = typeof(DungeonManager).GetMethod("TakeAtEntryAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;

        await server.OnTheTickAsync(() =>
        {
            var map = (Map)two.Leader.Map!;
            two.Leader.Teleport(TestServer.StartX + 100, TestServer.StartY); // the take is only of those on their way
            return (Task)take.Invoke(dungeons, [two.Leader, dungeons.Get("boss_cave")!, map, new List<PlayerEntity> { two.Leader }, null])!;
        });

        server.Logs.Should().Contain(l => l.Contains($"the entry took 2 of 5 of the item {TestServer.RefineMaterial} from Pouco1", StringComparison.Ordinal));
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
        // the short wait is 10 s by design: as long as the usual time given to a condition
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => EntryWait(server, two.Leader) == 0), "the short wait over", TimeSpan.FromSeconds(30), ct);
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

        // the short wait is 10 s by design: as long as the usual time given to a condition
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => EntryWait(server, again.Leader) == 0), "the short wait over", TimeSpan.FromSeconds(30), ct);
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

    /// <summary><c>everyHoursFor</c> leader: only who starts is asked and begins to wait. <c>shutSeconds</c>: nobody else goes in meanwhile, and who clicks hears first what he lacks himself. <c>monstersAtOnce</c> of the file</summary>
    [Fact]
    public async Task TheLeaderAloneWaits_AndThePlaceIsShutToTheNextGroupAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var file = File(", \"everyHours\": 1, \"everyHoursFor\": \"leader\", \"shutSeconds\": 600").Replace("\"timeLimitSeconds\"", "\"monstersAtOnce\": 120, \"timeLimitSeconds\"", StringComparison.Ordinal)
            .Replace("\"maxLevel\": 100", "\"maxLevel\": 20", StringComparison.Ordinal);
        await using var server = await NewServerAsync(file);
        await using var first = await PartyByTheGuardAsync(server, "fecha1", "fecha2", ct);
        static int Minutes() => (int)(TimeProvider.System.GetUtcNow().ToUnixTimeSeconds() / 60);
        await server.OnTheTickAsync(() => PrizeBook.WentIn(first.Member.GetQuestInstance<DungeonQuest>()!.State, "boss_cave", Minutes() - 30)); // a wait of his own: he goes with the leader all the same
        await first.A.SendAsync(new ClickNpc { Vid = first.Guard }, ct);
        await Task.WhenAll(server.FollowWarpAsync("fecha1", first.A, "Fecha1", ct), server.FollowWarpAsync("fecha2", first.B, "Fecha2", ct));
        var player = (PlayerEntity)server.Player("Fecha1");
        var (_, run) = await server.RunOfAsync(player);

        var (leader, member, most) = await server.ReadAsync(() =>
        {
            int Waits(string name) => PrizeBook.MinutesToWait(((PlayerEntity)server.Player(name)).GetQuestInstance<DungeonQuest>()!.State, "boss_cave", 60, Minutes());
            return (Waits("Fecha1"), Waits("Fecha2"), run.MostAtOnce);
        });
        leader.Should().BeInRange(58, 60);
        member.Should().BeInRange(28, 30, "the entry begins no wait of his");
        most.Should().Be(120);

        // one alone, too few for this dungeon: with the level wrong he hears of the level, with it right of the shut place
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (alone, _) = await server.EnterGameAsync("fecha3", "Fecha3", ct);
        await using var _alone = alone;
        var third = (PlayerEntity)server.Player("Fecha3");
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => third.Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        var level = await server.ReadAsync(() => third.GetPoint(EPoint.LEVEL));
        await server.OnTheTickAsync(() => third.Player.Level = 21);
        await alone.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await alone.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Dungeons.Level.Format(Language.Pt, "Fecha3", 1, 20), Timeout, ct);
        await server.OnTheTickAsync(() => third.Player.Level = (byte)level);
        await alone.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await alone.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Dungeons.Shut.Format(Language.Pt, 10), Timeout, ct);
        (await server.ReadAsync(() => third.CopyPlace)).Should().BeNull();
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

    /// <summary>The member never accepted it, or accepted and has not finished: each is said in its own words</summary>
    [Fact]
    public async Task EveryMemberMustHaveFinishedTheQuestAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NeedsQuestServer("proof", Newcomer.Stub("proof", Elder));
        await server.InitializeAsync();
        await using var two = await PartyByTheGuardAsync(server, "prova1", "prova2", ct);
        await server.OnTheTickAsync(() => two.Leader.QuestOf("proof").State.SetName("done"));

        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await two.A.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Dungeons.NeedsQuestNotTaken.Format(Language.Pt, "Prova2", "Um"), Timeout, ct);
        await server.OnTheTickAsync(() => two.Member.QuestOf("proof").State.SetName("hunt"));

        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await two.A.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Dungeons.NeedsQuestNamed.Format(Language.Pt, "Prova2", "Um"), Timeout, ct);
        (await server.ReadAsync(() => two.Leader.CopyPlace)).Should().BeNull();

        await server.OnTheTickAsync(() => two.Member.QuestOf("proof").State.SetName("done"));
        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await Task.WhenAll(server.FollowWarpAsync("prova1", two.A, "Prova1", ct), server.FollowWarpAsync("prova2", two.B, "Prova2", ct));
    }

    /// <summary>Alone, where two are asked: first what no group mends, then the number of players</summary>
    [Fact]
    public async Task AloneHeReadsWhatHeLacksBeforeTheNumberOfPlayersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NeedsQuestServer("proof", Newcomer.Stub("proof", Elder));
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("sozinho", "Sozinho", ct);
        await using var _a = a;
        var player = (PlayerEntity)server.Player("Sozinho");
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => player.Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        var count = Texts.Dungeons.Members.Format(Language.Pt, 2, 8);

        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await a.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Dungeons.NeedsQuestNotTaken.Format(Language.Pt, "Sozinho", "Um"), Timeout, ct);
        await a.SyncAsync(ct);
        a.TryTake<ChatOutcoming>(c => c.Message == count, out _).Should().BeFalse("one line: the quest first");

        await server.OnTheTickAsync(() => player.QuestOf("proof").State.SetName("done"));
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await a.WaitForAsync<ChatOutcoming>(c => c.Message == count, Timeout, ct);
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

    private const uint Risen = 9902;

    /// <summary>
    /// M1: a dog that falls gets up as another kind with the life it had. The first death gives experience and no items and counts no kill of the
    /// phase, the second both, and nobody gets up twice
    /// </summary>
    [Fact]
    public async Task AMonsterThatRises_PaysAtTheSecondDeathOnlyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        const string File = """
            {
              "id": "boss_cave", "map": "metin2_map_a1",
              "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 2, "maxPlayers": 8, "x": 800, "y": 800 },
              "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
              "timeLimitSeconds": 600, "rises": { "101": 9902 },
              "phases": [
                { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 101, "x": 800, "y": 800, "count": 2, "lifePerMemberPercent": 100 } ], "until": { "killed": "all" } },
                { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 101, "x": 800, "y": 800, "count": 2 } ], "until": { "kills": [2, 2] } }
              ]
            }
            """;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = File },
            Copies = [Risen],
            MobDrops = "Group\tDog\n{\n\tMob\t101\n\tType\tdrop\n\t1\t10\t1\t100000000\n}\nGroup\tRisen\n{\n\tMob\t9902\n\tType\tdrop\n\t1\t10\t1\t100000000\n}\n",
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        await using var two = await PartyByTheGuardAsync(server, "ergue1", "ergue2", ct);
        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await Task.WhenAll(server.FollowWarpAsync("ergue1", two.A, "Ergue1", ct), server.FollowWarpAsync("ergue2", two.B, "Ergue2", ct));
        var player = (PlayerEntity)server.Player("Ergue1");
        var (copy, run) = await server.RunOfAsync(player);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run is { Phase: 0, Alive: 2 }), "the floor", ct);

        int Items() => copy.Entities.OfType<GroundItem>().Count();
        void KillAll(uint vnum)
        {
            foreach (var m in run.AliveMonsters.Where(m => m.Proto.Id == vnum).ToList()) m.Damage(player, EDamageType.NORMAL, 1_000_000);
        }

        // both fall in one tick: both stand again, and the floor is not over in between
        var (xp, after) = await server.ReadAsync(() =>
        {
            var before = player.GetPoint(EPoint.EXPERIENCE);
            KillAll(101);
            return (before, (player.GetPoint(EPoint.EXPERIENCE), run.Alive, run.AliveMonsters.All(m => m.Proto.Id == Risen), run.Kills,
                run.AliveMonsters.All(m => m.MaxHealth == m.Proto.Hp * 2 && m.Health == m.MaxHealth)));
        });
        after.Item1.Should().BeGreaterThan(xp);
        (after.Alive, after.Item3, after.Kills, after.Item5).Should().Be((2, true, 0, true));
        await server.OnTheTickAsync(() => { });
        (await server.ReadAsync(Items)).Should().Be(0, "the first death leaves nothing");

        var second = await server.ReadAsync(() =>
        {
            KillAll(Risen);
            return (run.Kills, run.AliveMonsters.Any(m => m.Proto.Id == Risen));
        });
        second.Should().Be((2, false));
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => Items() > 0), "the loot of the second death", ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run is { Phase: 1, Alive: 2 }), "the floor of the count", ct);

        // a phase that counts kills: the pair is one
        var counted = await server.ReadAsync(() =>
        {
            var kills = run.Kills;
            run.AliveMonsters.First(m => m.Proto.Id == 101).Damage(player, EDamageType.NORMAL, 1_000_000);
            var first = run.Kills - kills;
            KillAll(Risen);
            return (first, run.Kills - kills);
        });
        counted.Should().Be((0, 1));
    }

    /// <summary>A monster of the table with a resurrection number, grown for the party: the one that gets up has the grown life too</summary>
    [Fact]
    public async Task AGrownMonsterThatGetsUpByTheTable_KeepsTheGrownLifeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        const string File = """
            {
              "id": "boss_cave", "map": "metin2_map_a1",
              "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 2, "maxPlayers": 8, "x": 800, "y": 800 },
              "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
              "timeLimitSeconds": 600,
              "phases": [
                { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 101, "x": 800, "y": 800, "lifePerMemberPercent": 100 } ], "until": { "killed": "all" } }
              ]
            }
            """;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = File },
            Copies = [Risen],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        await using var two = await PartyByTheGuardAsync(server, "cresce1", "cresce2", ct);
        await server.OnTheTickAsync(() => typeof(MonsterData).GetProperty(nameof(MonsterData.ResurrectionId))!
            .SetValue(server.Services.GetRequiredService<IMonsterManager>().GetMonster(101)!, Risen));
        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await Task.WhenAll(server.FollowWarpAsync("cresce1", two.A, "Cresce1", ct), server.FollowWarpAsync("cresce2", two.B, "Cresce2", ct));
        var player = (PlayerEntity)server.Player("Cresce1");
        var (_, run) = await server.RunOfAsync(player);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run is { Phase: 0, Alive: 1 }), "the floor", ct);

        var risen = await server.ReadAsync(() =>
        {
            run.AliveMonsters.Single().Damage(player, EDamageType.NORMAL, 1_000_000);
            var next = run.AliveMonsters.Single();
            return (next.Proto.Id, next.MaxHealth == next.Proto.Hp * 2, next.Health == next.MaxHealth);
        });
        risen.Should().Be((Risen, true, true));
    }

    /// <summary>M3: the boss's key for the obelisk. Who holds it leaves, it lies there, the other picks it up and ends the phase</summary>
    [Fact]
    public async Task ABossKeyForTheObelisk_ALeaverLeavesItAndTheOtherEndsThePhaseAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        const uint Totem = TestServer.RefineStone, Obelisk = 21_111;
        var File = $$"""
            {
              "id": "boss_cave", "map": "metin2_map_a1",
              "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 2, "maxPlayers": 8, "x": 800, "y": 800 },
              "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
              "timeLimitSeconds": 600,
              "phases": [
                { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 101, "x": 802, "y": 800 } ],
                  "objects": [ { "npc": {{Obelisk}}, "x": 805, "y": 800 } ],
                  "keys": [ { "item": {{Totem}}, "from": [ 101 ], "everyKills": [1, 1] } ],
                  "until": { "used": { "item": {{Totem}}, "on": {{Obelisk}} } } }
              ]
            }
            """;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = File },
            Npcs = [Obelisk],
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        await using var two = await PartyByTheGuardAsync(server, "totem1", "totem2", ct);
        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await Task.WhenAll(server.FollowWarpAsync("totem1", two.A, "Totem1", ct), server.FollowWarpAsync("totem2", two.B, "Totem2", ct));
        var (a, b) = ((PlayerEntity)server.Player("Totem1"), (PlayerEntity)server.Player("Totem2"));
        var (copy, run) = await server.RunOfAsync(a);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run is { Phase: 0, Alive: 1 }), "the boss", ct);
        await server.OnTheTickAsync(() => run.AliveMonsters.Single().Damage(a, EDamageType.NORMAL, 1_000_000));

        async Task PickAsync(HeadlessClient bot, PlayerEntity player)
        {
            var down = await server.ReadAsync(() => run.KeysDown.Single(g => !g.Gone));
            await server.OnTheTickAsync(() => player.Move(down.PositionX, down.PositionY));
            await bot.SendAsync(new ItemPickup { Vid = down.Vid }, ct);
            await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => player.KeysOf(Totem) == 1), "the key in the bag", ct);
        }

        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run.KeysDown.Any(g => !g.Gone && g.Map is not null)), "the key down", ct);
        await PickAsync(two.A, a);
        await two.A.ChatAsync("/logout", ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run.KeysDown.Any(g => !g.Gone)), "the key down again", TimeSpan.FromSeconds(40), ct);

        await PickAsync(two.B, b);
        var (key, obelisk) = await server.ReadAsync(() => (b.Inventory.Items.Single(i => i.IsKey), copy.Entities.OfType<MonsterEntity>().Single(m => m.Proto.Id == Obelisk)));
        await server.OnTheTickAsync(() => b.Move(obelisk.PositionX, obelisk.PositionY));
        await two.B.SendAsync(new ItemGive { TargetVid = obelisk.Vid, Window = key.Window, Position = (ushort)key.Position, Count = 1 }, ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run.Now == DungeonRun.Stage.Won), "the phase over", ct);
    }

    private const uint Tortoise = 21_112;

    private static string Shell(int count) => $$"""
        {
          "id": "boss_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 2, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "phases": [
            { "at": { "x": 800, "y": 800 }, "restSeconds": 600,
              "goOn": { "npc": {{Tortoise}}, "x": 803, "y": 800, "takes": { "item": {{TestServer.RefineMaterial}}, "count": {{count}} } } },
            { "at": { "x": 830, "y": 800 }, "spawn": [ { "monster": 101, "x": 840, "y": 800 } ], "until": { "killed": "all" } }
          ]
        }
        """;

    private static TestServer ShellServer(WriteFailures? failures = null, CommitHook? commits = null, TimeProvider? clock = null) => new()
    {
        Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = Shell(2) },
        Npcs = [Tortoise],
        ReplaceServices = s =>
        {
            if (failures is not null) s.AddSingleton<IInterceptor>(failures);
            if (commits is not null) s.AddSingleton<IInterceptor>(commits);
            if (clock is not null) s.AddSingleton(clock);
        },
        GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
    };

    /// <summary>
    /// M4: the thing is taken from each who goes up, once however many say yes. Who has none is put out, who is away loses his place and reads why
    /// when he is back, and keeps what he had
    /// </summary>
    [Fact]
    public async Task GoingOnTakesAThingFromEach_AndWhoHasNoneOrIsAwayStaysBehindAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = ShellServer();
        await server.InitializeAsync();
        await using var two = await PartyByTheGuardAsync(server, "casco1", "casco2", ct);
        var (c, _) = await server.EnterGameAsync("casco3", "Casco3", ct);
        await using var _c = c;
        var (d, _) = await server.EnterGameAsync("casco4", "Casco4", ct);
        await using var _d = d;
        foreach (var (bot, name) in new[] { (c, "Casco3"), (d, "Casco4") })
        {
            var more = (PlayerEntity)server.Player(name);
            await two.A.SendAsync(new PartyInviteRequest { Vid = more.Vid }, ct);
            await bot.WaitForAsync<PartyInvite>(p => p.LeaderVid == two.Leader.Vid, Timeout, ct);
            await bot.SendAsync(new PartyInviteAnswer { LeaderVid = two.Leader.Vid, Accept = 1 }, ct);
            await two.A.WaitForAsync<PartyLink>(p => p.Pid == more.Player.Id, Timeout, ct);
        }

        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await Task.WhenAll(server.FollowWarpAsync("casco1", two.A, "Casco1", ct), server.FollowWarpAsync("casco2", two.B, "Casco2", ct),
            server.FollowWarpAsync("casco3", c, "Casco3", ct), server.FollowWarpAsync("casco4", d, "Casco4", ct));
        var (a, b, none, away) = ((PlayerEntity)server.Player("Casco1"), (PlayerEntity)server.Player("Casco2"), (PlayerEntity)server.Player("Casco3"),
            (PlayerEntity)server.Player("Casco4"));
        var (copy, run) = await server.RunOfAsync(a);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run.GoOnNpc is not null), "the rest", ct);
        foreach (var (player, count) in new[] { (a, 3), (b, 2), (away, 3) }) await server.GiveItemAsync(player, TestServer.RefineMaterial, i => i.Count = (byte)count);
        await WaitForRowsAsync(server, away, 3, ct);
        await d.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("casco4", ct);

        await server.OnTheTickAsync(() =>
        {
            run.SaidGoOn(a);
            run.SaidGoOn(b);
        });

        await WaitForRowsAsync(server, a, 1, ct);
        await WaitForRowsAsync(server, b, 0, ct);
        await c.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Dungeons.RestWithoutIt.Format(Language.Pt), Timeout, ct);
        await server.FollowWarpAsync("casco3", c, "Casco3", ct);
        (await server.ReadAsync(() => (((PlayerEntity)server.Player("Casco3")).CopyPlace, run.Phase, a.SpendableOf(TestServer.RefineMaterial))))
            .Should().Be((null, 1, 1));

        var (again, _) = await server.EnterGameAsync("casco4", "Casco4", ct);
        await using var _again = again;
        await again.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Dungeons.PlaceLost.Format(Language.Pt), Timeout, ct);
        var back = (PlayerEntity)server.Player("Casco4");
        (await server.ReadAsync(() => (back.CopyPlace, ((Map)back.SpawnedOn!).IsCopy, back.SpendableOf(TestServer.RefineMaterial)))).Should().Be((null, false, 3));
    }

    /// <summary>The database refuses the write of what going on took: the sessions end, the things are still theirs and the copy closes</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARefusedWriteOfGoingOn_EndsTheRunAsync(bool committed)
    {
        var ct = TestContext.Current.CancellationToken;
        var (failures, commits) = (new WriteFailures(), new CommitHook());
        await using var server = ShellServer(failures, commits);
        await server.InitializeAsync();
        await using var two = await PartyByTheGuardAsync(server, "casco8", "casco9", ct);
        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await Task.WhenAll(server.FollowWarpAsync("casco8", two.A, "Casco8", ct), server.FollowWarpAsync("casco9", two.B, "Casco9", ct));
        var (a, b) = ((PlayerEntity)server.Player("Casco8"), (PlayerEntity)server.Player("Casco9"));
        var (copy, run) = await server.RunOfAsync(a);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run.GoOnNpc is not null), "the rest", ct);
        await server.GiveItemAsync(a, TestServer.RefineMaterial, i => i.Count = 6);
        await server.GiveItemAsync(b, TestServer.RefineMaterial, i => i.Count = 6);
        await WaitForRowsAsync(server, a, 6, ct);
        await WaitForRowsAsync(server, b, 6, ct);

        if (committed)
        {
            // the commit landed, the answer did not, and the session number moved meanwhile: the outcome is unknown
            commits.After = LoseAsync;
            async Task LoseAsync()
            {
                if (await InTheDatabaseAsync(server, a.Player.Id, TestServer.RefineMaterial, ct) != 4)
                {
                    commits.After = LoseAsync; // another write: wait for the one of going on
                    return;
                }

                using var scope = server.Services.CreateScope();
                await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.Where(x => x.Id == a.Player.Id || x.Id == b.Player.Id)
                    .ExecuteUpdateAsync(x => x.SetProperty(p => p.SessionNumber, p => p.SessionNumber + 1), ct);
                throw new IOException("the answer to the commit was lost");
            }
        }
        else failures.On("UPDATE", "Items");

        await server.OnTheTickAsync(() => run.SaidGoOn(a));
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => copy.Closing), "the copy closes", TimeSpan.FromSeconds(60), ct);
        failures.Stop();
        var left = committed ? 4 : 6;
        (await InTheDatabaseAsync(server, a.Player.Id, TestServer.RefineMaterial, ct)).Should().Be(left);
        (await InTheDatabaseAsync(server, b.Player.Id, TestServer.RefineMaterial, ct)).Should().Be(left);
    }

    /// <summary>A member who has not landed yet when the group goes up is away: he loses his place, keeps his things and lands at the exit</summary>
    [Fact]
    public async Task AMemberStillOnTheWayInWhenTheGroupGoesUp_LandsOutsideAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new LineClock();
        await using var server = ShellServer(clock: clock);
        await server.InitializeAsync();
        await using var two = await PartyByTheGuardAsync(server, "casco5", "casco6", ct);
        await server.GiveItemAsync(two.Leader, TestServer.RefineMaterial, i => i.Count = 3);
        await server.GiveItemAsync(two.Member, TestServer.RefineMaterial, i => i.Count = 3);
        await WaitForRowsAsync(server, two.Member, 3, ct);
        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await server.FollowWarpAsync("casco5", two.A, "Casco5", ct);
        var a = (PlayerEntity)server.Player("Casco5");
        var (copy, run) = await server.RunOfAsync(a);
        clock.Advance(TimeSpan.FromSeconds(61)); // the floor waits for the one on the way only so long
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run.GoOnNpc is not null), "the rest", ct);

        await server.OnTheTickAsync(() => run.SaidGoOn(a));
        await WaitForRowsAsync(server, a, 1, ct);
        await server.FollowWarpAsync("casco6", two.B, "Casco6", ct);

        await two.B.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Dungeons.PlaceLost.Format(Language.Pt), Timeout, ct);
        var back = (PlayerEntity)server.Player("Casco6");
        (await server.ReadAsync(() => (back.CopyPlace, ((Map)back.SpawnedOn!).IsCopy, back.PositionX - (int)back.Map!.Position.X, back.SpendableOf(TestServer.RefineMaterial))))
            .Should().Be((null, false, 65_400, 3));
    }

    /// <summary>A place that ends in the very tick the way in begins: the saves still write the exit, not the entry of the copy</summary>
    [Fact]
    public async Task APlaceThatEndsAsTheWayInBegins_LeavesTheCharacterAtTheExitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = ShellServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("casco7", "Casco7", ct);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Casco7");
        var exit = (X: 0, Y: 0);

        await server.OnTheTickAsync(() =>
        {
            var world = (World)server.World;
            var copy = world.MakeCopy("metin2_map_a1", 1)!;
            var entry = ((int)copy.Position.X + 80_000, (int)copy.Position.Y + 80_000);
            var shared = server.World.GetMapByName("metin2_map_a1")!.Position;
            exit = ((int)shared.X + 65_400, (int)shared.Y + 70_100);
            world.Enter(player.Player.Id, copy, entry, exit).Should().NotBeNull();
            player.EnterCopy(entry.Item1, entry.Item2);
            world.RemovePlace(player.Player.Id);
        });
        await server.FollowWarpAsync("casco7", bot, "Casco7", ct);

        var back = (PlayerEntity)server.Player("Casco7");
        (await server.ReadAsync(() => (back.PositionX, back.PositionY, ((Map)back.SpawnedOn!).IsCopy))).Should().Be((exit.X, exit.Y, false));
    }

    /// <summary>The one who chooses is told in the question how many would be put out, and the rest is announced with the taking at its end</summary>
    [Fact]
    public async Task TheQuestionOfGoingOn_SaysHowManyWouldBePutOutAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = ShellServer();
        await server.InitializeAsync();
        await using var two = await PartyByTheGuardAsync(server, "pergunta1", "pergunta2", ct);
        await server.GiveItemAsync(two.Leader, TestServer.RefineMaterial, i => i.Count = 3);
        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await Task.WhenAll(server.FollowWarpAsync("pergunta1", two.A, "Pergunta1", ct), server.FollowWarpAsync("pergunta2", two.B, "Pergunta2", ct));
        var a = (PlayerEntity)server.Player("Pergunta1");
        var (_, run) = await server.RunOfAsync(a);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run.GoOnNpc is not null && a.Map!.GetEntity(run.GoOnNpc.Vid) is not null), "the rest", ct);
        await two.A.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Dungeons.RestClockTakes.Format(Language.Pt), Timeout, ct);
        await server.OnTheTickAsync(() => a.Move(run.GoOnNpc!.PositionX, run.GoOnNpc.PositionY));

        await two.A.SendAsync(new ClickNpc { Vid = run.GoOnNpc!.Vid }, ct);

        await two.A.WaitForAsync<QuestScript>(q => q.Source.Contains(Texts.Dungeons.RestAskLacking.Format(Language.Pt, 1), StringComparison.Ordinal), Timeout, ct);
        await two.A.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run.Phase == 1), "going on", ct);
    }

    private sealed class LineClock : TimeProvider
    {
        private long _ahead;
        public override long GetTimestamp() => base.GetTimestamp() + Interlocked.Read(ref _ahead) * TimestampFrequency;
        public void Advance(TimeSpan by) => Interlocked.Add(ref _ahead, (long)by.TotalSeconds);
    }

    /// <summary>The line of a place lost waits for the next login only for an hour</summary>
    [Fact]
    public async Task TheLineOfALostPlace_DoesNotWaitForEverAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new LineClock();
        await using var server = new TestServer { ReplaceServices = s => s.AddSingleton<TimeProvider>(clock) };
        await server.InitializeAsync();
        var world = (World)server.World;
        await server.OnTheTickAsync(() => { });
        await server.OnTheTickAsync(() => world.TellPlaceLost(987_654));
        (await server.ReadAsync(() => world.PlaceLostWaiting)).Should().Be(1);

        clock.Advance(TimeSpan.FromMinutes(61));

        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => world.PlaceLostWaiting == 0), "the line dropped", ct);
    }

    /// <summary>
    /// M5: the wait is saved at going up and counted again from leaving: by the way out, by a place that ends while the character is away (saved
    /// at his next login) and by the copy closing
    /// </summary>
    [Fact]
    public async Task TheWaitIsCountedFromLeaving_ByEveryRoadAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = File(", \"waitMinutes\": 30") },
            ReplaceServices = s => s.AddSingleton<TimeProvider>(clock),
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds,
                o.Dungeons.AbsentSeconds) = (0, 0, 0, 0, 10),
        };
        await server.InitializeAsync();
        await using var two = await PartyByTheGuardAsync(server, "espera1", "espera2", ct);
        int Now() => (int)(clock.GetUtcNow().ToUnixTimeSeconds() / 60);
        static int Saved(PlayerEntity p) => p.QuestOf("dungeon").State.GetFlag("in.boss_cave");

        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await Task.WhenAll(server.FollowWarpAsync("espera1", two.A, "Espera1", ct), server.FollowWarpAsync("espera2", two.B, "Espera2", ct));
        var (a, b) = ((PlayerEntity)server.Player("Espera1"), (PlayerEntity)server.Player("Espera2"));
        var up = await server.ReadAsync(() => Saved(a)); // what a server that stopped here would count from
        up.Should().BeInRange(Now() - 1, Now());

        clock.Advance(TimeSpan.FromHours(1)); // the wait of going up is long over
        await server.OnTheTickAsync(() => a.LeaveByWill(0));
        await server.FollowWarpAsync("espera1", two.A, "Espera1", ct);
        (await server.ReadAsync(() => Saved((PlayerEntity)server.Player("Espera1")))).Should().BeInRange(Now() - 1, Now(), "the way out");

        await two.B.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("espera2", ct);
        var id = b.Player.Id;
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => ((World)server.World).PlaceOf(id) is null), "the place ended", TimeSpan.FromSeconds(40), ct);
        var (again, _) = await server.EnterGameAsync("espera2", "Espera2", ct);
        await using var _again = again;
        (await server.ReadAsync(() => Saved((PlayerEntity)server.Player("Espera2")))).Should().BeInRange(Now() - 1, Now(), "a place that ended while away");
        var late = (PlayerEntity)server.Player("Espera2");
        (await server.ReadAsync(() => (late.CopyPlace, late.SpawnedOn!.Name, late.PositionX, late.PositionY)))
            .Should().Be((null, "metin2_map_a1", 475_000, 966_100), "back too late: at the exit, on the shared map");

        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player("Espera1")).Summon(TestServer.StartX, TestServer.StartY));
        await server.FollowWarpAsync("espera1", two.A, "Espera1", ct);
        var outside = (PlayerEntity)server.Player("Espera1");
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => outside.Map?.GetEntity(two.Guard) is not null), "the guard again", ct);
        clock.Advance(TimeSpan.FromMinutes(28));
        await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
        await two.A.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("Espera1 só pode voltar a entrar daqui a 0 h e ", StringComparison.Ordinal), Timeout, ct);
    }

    /// <summary>
    /// The server is killed with two inside: both log in at the exit, what the entry took stays taken,
    /// no copy or place is left, and the wait runs out as usual
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // the cache outlives the server: what the killed one left there neither shuts them out nor pays again
    public async Task KilledWithPlayersInside_TheyWakeAtTheExit_NothingIsGivenBack_AndTheWayInOpensAgainAsync(bool keepCache)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        var file = File($", \"takes\": {{ \"item\": {TestServer.RefineMaterial}, \"count\": 2 }}, \"waitMinutes\": 30").Replace("\"minPlayers\": 2", "\"minPlayers\": 1");
        await using var server = await NewServerAsync(file, clock);
        uint leaderId, memberId;
        await using (var two = await PartyByTheGuardAsync(server, "morta1", "morta2", ct))
        {
            await server.GiveItemAsync(two.Leader, TestServer.RefineMaterial, i => i.Count = 4);
            await server.GiveItemAsync(two.Member, TestServer.RefineMaterial, i => i.Count = 4);
            await two.A.SendAsync(new ClickNpc { Vid = two.Guard }, ct);
            await Task.WhenAll(server.FollowWarpAsync("morta1", two.A, "Morta1", ct), server.FollowWarpAsync("morta2", two.B, "Morta2", ct));
            (leaderId, memberId) = (two.Leader.Player.Id, two.Member.Player.Id);
            await WaitForRowsAsync(server, two.Leader, 2, ct);
            await WaitForRowsAsync(server, two.Member, 2, ct);
            await TestServer.WaitUntilAsync(async () =>
            {
                using var scope = server.Services.CreateScope();
                return await scope.ServiceProvider.GetRequiredService<GameDbContext>().PlayerQuestFlags.AsNoTracking()
                    .CountAsync(f => (f.PlayerId == leaderId || f.PlayerId == memberId) && f.Name == "in.boss_cave", ct) == 2;
            }, "the waits saved", ct);

            await server.KillAndRestartAsync(keepCache);
        }

        var world = (World)server.World;
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("morta1", "Morta1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("morta2", "Morta2", ct);
        await using var _b = b;
        foreach (var name in new[] { "Morta1", "Morta2" })
        {
            var p = (PlayerEntity)server.Player(name);
            (await server.ReadAsync(() => (p.CopyPlace, p.SpawnedOn!.Name, p.PositionX, p.PositionY, p.SpendableOf(TestServer.RefineMaterial))))
                .Should().Be((null, "metin2_map_a1", 475_000, 966_100, 2), name + " at the exit of the file");
        }

        (await server.ReadAsync(() => (world.Copies.Count, world.PlaceCount))).Should().Be((0, 0));

        // the wait saved when they went up still runs: told so, and after it he goes up again with what is left, alone
        var alone = (PlayerEntity)server.Player("Morta1");
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => alone.Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await a.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("Morta1 só pode voltar a entrar daqui a 0 h e ", StringComparison.Ordinal), Timeout, ct);
        clock.Advance(TimeSpan.FromMinutes(31));
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("morta1", a, "Morta1", ct);
        var again = (PlayerEntity)server.Player("Morta1");
        (await server.ReadAsync(() => (again.CopyPlace is not null, again.SpendableOf(TestServer.RefineMaterial), world.Copies.Count))).Should().Be((true, 0, 1));
    }

    /// <summary>The dungeon's own time to come back (<c>absentSeconds</c>) holds over the server's: back after the server's, still in the copy</summary>
    [Fact]
    public async Task ADungeonsOwnTimeToComeBack_KeepsThePlacePastTheServersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string>
            {
                ["boss_cave.json"] = File("").Replace("\"minPlayers\": 2", "\"minPlayers\": 1").Replace("\"timeLimitSeconds\": 600", "\"timeLimitSeconds\": 600, \"absentSeconds\": 60"),
            },
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Portals.WarpSeconds, o.Dungeons.AbsentSeconds) = (0, 0, 10),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("tempo1", "Tempo1", ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.Player("Tempo1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("tempo1", a, "Tempo1", ct);
        var copy = ((PlayerEntity)server.Player("Tempo1")).SpawnedOn;

        await a.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("tempo1", ct);
        await Task.Delay(TimeSpan.FromSeconds(13), ct); // past the server's 10, inside the file's 60

        var (again, _) = await server.EnterGameAsync("tempo1", "Tempo1", ct);
        await using var _again = again;
        (await server.ReadAsync(() => ((PlayerEntity)server.Player("Tempo1")).SpawnedOn)).Should().BeSameAs(copy);
    }

    [Fact]
    public async Task ACopyThatCloses_BeginsTheWaitFromThereAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await NewServerAsync(File(", \"waitMinutes\": 30").Replace("\"minPlayers\": 2", "\"minPlayers\": 1"), clock);
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("fecha1", "Fecha1", ct);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.Player("Fecha1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("fecha1", a, "Fecha1", ct);
        var inside = (PlayerEntity)server.Player("Fecha1");

        clock.Advance(TimeSpan.FromHours(1));
        await server.OnTheTickAsync(() => ((Map)inside.SpawnedOn!).Closing = true);
        await server.FollowWarpAsync("fecha1", a, "Fecha1", ct);
        var now = (int)(clock.GetUtcNow().ToUnixTimeSeconds() / 60);
        (await server.ReadAsync(() => ((PlayerEntity)server.Player("Fecha1")).QuestOf("dungeon").State.GetFlag("in.boss_cave"))).Should().BeInRange(now - 1, now);
    }

    private static string Gated(uint gate) => $$"""
        {
          "id": "boss_cave", "map": "metin2_map_a1",
          "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
          "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
          "timeLimitSeconds": 600,
          "phases": [
            { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": {{gate}}, "x": 806, "y": 800, "closes": [ { "x": 802, "y": 790 }, { "x": 802, "y": 810 } ] },
                { "monster": 101, "x": 815, "y": 800 }, { "monster": {{Risen}}, "x": 815, "y": 802 } ], "until": { "killed": [101, {{Risen}}] } },
            { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 101, "x": 815, "y": 800 } ], "until": { "killed": "all" } }
          ]
        }
        """;

    private static TestServer GatedServer(uint gate) => new()
    {
        Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = Gated(gate) },
        Copies = [TestServer.GateMonster, Risen],
        GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
    };

    /// <summary>M2: a walk and a push stop at the gate while its monster lives; then the way is free. A list: two of its two vnums end the phase, one does not</summary>
    [Fact]
    public async Task AGate_HoldsTheWayWhileItsMonsterLivesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = GatedServer(TestServer.GateMonster);
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("porta1", "Porta1", ct);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.Player("Porta1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("porta1", a, "Porta1", ct);
        var player = (PlayerEntity)server.Player("Porta1");
        var (copy, run) = await server.RunOfAsync(player);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run is { Phase: 0, Alive: 3 }), "the floor", ct);
        var (x, y) = await server.ReadAsync(() => (player.PositionX, player.PositionY));
        var gate = (int)copy.Position.X + 80_200;
        x.Should().BeLessThan(gate);

        await a.MoveToAsync(gate + 100, y, ct);
        await a.WaitForAsync<RemoveCharacter>(r => r.Vid == player.Vid, Timeout, ct); // put back
        (await server.ReadAsync(() => player.PositionX)).Should().Be(x);

        await server.OnTheTickAsync(() => player.Push(player.PositionX - 100, player.PositionY, 600));
        (await server.ReadAsync(() => player.PositionX)).Should().BeGreaterThan(x).And.BeLessThanOrEqualTo(gate);

        await server.OnTheTickAsync(() => run.AliveMonsters.Single(m => m.Proto.Id == TestServer.GateMonster).Damage(player, EDamageType.NORMAL, 1_000_000));
        await a.MoveToAsync(gate + 100, y, ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => player.PositionX > gate), "across", ct);

        await server.OnTheTickAsync(() => run.AliveMonsters.Single(m => m.Proto.Id == 101).Damage(player, EDamageType.NORMAL, 1_000_000));
        await server.OnTheTickAsync(() => { });
        (await server.ReadAsync(() => (run.Phase, run.Now))).Should().Be((0, DungeonRun.Stage.Fighting));
        await server.OnTheTickAsync(() => run.AliveMonsters.Single(m => m.Proto.Id == Risen).Damage(player, EDamageType.NORMAL, 1_000_000));
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run.Phase == 1), "the next floor", ct);
    }

    [Fact]
    public async Task AGateThatMoves_StopsTheStartAsync()
    {
        var server = GatedServer(101);
        try
        {
            var start = async () => await server.InitializeAsync();

            (await start.Should().ThrowAsync<FatalLoadException>()).Which.Message.Should().Contain("a gate does not move");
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

    /// <summary>M2: a skill that ends behind its victim does not take him over a shut gate; with the gate open it does</summary>
    [Fact]
    public async Task AGate_HoldsALeapTooAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = GatedServer(TestServer.GateMonster);
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("pulo1", "Pulo1", ct, EPlayerClassGendered.NINJA_MALE);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.Player("Pulo1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("pulo1", a, "Pulo1", ct);
        var player = (PlayerEntity)server.Player("Pulo1");
        var (copy, run) = await server.RunOfAsync(player);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run is { Phase: 0, Alive: 3 }), "the floor", ct);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(ESkill.FAST_ATTACK, ESkillLevel.NORMAL17);
        });
        var gate = (int)copy.Position.X + 80_200;
        var (x, y) = await server.ReadAsync(() => (player.PositionX, player.PositionY));
        var dog = server.SpawnMonster(TestServer.WildDog, x + 400, y, on: copy);
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);
        (dog.PositionX + 100).Should().BeGreaterThan(gate, "the leap would end past the gate");

        await a.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.FAST_ATTACK, TargetVid = (int)dog.Vid }, ct);
        await a.SyncAsync(ct);

        (await server.ReadAsync(() => player.PositionX)).Should().Be(x, "no leap over a shut gate");
        await server.OnTheTickAsync(() => dog.GrowLife(10_000)); // it lives through the hit
        var life = await server.ReadAsync(() => dog.Health);
        await a.SendAsync(new Attack { Vid = dog.Vid, SkillMotion = ESkill.FAST_ATTACK }, ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => dog.Health < life), "the hit of the skill: it was used", ct);

        await server.OnTheTickAsync(() => run.AliveMonsters.Single(m => m.Proto.Id == TestServer.GateMonster).Damage(player, EDamageType.NORMAL, 1_000_000));
        var other = server.SpawnMonster(TestServer.WildDog, x + 400, y, on: copy); // a new one: the first has come for him
        await a.WaitForAsync<SpawnCharacter>(sp => sp.Vid == other.Vid, Timeout, ct);
        await a.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.FAST_ATTACK, TargetVid = (int)other.Vid }, ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => player.PositionX > gate), "over the open gate", ct);
    }

    /// <summary>M5: a place that ends while his quests are not there still counts the wait, at the next entry in the game</summary>
    [Fact]
    public async Task APlaceThatEndsWithoutHisQuests_CountsTheWaitAtTheNextEntryAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await NewServerAsync(File(", \"waitMinutes\": 30").Replace("\"minPlayers\": 2", "\"minPlayers\": 1"), clock);
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("semfaz1", "Semfaz1", ct);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.Player("Semfaz1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("semfaz1", a, "Semfaz1", ct);
        var inside = (PlayerEntity)server.Player("Semfaz1");

        clock.Advance(TimeSpan.FromHours(1));
        await server.OnTheTickAsync(() =>
        {
            inside.Quests.Remove(typeof(DungeonQuest).FullName!);
            inside.LeaveByWill(0);
        });
        await server.FollowWarpAsync("semfaz1", a, "Semfaz1", ct);

        var now = (int)(clock.GetUtcNow().ToUnixTimeSeconds() / 60);
        (await server.ReadAsync(() => ((PlayerEntity)server.Player("Semfaz1")).QuestOf("dungeon").State.GetFlag("in.boss_cave"))).Should().BeInRange(now - 1, now);
    }

    /// <summary>M5: a lost connection inside the time of the absent is no leaving: he is back in his copy and the wait is not counted again</summary>
    [Fact]
    public async Task ARelogInsideTheAbsentTime_DoesNotBeginTheWaitAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await NewServerAsync(File(", \"waitMinutes\": 30").Replace("\"minPlayers\": 2", "\"minPlayers\": 1"), clock);
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("volta1", "Volta1", ct);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.Player("Volta1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("volta1", a, "Volta1", ct);
        static int Saved(PlayerEntity p) => p.QuestOf("dungeon").State.GetFlag("in.boss_cave");
        var (up, copy) = await server.ReadAsync(() => (Saved((PlayerEntity)server.Player("Volta1")), ((PlayerEntity)server.Player("Volta1")).SpawnedOn));

        clock.Advance(TimeSpan.FromHours(1));
        await a.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("volta1", ct);
        var (again, _) = await server.EnterGameAsync("volta1", "Volta1", ct);
        await using var _again = again;

        var back = (PlayerEntity)server.Player("Volta1");
        var (saved, on) = await server.ReadAsync(() => (Saved(back), back.SpawnedOn));
        on.Should().BeSameAs(copy);
        saved.Should().Be(up, "the wait still runs from going up");
    }

    /// <summary>M7: helpers come from the first blow on, next to the boss, never more than the limit; past the number the file says they give nothing; they end with him</summary>
    [Fact]
    public async Task HelpersRoundABoss_AreReplacedPayUpToTheLimitAndEndWithHimAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        const string File = """
            {
              "id": "boss_cave", "map": "metin2_map_a1",
              "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
              "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
              "timeLimitSeconds": 600,
              "phases": [
                { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 9902, "x": 815, "y": 800 } ],
                  "waves": { "spawn": [ { "monster": 101 } ], "everySeconds": 5, "maxAlive": 1, "around": 9902, "experienceFor": 2 }, "until": { "killed": 9902 } }
              ]
            }
            """;
        var clock = new LineClock();
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = File },
            Copies = [Risen],
            ReplaceServices = s => s.AddSingleton<TimeProvider>(clock),
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("ajuda1", "Ajuda1", ct);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.Player("Ajuda1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("ajuda1", a, "Ajuda1", ct);
        var player = (PlayerEntity)server.Player("Ajuda1");
        var (_, run) = await server.RunOfAsync(player);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run is { Phase: 0, Alive: 1 }), "the boss", ct);
        var boss = await server.ReadAsync(() => run.AliveMonsters.Single());

        clock.Advance(TimeSpan.FromSeconds(30));
        await server.OnTheTickAsync(() => { });
        (await server.ReadAsync(() => run.Alive)).Should().Be(1, "nobody comes before the boss is hurt");

        await server.OnTheTickAsync(() => boss.Damage(player, EDamageType.NORMAL, 1));
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run.Alive == 2), "the first helper", ct);
        (await server.ReadAsync(() => Math.Abs(run.AliveMonsters.Single(m => m != boss).PositionX - boss.PositionX))).Should().BeLessThan(1500);

        var given = new List<bool>();
        for (var n = 0; n < 3; n++)
        {
            clock.Advance(TimeSpan.FromSeconds(6));
            await server.OnTheTickAsync(() => { });
            (await server.ReadAsync(() => run.Alive)).Should().Be(2, "the field is full");
            given.Add(await server.ReadAsync(() =>
            {
                var before = player.GetPoint(EPoint.EXPERIENCE);
                run.AliveMonsters.Single(m => m != boss).Damage(player, EDamageType.NORMAL, 1_000_000);
                return player.GetPoint(EPoint.EXPERIENCE) > before;
            }));
            clock.Advance(TimeSpan.FromSeconds(6));
            await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run.Alive == 2), "the next helper", ct);
        }

        given.Should().Equal(true, true, false);
        await server.OnTheTickAsync(() => boss.Damage(player, EDamageType.NORMAL, 1_000_000));
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run is { Now: DungeonRun.Stage.Won, Alive: 0 }), "the end", ct);
    }

    /// <summary>The clock of a machine that booted a second ago, as of a new runner: what reads "long ago" as zero is not long ago there</summary>
    private sealed class YoungClock : TimeProvider
    {
        private readonly long _boot = TimeProvider.System.GetTimestamp();

        public override long GetTimestamp() => base.GetTimestamp() - _boot + TimestampFrequency;
    }

    /// <summary>M7 with M1: a helper that gets up again was paid for at its first death: experienceFor limits what is paid</summary>
    [Fact]
    public async Task AHelperThatGetsUpAgain_PaysOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        const string Cave = """
            {
              "id": "boss_cave", "map": "metin2_map_a1",
              "entry": { "npc": 101, "minLevel": 1, "maxLevel": 100, "minPlayers": 1, "maxPlayers": 8, "x": 800, "y": 800 },
              "exit": { "map": "metin2_map_a1", "x": 654, "y": 701 },
              "timeLimitSeconds": 600, "rises": { "101": 21113 },
              "phases": [
                { "at": { "x": 800, "y": 800 }, "spawn": [ { "monster": 9902, "x": 815, "y": 800 } ],
                  "waves": { "spawn": [ { "monster": 101 } ], "everySeconds": 600, "maxAlive": 2, "around": 9902, "experienceFor": 5 }, "until": { "killed": 9902 } }
              ]
            }
            """;
        await using var server = new TestServer
        {
            Dungeons = new Dictionary<string, string> { ["boss_cave.json"] = Cave },
            Copies = [Risen, TestServer.GateMonster],
            ReplaceServices = s => s.AddSingleton<TimeProvider>(new YoungClock()), // the first helpers come at once however young the clock
            GameSettings = o => (o.Dungeons.EntryEverySeconds, o.Dungeons.ConsentSeconds, o.Portals.FightSeconds, o.Portals.WarpSeconds) = (0, 0, 0, 0),
        };
        await server.InitializeAsync();
        var guard = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY);
        var (a, _) = await server.EnterGameAsync("repete1", "Repete1", ct);
        await using var _a = a;
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => server.Player("Repete1").Map?.GetEntity(guard.Vid) is not null), "the guard", ct);
        await a.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await server.FollowWarpAsync("repete1", a, "Repete1", ct);
        var player = (PlayerEntity)server.Player("Repete1");
        var (_, run) = await server.RunOfAsync(player);
        await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run is { Phase: 0, Alive: 1 }), "the boss", ct);
        await server.OnTheTickAsync(() => run.AliveMonsters.Single().Damage(player, EDamageType.NORMAL, 1));

        async Task<bool> KillAsync(uint vnum)
        {
            await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => run.AliveMonsters.Any(m => m.Proto.Id == vnum && !m.Dead)), "the helper", ct);
            return await server.ReadAsync(() =>
            {
                var before = player.GetPoint(EPoint.EXPERIENCE);
                run.AliveMonsters.Single(m => m.Proto.Id == vnum).Damage(player, EDamageType.NORMAL, 1_000_000);
                return player.GetPoint(EPoint.EXPERIENCE) > before;
            });
        }

        (await KillAsync(101)).Should().BeTrue("the helper is within experienceFor");
        (await KillAsync(TestServer.GateMonster)).Should().BeFalse("got up again: paid for already");
    }
}

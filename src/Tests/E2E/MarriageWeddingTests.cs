using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>CG-10, part M8: the wedding, with bots, on a copy of a map of the test set (docs/design/marriage.md, section 2)</summary>
public sealed class MarriageWeddingTests
{
    private const uint OldLady = 9101, Planner = 9102, Ring = TestServer.StrengthFood, Wedding = TestServer.UselessItem;
    private const uint Money = 5_000, Fee = 1_000;
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private sealed class Clock : TimeProvider
    {
        private long _ahead;
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + TimeSpan.FromTicks(Interlocked.Read(ref _ahead));
        public void Advance(TimeSpan by) => Interlocked.Add(ref _ahead, by.Ticks);
    }

    private static string Pt(Text text, params object[] args) => text.Format(Language.Pt, args);

    private static async Task<TestServer> StartAsync(Clock clock, int halls = 5)
    {
        var server = new TestServer
        {
            Npcs = [OldLady, Planner],
            ReplaceServices = s => s.AddSingleton<TimeProvider>(clock),
            GameSettings = o =>
            {
                o.Marriage.Enabled = true;
                o.Marriage.EngagementRing = Ring;
                o.Marriage.WeddingRing = Wedding;
                o.Marriage.OldLadyNpcs = [OldLady];
                o.Marriage.MinLevel = 1;
                o.Marriage.EngageYang = Fee;
                o.Marriage.AskPauseSeconds = 0;
                o.Marriage.WeddingMap = TestServer.MapName;
                o.Marriage.WeddingEntryFirst = new MapSpot { X = 600, Y = 600 };
                o.Marriage.WeddingEntrySecond = new MapSpot { X = 602, Y = 600 };
                o.Marriage.PlannerSpot = new MapSpot { X = 601, Y = 602 };
                o.Marriage.PlannerNpc = Planner;
                o.Marriage.MaxWeddings = halls;
            }
        };
        await server.InitializeAsync();
        return server;
    }

    private sealed class Couple(TestServer server, HeadlessClient a, HeadlessClient b, string nameA, string nameB, MonsterEntity npc) : IAsyncDisposable
    {
        public HeadlessClient A { get; } = a;
        public HeadlessClient B { get; } = b;
        public string NameA { get; } = nameA;
        public string NameB { get; } = nameB;
        public MonsterEntity Npc { get; } = npc;
        public PlayerEntity PA => (PlayerEntity)server.Player(NameA);
        public PlayerEntity PB => (PlayerEntity)server.Player(NameB);

        public async ValueTask DisposeAsync()
        {
            await A.DisposeAsync();
            await B.DisposeAsync();
        }

        public async Task EngageAsync(CancellationToken ct)
        {
            await A.SendAsync(new ClickNpc { Vid = Npc.Vid }, ct);
            await A.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.Hello), StringComparison.Ordinal), Timeout, ct);
            await A.AnswerQuestAsync(0, ct);
            await A.WaitForAsync<QuestScript>(s => s.Source.EndsWith("[INPUT]", StringComparison.Ordinal), Timeout, ct);
            await A.SendAsync(new QuestInputString { Message = NameB }, ct);
            await B.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.Question, NameA), StringComparison.Ordinal), Timeout, ct);
            await B.AnswerQuestAsync(0, ct);
            await A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.Engaged, NameB), Timeout, ct);
        }

        /// <summary>Both go through the warp into the hall</summary>
        public async Task ArriveAsync(CancellationToken ct)
        {
            await Task.WhenAll(server.FollowWarpAsync(NameA.ToLowerInvariant(), A, NameA, ct), server.FollowWarpAsync(NameB.ToLowerInvariant(), B, NameB, ct));
        }
    }

    private static async Task<Couple> CoupleAsync(TestServer server, string a, string b, CancellationToken ct)
    {
        var (ca, _) = await server.EnterGameAsync(a.ToLowerInvariant(), a, ct);
        var (cb, _) = await server.EnterGameAsync(b.ToLowerInvariant(), b, ct);
        var npc = server.SpawnMonster(OldLady, TestServer.StartX + 300, TestServer.StartY);
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = server.Player(a).Map?.GetEntity(npc.Vid) is not null);
            return seen;
        }, "the Old Lady on the map", ct);
        var couple = new Couple(server, ca, cb, a, b, npc);
        await server.OnTheTickAsync(() =>
        {
            foreach (var p in new[] { couple.PA, couple.PB })
            {
                p.Player.Level = 30;
                p.Player.Gold = Money;
            }
        });
        await server.GiveItemAsync(couple.PA, Ring);
        await server.GiveItemAsync(couple.PB, Ring);
        return couple;
    }

    private static async Task<(int Rings, int Weddings, uint Gold)> StateOfAsync(TestServer server, PlayerEntity p)
    {
        (int, int, uint) state = default;
        await server.OnTheTickAsync(() => state = (p.Inventory.Items.Count(i => i.ItemId == Ring), p.Inventory.Items.Count(i => i.ItemId == Wedding), p.Player.Gold));
        return state;
    }

    private static async Task<List<Marriage>> RowsAsync(TestServer server)
    {
        await using var scope = server.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().Marriages.AsNoTracking().ToListAsync();
    }

    private static async Task<int> OwedAsync(TestServer server)
    {
        await using var scope = server.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().MarriageRefunds.CountAsync();
    }

    private static Task UntilAsync(TestServer server, Func<bool> read, string what, CancellationToken ct) => TestServer.WaitUntilAsync(async () =>
    {
        var done = false;
        await server.OnTheTickAsync(() => done = read());
        return done;
    }, what, ct);

    private static async Task<uint> PlannerOfAsync(TestServer server, PlayerEntity player)
    {
        uint vid = 0;
        await UntilAsync(server, () =>
        {
            vid = server.Services.GetRequiredService<MarriageService>().WeddingOf(player.Marriage!.RowId)?.Planner?.Vid ?? 0;
            return vid != 0 && player.Map?.GetEntity(vid) is not null;
        }, "the Planner beside the couple", ct: TestContext.Current.CancellationToken);
        return vid;
    }

    [Fact]
    public async Task TheyEngage_GoToTheirOwnHall_MarryAtThePlanner_AndEitherOfTheTwoEndsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(new Clock());
        await using var c = await CoupleAsync(server, "Boda1", "Boda2", ct);
        var town = server.World.GetMapByName(TestServer.MapName);

        await c.EngageAsync(ct);
        await c.ArriveAsync(ct);
        ((Map)c.PA.SpawnedOn!).IsCopy.Should().BeTrue();
        c.PB.SpawnedOn.Should().BeSameAs(c.PA.SpawnedOn);

        var planner = await PlannerOfAsync(server, c.PA);
        await c.A.SendAsync(new ClickNpc { Vid = planner }, ct);
        await c.A.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.PlannerHello), StringComparison.Ordinal), Timeout, ct);
        await c.A.AnswerQuestAsync(0, ct);
        await c.A.WaitForAsync<QuestScript>(s => s.Source.EndsWith("[INPUT]", StringComparison.Ordinal), Timeout, ct);
        await c.A.SendAsync(new QuestInputString { Message = "boda2" }, ct);
        await c.B.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.MarryQuestion, "Boda1"), StringComparison.Ordinal), Timeout, ct);
        await c.B.AnswerQuestAsync(0, ct);
        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.Married, "Boda2"), Timeout, ct);
        await c.B.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.Married, "Boda1"), Timeout, ct);
        var row = (await RowsAsync(server)).Should().ContainSingle().Subject;
        (row.State, row.MarriedAt is null, row.CeremonyUntil).Should().Be((MarriageState.Married, false, null));

        // the other one ends it, with no question
        await c.B.SendAsync(new ClickNpc { Vid = planner }, ct);
        await c.B.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.ChoiceEndWedding), StringComparison.Ordinal), Timeout, ct);
        await c.B.AnswerQuestAsync(0, ct);
        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.WeddingEnds), Timeout, ct);
        await c.ArriveAsync(ct);
        c.PA.SpawnedOn.Should().BeSameAs(town);
        c.PB.SpawnedOn.Should().BeSameAs(town);
        (await StateOfAsync(server, c.PA)).Should().Be((0, 1, Money - Fee));
        (await OwedAsync(server)).Should().Be(0);
    }

    [Fact]
    public async Task TheHourEndsWithoutAWedding_WithOneGone_BothGetBackWhatTheyPaid_OnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock);
        await using var c = await CoupleAsync(server, "Hora1", "Hora2", ct);
        var town = server.World.GetMapByName(TestServer.MapName);
        await c.EngageAsync(ct);
        await c.ArriveAsync(ct);

        await c.B.DisposeAsync(); // one loses the connection in the hall
        await server.WaitForTheSessionToEndAsync("hora2", ct);
        clock.Advance(TimeSpan.FromSeconds(3601));

        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.WeddingLost), Timeout, ct);
        await server.FollowWarpAsync("hora1", c.A, "Hora1", ct);
        c.PA.SpawnedOn.Should().BeSameAs(town, "nobody is left in the hall");
        await UntilAsync(server, () => c.PA.Inventory.Items.Any(i => i.ItemId == Ring) && c.PA.Player.Gold == Money, "the ring and the yang back", ct);
        (await RowsAsync(server)).Should().BeEmpty();

        var (b2, _) = await server.EnterGameAsync("hora2", "Hora2", ct);
        await using var _b2 = b2;
        await UntilAsync(server, () => c.PB.Inventory.Items.Any(i => i.ItemId == Ring), "his ring back at login", ct);
        c.PB.SpawnedOn.Should().BeSameAs(town);
        (await StateOfAsync(server, c.PA)).Should().Be((1, 0, Money));
        (await StateOfAsync(server, c.PB)).Should().Be((1, 0, Money), "he paid no yang");
        (await OwedAsync(server)).Should().Be(0);
    }

    [Fact]
    public async Task AfterARestart_ACeremonyWithNoHallIsAnnulled_AndWhatCannotBePaidYetWaitsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(new Clock());
        var (a, _) = await server.EnterGameAsync("volta1", "Volta1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("volta2", "Volta2", ct);
        await using var _b = b;
        var (pa, pb) = ((PlayerEntity)server.Player("Volta1"), (PlayerEntity)server.Player("Volta2"));
        await server.OnTheTickAsync(() => pa.Player.Gold = 0);
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            var seeded = Marriage.Engage(pa.Player.Id, pb.Player.Id, DateTime.UtcNow);
            (seeded.CeremonyUntil, seeded.AskerId, seeded.PaidYang) = (DateTime.UtcNow.AddHours(1), pa.Player.Id, Fee);
            db.Marriages.Add(seeded);
            await db.SaveChangesAsync(ct);
        }

        // as at a login after a restart: no hall is open for the row
        var service = server.Services.GetRequiredService<MarriageService>();
        await service.EnterAsync(pa);
        await UntilAsync(server, () => pa.Player.Gold == Fee, "the yang back", ct);
        (await RowsAsync(server)).Should().BeEmpty();
        (await OwedAsync(server)).Should().Be(2, "neither holds a Wedding Ring to swap: each ring waits");

        await server.GiveItemAsync(pa, Wedding);
        await server.OnTheTickAsync(() => service.SettleAsync(pa));
        await UntilAsync(server, () => pa.Inventory.Items.Any(i => i.ItemId == Ring), "the ring back", ct);
        (await StateOfAsync(server, pa)).Should().Be((1, 0, Fee));
        (await OwedAsync(server)).Should().Be(1);
    }

    [Fact]
    public async Task WithEveryHallTaken_TheSecondPairStaysEngaged_AndGoesWhenOneIsFreeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock, halls: 1);
        await using var first = await CoupleAsync(server, "Sala1", "Sala2", ct);
        await first.EngageAsync(ct);
        await first.ArriveAsync(ct);

        await using var second = await CoupleAsync(server, "Sala3", "Sala4", ct);
        await second.EngageAsync(ct);
        await second.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.NoHall), Timeout, ct);
        await second.B.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.NoHall), Timeout, ct);
        (await RowsAsync(server)).Single(x => x.LowPlayerId == second.PA.Player.Id || x.HighPlayerId == second.PA.Player.Id).CeremonyUntil.Should().BeNull("no hall, no hour running");

        clock.Advance(TimeSpan.FromSeconds(3601));
        await first.ArriveAsync(ct); // out

        await second.A.SendAsync(new ClickNpc { Vid = second.Npc.Vid }, ct);
        await second.A.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.EngagedHello), StringComparison.Ordinal), Timeout, ct);
        await second.A.AnswerQuestAsync(0, ct);
        await second.ArriveAsync(ct);
        ((Map)second.PA.SpawnedOn!).IsCopy.Should().BeTrue();
    }
}

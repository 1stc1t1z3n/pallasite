using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.API.Game.Types.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>CG-10, part M3: the Old Lady engages two characters, with bots (docs/design/social/marriage.md)</summary>
public sealed class MarriageEngageTests
{
    private const uint OldLady = 101, Ring = TestServer.StrengthFood, Wedding = TestServer.UselessItem;
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private sealed class Clock : TimeProvider
    {
        public static readonly DateTimeOffset Moment = new(2030, 3, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Moment;
    }

    private static async Task<TestServer> StartAsync(TimeProvider? clock = null, int pause = 0)
    {
        var server = new TestServer
        {
            ReplaceServices = s =>
            {
                if (clock is not null) s.AddSingleton(clock);
            },
            GameSettings = o =>
            {
                o.Marriage.Enabled = true;
                o.Marriage.EngagementRing = Ring;
                o.Marriage.WeddingRing = Wedding;
                o.Marriage.OldLadyNpcs = [OldLady];
                o.Marriage.MinLevel = 1;
                o.Marriage.EngageYang = 1_000;
                o.Marriage.AskPauseSeconds = pause; // the tests that ask the same one again at once ask for no pause
            }
        };
        await server.InitializeAsync();
        return server;
    }

    private static string Pt(Text text, params object[] args) => text.Format(Language.Pt, args);

    private sealed class Couple(TestServer server, HeadlessClient a, HeadlessClient b, string nameA, string nameB, MonsterEntity npc)
    {
        public HeadlessClient A { get; } = a;
        public HeadlessClient B { get; } = b;
        public MonsterEntity Npc { get; } = npc;
        public PlayerEntity PA => (PlayerEntity)server.Player(nameA);
        public PlayerEntity PB => (PlayerEntity)server.Player(nameB);

        /// <summary>A clicks the Old Lady, chooses to engage and types the name of B: what follows is the question for B</summary>
        public async Task AskAsync(CancellationToken ct, string? typed = null)
        {
            await A.SendAsync(new ClickNpc { Vid = Npc.Vid }, ct);
            await A.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.Hello), StringComparison.Ordinal), Timeout, ct);
            await A.AnswerQuestAsync(0, ct);
            await A.WaitForAsync<QuestScript>(s => s.Source.EndsWith("[INPUT]", StringComparison.Ordinal), Timeout, ct);
            await A.SendAsync(new QuestInputString { Message = typed ?? PB.Player.Name }, ct);
        }
    }

    private static async Task<Couple> CoupleAsync(TestServer server, string a, string b, CancellationToken ct)
    {
        var (ca, _) = await server.EnterGameAsync(a.ToLowerInvariant(), a, ct);
        var (cb, _) = await server.EnterGameAsync(b.ToLowerInvariant(), b, ct);
        var npc = server.SpawnGuard(OldLady, TestServer.StartX + 300, TestServer.StartY);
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
                p.Player.Gold = 5_000;
            }
        });
        await server.GiveItemAsync(couple.PA, Ring);
        await server.GiveItemAsync(couple.PB, Ring);
        return couple;
    }

    private static async Task<T> OnTheTickAsync<T>(TestServer server, Func<T> read)
    {
        T result = default!;
        await server.OnTheTickAsync(() => result = read());
        return result;
    }

    private static async Task<(int Rings, int Weddings, uint Gold)> StateOfAsync(TestServer server, PlayerEntity p) =>
        await OnTheTickAsync(server, () => (p.Inventory.Items.Count(i => i.ItemId == Ring), p.Inventory.Items.Count(i => i.ItemId == Wedding), p.Player.Gold));

    private static async Task<List<Marriage>> RowsAsync(TestServer server)
    {
        await using var scope = server.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().Marriages.AsNoTracking().ToListAsync();
    }

    [Fact]
    public async Task TwoBots_TheAskerTypesTheName_ThePartnerSaysYes_TheyAreEngaged_RingsSwapped_TheFeeTakenOnlyFromTheAskerAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var c = await CoupleAsync(server, "Noiva", "Noivo", ct);
        await using var _a = c.A;
        await using var _b = c.B;

        await c.AskAsync(ct);
        await c.B.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.Question, "Noiva"), StringComparison.Ordinal), Timeout, ct);
        (await StateOfAsync(server, c.PA)).Should().Be((1, 0, 5_000u), "nothing is spent until the answer");
        await c.B.AnswerQuestAsync(0, ct);
        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.Engaged, "Noivo"), Timeout, ct);
        await c.B.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.Engaged, "Noiva"), Timeout, ct);

        (await StateOfAsync(server, c.PA)).Should().Be((0, 1, 4_000u));
        (await StateOfAsync(server, c.PB)).Should().Be((0, 1, 5_000u), "only the asker pays");
        var row = (await RowsAsync(server)).Should().ContainSingle().Subject;
        (row.State, row.PartnerOf(c.PA.Player.Id)).Should().Be((MarriageState.Engaged, c.PB.Player.Id));
        c.PA.Marriage!.PartnerName.Should().Be("Noivo");
        c.PB.Marriage!.PartnerName.Should().Be("Noiva");
        server.Services.GetRequiredService<MarriageService>().IsServing(c.Npc.Vid).Should().BeFalse("she serves the next couple");
        await server.OnTheTickAsync(() => c.PA.Inventory.Items.First(i => i.ItemId == Wedding).Bound.Should().BeTrue());
    }

    [Fact]
    public async Task ARefusalOfEitherSide_TellsBoth_SpendsNothing_AndFreesTheOldLady_ForEachConditionAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var c = await CoupleAsync(server, "Recusa1", "Recusa2", ct);
        await using var _a = c.A;
        await using var _b = c.B;
        var options = server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Marriage;
        var service = server.Services.GetRequiredService<MarriageService>();
        var before = (await StateOfAsync(server, c.PA), await StateOfAsync(server, c.PB));

        async Task RefusedAsync(string what, Func<Task> make, Func<Task> restore, Text text, params object[] args)
        {
            await make();
            await c.AskAsync(ct);
            try
            {
                await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(text, args), Timeout, ct);
            }
            catch (TimeoutException)
            {
                throw new InvalidOperationException($"{what}: A heard " + string.Join(" | ", c.A.PacketLog.Select(x => x.Packet).OfType<ChatOutcoming>().Select(x => x.Message)));
            }

            await c.B.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(text, args), Timeout, ct);
            await restore();
            (await StateOfAsync(server, c.PA), await StateOfAsync(server, c.PB)).Should().Be(before, what);
            (await RowsAsync(server)).Should().BeEmpty(what);
            service.IsServing(c.Npc.Vid).Should().BeFalse(what);
        }

        await RefusedAsync("the partner is too far", () => server.OnTheTickAsync(() => c.PB.PositionX += 20_000), () => server.OnTheTickAsync(() => c.PB.PositionX -= 20_000),
            Texts.Marriage.TooFar, "Recusa2");
        await RefusedAsync("a level below the minimum", () => { options.MinLevel = 31; return Task.CompletedTask; }, () => { options.MinLevel = 1; return Task.CompletedTask; },
            Texts.Marriage.Level, "Recusa1", 31);
        await RefusedAsync("a gap of levels", async () =>
            {
                options.MaxLevelGap = 2;
                await server.OnTheTickAsync(() => c.PA.Player.Level = 20);
            },
            async () =>
            {
                options.MaxLevelGap = 15;
                await server.OnTheTickAsync(() => c.PA.Player.Level = 30);
            }, Texts.Marriage.LevelGap, 2);
        await RefusedAsync("the asker has not the yang", () => server.OnTheTickAsync(() => c.PA.Player.Gold = 10), () => server.OnTheTickAsync(() => c.PA.Player.Gold = 5_000),
            Texts.Marriage.NoYang, 1_000, "Recusa1");
        await RefusedAsync("the partner is paired already", () => server.OnTheTickAsync(() => c.PB.Marriage = new MarriageView(1, 999, "Outro", MarriageState.Engaged, DateTime.UtcNow, 0)),
            () => server.OnTheTickAsync(() => c.PB.Marriage = null), Texts.Marriage.AlreadyPaired, "Recusa2");
    }

    [Fact]
    public async Task ThePartnerSaysNo_OrDoesNotAnswerInTime_NothingIsSpent_AndASecondCoupleIsToldSheServesOneAtATimeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var c = await CoupleAsync(server, "Nega1", "Nega2", ct);
        await using var _a = c.A;
        await using var _b = c.B;
        var (third, _) = await server.EnterGameAsync("terceiro", "Terceiro", ct);
        await using var _c = third;
        var options = server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Marriage;
        var before = (await StateOfAsync(server, c.PA), await StateOfAsync(server, c.PB));

        // a "no"
        await c.AskAsync(ct);
        await c.B.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.Question, "Nega1"), StringComparison.Ordinal), Timeout, ct);

        // while she waits for the answer, another asks her: she serves one couple at a time
        await third.SendAsync(new ClickNpc { Vid = c.Npc.Vid }, ct);
        await third.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.Hello), StringComparison.Ordinal), Timeout, ct);
        await third.AnswerQuestAsync(0, ct);
        await third.WaitForAsync<QuestScript>(s => s.Source.EndsWith("[INPUT]", StringComparison.Ordinal), Timeout, ct);
        await third.SendAsync(new QuestInputString { Message = "Nega1" }, ct);
        await third.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.ServedAlready), StringComparison.Ordinal), Timeout, ct);

        await c.B.AnswerQuestAsync(1, ct);
        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.PartnerSaidNo, "Nega2"), Timeout, ct);
        (await StateOfAsync(server, c.PA), await StateOfAsync(server, c.PB)).Should().Be(before);

        // no answer: the time of the question ends it the same way
        options.AnswerSeconds = 1;
        await c.AskAsync(ct);
        await c.B.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.Question, "Nega1"), StringComparison.Ordinal), Timeout, ct);
        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.PartnerSaidNo, "Nega2") && c.A.PacketLog.Count(x => x.Packet is ChatOutcoming o && o.Message == m.Message) >= 2, Timeout, ct);
        (await StateOfAsync(server, c.PA), await StateOfAsync(server, c.PB)).Should().Be(before);
        (await RowsAsync(server)).Should().BeEmpty();
        server.Services.GetRequiredService<MarriageService>().IsServing(c.Npc.Vid).Should().BeFalse();

        // and a name that is nobody here
        options.AnswerSeconds = 30;
        await c.AskAsync(ct, typed: "Ninguem");
        await c.A.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.NoSuchPlayer, "Ninguem"), StringComparison.Ordinal), Timeout, ct);
    }

    [Fact]
    public async Task TheEngagement_IsDatedByTheClockOfTheService_NotByTheMachineAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(new Clock());
        var c = await CoupleAsync(server, "Tempo1", "Tempo2", ct);
        await using var _a = c.A;
        await using var _b = c.B;

        await c.AskAsync(ct);
        await c.B.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.Question, "Tempo1"), StringComparison.Ordinal), Timeout, ct);
        await c.B.AnswerQuestAsync(0, ct);
        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.Engaged, "Tempo2"), Timeout, ct);

        (await RowsAsync(server)).Should().ContainSingle().Which.EngagedAt.Should().Be(Clock.Moment.UtcDateTime);
    }

    [Fact]
    public async Task ASecondQuestionToTheSamePlayer_WithinThePause_IsNotAsked_AndTheAskerIsToldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(pause: 60);
        var c = await CoupleAsync(server, "Pausa1", "Pausa2", ct);
        await using var _a = c.A;
        await using var _b = c.B;

        await c.AskAsync(ct);
        await c.B.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.Question, "Pausa1"), StringComparison.Ordinal), Timeout, ct);
        await c.B.AnswerQuestAsync(1, ct); // no

        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.PartnerSaidNo, "Pausa2"), Timeout, ct);
        await c.AskAsync(ct);
        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.AskedJustNow, "Pausa2"), Timeout, ct);
        (await RowsAsync(server)).Should().BeEmpty();
    }
}

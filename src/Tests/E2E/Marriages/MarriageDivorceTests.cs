using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>CG-10, part M4: the village guardian ends a pair, together or alone, and takes a leftover Wedding Ring (docs/design/social/marriage.md)</summary>
public sealed class MarriageDivorceTests
{
    private const uint Guardian = 102, Wedding = TestServer.UselessItem, Ring = TestServer.StrengthFood;
    private const uint Fortune = 3_000_000;
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static string Pt(Text text, params object[] args) => text.Format(Language.Pt, args);

    private static async Task<TestServer> StartAsync()
    {
        var server = new TestServer
        {
            GameSettings = o =>
            {
                o.Marriage.Enabled = true;
                o.Marriage.EngagementRing = Ring;
                o.Marriage.WeddingRing = Wedding;
                o.Marriage.GuardianNpcs = [Guardian];
            }
        };
        await server.InitializeAsync();
        return server;
    }

    private sealed record Couple(HeadlessClient A, HeadlessClient B, PlayerEntity PA, PlayerEntity PB, MonsterEntity Npc);

    private static async Task<Couple> CoupleAsync(TestServer server, string a, string b, TimeSpan engagedAgo, CancellationToken ct)
    {
        var (ca, _) = await server.EnterGameAsync(a.ToLowerInvariant(), a, ct);
        var (cb, _) = await server.EnterGameAsync(b.ToLowerInvariant(), b, ct);
        var (pa, pb) = ((PlayerEntity)server.Player(a), (PlayerEntity)server.Player(b));
        var npc = server.SpawnGuard(101, TestServer.StartX + 300, TestServer.StartY, asId: Guardian);
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = pa.Map?.GetEntity(npc.Vid) is not null);
            return seen;
        }, "the guardian on the map", ct);
        await server.OnTheTickAsync(() => pa.Player.Gold = pb.Player.Gold = Fortune);
        await server.GiveItemAsync(pa, Wedding);
        await server.GiveItemAsync(pb, Wedding);
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.Marriages.Add(Marriage.Engage(pa.Player.Id, pb.Player.Id, DateTime.UtcNow - engagedAgo));
            await db.SaveChangesAsync(ct);
        }

        var service = server.Services.GetRequiredService<MarriageService>();
        await server.OnTheTickAsync(() => service.EnterAsync(pa));
        await server.OnTheTickAsync(() => service.EnterAsync(pb));
        return new Couple(ca, cb, pa, pb, npc);
    }

    private static async Task<T> OnTheTickAsync<T>(TestServer server, Func<T> read)
    {
        T result = default!;
        await server.OnTheTickAsync(() => result = read());
        return result;
    }

    private static Task<(int Weddings, uint Gold)> StateAsync(TestServer server, PlayerEntity p) =>
        OnTheTickAsync(server, () => (p.Inventory.Items.Count(i => i.ItemId == Wedding), p.Player.Gold));

    private static async Task<int> RowsAsync(TestServer server)
    {
        await using var scope = server.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().Marriages.CountAsync();
    }

    private static async Task ClickAsync(HeadlessClient bot, MonsterEntity npc, byte choice, CancellationToken ct)
    {
        await bot.SendAsync(new ClickNpc { Vid = npc.Vid }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.GuardianHello, 24), StringComparison.Ordinal), Timeout, ct);
        await bot.AnswerQuestAsync(choice, ct);
    }

    [Fact]
    public async Task ADivorceTogether_BothSayYes_TheRingsStay_BothPayHalf_AndTheRowGoesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var c = await CoupleAsync(server, "Sepa1", "Sepa2", TimeSpan.FromHours(48), ct);
        await using var _a = c.A;
        await using var _b = c.B;

        await ClickAsync(c.A, c.Npc, 0, ct);
        await c.B.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.DivorceQuestion, "Sepa1", 500_000), StringComparison.Ordinal), Timeout, ct);
        await c.B.AnswerQuestAsync(0, ct);
        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.Divorced), Timeout, ct);
        await c.B.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.Divorced), Timeout, ct);

        (await StateAsync(server, c.PA)).Should().Be((1, Fortune - 500_000));
        (await StateAsync(server, c.PB)).Should().Be((1, Fortune - 500_000));
        (await RowsAsync(server)).Should().Be(0);
        await server.OnTheTickAsync(() => (c.PA.Marriage, c.PB.Marriage).Should().Be((null, null)));
    }

    [Fact]
    public async Task BeforeTheDay_NothingIsEnded_AndNothingIsSpentAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var c = await CoupleAsync(server, "Cedo1", "Cedo2", TimeSpan.FromHours(1), ct);
        await using var _a = c.A;
        await using var _b = c.B;

        await ClickAsync(c.A, c.Npc, 1, ct);
        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.TooSoon, 24), Timeout, ct);

        (await StateAsync(server, c.PA)).Should().Be((1, Fortune));
        (await RowsAsync(server)).Should().Be(1);
    }

    [Fact]
    public async Task ADivorceAlone_PaysAlone_TheOnlinePartnerIsTold_AndHisRingIsTakenAtTheGuardianForNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var c = await CoupleAsync(server, "Sozi1", "Sozi2", TimeSpan.FromHours(48), ct);
        await using var _a = c.A;
        await using var _b = c.B;

        await ClickAsync(c.A, c.Npc, 1, ct);
        await c.A.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.ConfirmAlone, 1_000_000), StringComparison.Ordinal), Timeout, ct);
        await c.A.AnswerQuestAsync(0, ct);
        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.Divorced), Timeout, ct);
        await c.B.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.DivorcedYou, "Sozi1"), Timeout, ct);

        (await StateAsync(server, c.PA)).Should().Be((1, Fortune - 1_000_000));
        (await StateAsync(server, c.PB)).Should().Be((1, Fortune), "the rings stay, and the other paid nothing");
        (await RowsAsync(server)).Should().Be(0);
        await server.OnTheTickAsync(() => (c.PA.Marriage, c.PB.Marriage).Should().Be((null, null)));

        // the leftover ring: the guardian takes it for nothing
        await c.B.SendAsync(new ClickNpc { Vid = c.Npc.Vid }, ct);
        await c.B.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.LeftoverHello), StringComparison.Ordinal), Timeout, ct);
        await c.B.AnswerQuestAsync(0, ct);
        await c.B.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.RingTaken), Timeout, ct);
        (await StateAsync(server, c.PB)).Should().Be((0, Fortune));
    }
}

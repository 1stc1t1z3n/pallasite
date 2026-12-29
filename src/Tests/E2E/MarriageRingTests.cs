using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>CG-10, part M7: the Wedding Ring takes the user to his partner; every refusal is asked before the MP is spent (docs/design/marriage.md)</summary>
public sealed class MarriageRingTests
{
    private const uint Wedding = TestServer.UselessItem, HideAffect = 9_001;
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static string Pt(Text text, params object[] args) => text.Format(Language.Pt, args);

    private static async Task<T> OnTheTickAsync<T>(TestServer server, Func<T> read)
    {
        T result = default!;
        await server.OnTheTickAsync(() => result = read());
        return result;
    }

    [Fact]
    public async Task TheRing_TakesTheUserToThePartner_AndEveryRefusalLeavesTheMpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => { o.Marriage.Enabled = true; o.Marriage.WeddingRing = Wedding; } };
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("anel1", "Anel1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("anel2", "Anel2", ct);
        await using var _b = b;
        var (pa, pb) = ((PlayerEntity)server.Player("Anel1"), (PlayerEntity)server.Player("Anel2"));
        var options = server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Marriage;
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Pallasite.Game.Persistence.GameDbContext>();
            db.Marriages.Add(Marriage.Engage(pa.Player.Id, pb.Player.Id, DateTime.UtcNow));
            await db.SaveChangesAsync(ct);
        }

        var service = server.Services.GetRequiredService<MarriageService>();
        await server.OnTheTickAsync(() => service.EnterAsync(pa));
        await server.OnTheTickAsync(() => service.EnterAsync(pb));
        await server.GiveItemAsync(pa, Wedding);
        var slot = await a.WaitForAsync<SetItem>(i => i.ItemId == Wedding, Timeout, ct);
        var cost = await OnTheTickAsync(server, () =>
        {
            pa.Mana = pa.GetPoint(EPoint.MAX_SP);
            pb.PositionX = pa.PositionX + 20_000;
            return (uint)(pa.GetPoint(EPoint.MAX_SP) * 30L / 100);
        });
        cost.Should().BeGreaterThan(0, "the test needs a cost to see it spent or not");
        var full = await OnTheTickAsync(server, () => pa.Mana);

        async Task UseAsync() => await a.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);
        async Task RefusedAsync(string what, Text text, params object[] args)
        {
            await UseAsync();
            await a.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(text, args), Timeout, ct);
            (await OnTheTickAsync(server, () => (pa.Mana, Math.Abs(pa.PositionX - pb.PositionX) > 10_000))).Should().Be((full, true), what);
        }

        // too little MP
        await server.OnTheTickAsync(() => pa.Mana = cost - 1);
        await UseAsync();
        await a.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.RingNoMp, (int)cost), Timeout, ct);
        (await OnTheTickAsync(server, () => pa.Mana)).Should().Be(cost - 1);
        await server.OnTheTickAsync(() => pa.Mana = full);

        // a map the realm refuses, from either side
        options.RingRefusedMaps = [TestServer.MapName];
        await RefusedAsync("refused map", Texts.Marriage.RingHere);
        options.RingRefusedMaps = [];

        // no pair
        await server.OnTheTickAsync(() => pa.Marriage = null);
        await RefusedAsync("no pair", Texts.Marriage.NoPair);
        await server.OnTheTickAsync(() => service.EnterAsync(pa));

        // a partner who is hidden is answered as away
        await server.OnTheTickAsync(() => pb.AddAffect(HideAffect, EApplyType.NONE, 0, (uint)EAffectFlags.EUNHYUNG, 600, 0, evenIfZero: true));
        await UseAsync();
        await a.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.RingAway, "Anel2"), Timeout, ct);
        (await OnTheTickAsync(server, () => (pa.Mana, Math.Abs(pa.PositionX - pb.PositionX) > 10_000))).Should().Be((full, true), "hidden");
        await server.OnTheTickAsync(() => pb.RemoveAffects(HideAffect));

        // allowed: he stands beside his partner, and the cost is taken once
        await UseAsync();
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => Math.Abs(pa.PositionX - pb.PositionX) <= 400 && Math.Abs(pa.PositionY - pb.PositionY) <= 400),
            "beside his partner", ct);
        (await OnTheTickAsync(server, () => pa.Mana)).Should().Be(full - cost);
        (await OnTheTickAsync(server, () => pa.Inventory.Items.Count(i => i.ItemId == Wedding))).Should().Be(1, "the ring is never used up");

        // the item 70302 takes him there as the ring does, and stays too
        await server.GiveItemAsync(pa, TestServer.SpouseCharm);
        var charm = await a.WaitForAsync<SetItem>(i => i.ItemId == TestServer.SpouseCharm, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            pa.Mana = full;
            pb.PositionX = pa.PositionX - 20_000; // back where there is room
        });
        await a.SendAsync(new ItemUse { Window = charm.Window, Position = charm.Position }, ct);
        await TestServer.WaitUntilAsync(async () => await OnTheTickAsync(server, () => Math.Abs(pa.PositionX - pb.PositionX) <= 400), "beside him again", ct);
        (await OnTheTickAsync(server, () => (pa.Mana, pa.Inventory.Items.Count(i => i.ItemId == TestServer.SpouseCharm)))).Should().Be((full - cost, 1));

        // a partner who fought just now: nothing is spent
        await server.OnTheTickAsync(pb.NoteFight);
        var beforeFight = await OnTheTickAsync(server, () => pa.Mana);
        await UseAsync();
        await a.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.RingFighting), Timeout, ct);
        (await OnTheTickAsync(server, () => pa.Mana)).Should().Be(beforeFight);

        // the partner gone from this channel
        await b.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Anel2") is null), "Anel2 left", ct);
        var before = await OnTheTickAsync(server, () => pa.Mana);
        await UseAsync();
        await a.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.RingAway, "Anel2"), Timeout, ct);
        (await OnTheTickAsync(server, () => pa.Mana)).Should().Be(before);
    }
}

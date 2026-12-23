using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>B2-37: the duels through the notice frame (0xEF, kind 1) for a client that asked for notices, and the chat lines for one that did not</summary>
public sealed class DuelNoticeTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private async Task<(HeadlessClient Red, HeadlessClient Blue)> PairAsync(string tag, CancellationToken ct)
    {
        var (red, _) = await server.EnterGameAsync("nr" + tag, "Nr" + tag, ct);
        var (blue, _) = await server.EnterGameAsync("nb" + tag, "Nb" + tag, ct);
        await red.SendAsync(new QuestStepsAsk(), ct);
        await blue.SendAsync(new QuestStepsAsk(), ct);
        return (red, blue);
    }

    /// <summary>The next duel notice of <paramref name="duelEvent"/> the bot gets</summary>
    private static async Task<(uint Vid, string Name, ushort Level, byte Race, byte Seconds, byte Reason)> NoticeAsync(
        HeadlessClient bot, byte duelEvent, CancellationToken ct, TimeSpan? timeout = null)
    {
        var notice = await bot.WaitForAsync<Notice>(n => n.Kind == Notice.KindDuel && n.Payload[0] == duelEvent, timeout ?? Timeout, ct);
        var p = notice.Payload.ToArray().AsSpan();
        var name = System.Text.Encoding.ASCII.GetString(p.Slice(5, Notice.NameSize)).TrimEnd('\0');
        return (BitConverter.ToUInt32(p.Slice(1, 4)), name, BitConverter.ToUInt16(p.Slice(30, 2)), p[32], p[33], p[34]);
    }

    [Fact]
    public async Task AskedAndAccepted_EachSideGetsItsNotice_AndNoChatLine_AndThePvpPacketStaysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (red, blue) = await PairAsync("1", ct);
        await using var _ = red;
        await using var __ = blue;
        (await NoticeAsync(blue, Notice.BlockState, ct)).Reason.Should().Be(DuelReason.BlockOff, "he takes duels: told once after the ask");

        await red.ChatAsync("/pvp Nb1", ct);
        var asked = await NoticeAsync(blue, Notice.AskedYou, ct);
        asked.Name.Should().Be("Nr1");
        asked.Vid.Should().Be(server.Player("Nr1").Vid);
        asked.Seconds.Should().Be(30);
        asked.Level.Should().BeGreaterThan(0, "the one challenged sees the challenger's level");
        var sent = await NoticeAsync(red, Notice.YouAsked, ct);
        (sent.Name, sent.Seconds, sent.Level).Should().Be(("Nb1", (byte)30, (ushort)0), "the level of the one asked is not told to the asker");
        await blue.WaitForAsync<Pvp>(p => p.Mode == 1, Timeout, ct);

        await blue.ChatAsync("/pvp Nr1", ct);
        (await NoticeAsync(red, Notice.Ended, ct)).Reason.Should().Be(DuelReason.Started, "it started");
        (await NoticeAsync(blue, Notice.Ended, ct)).Reason.Should().Be(DuelReason.Started);
        await red.WaitForAsync<Pvp>(p => p.Mode == 2, Timeout, ct);

        await red.SyncAsync(ct);
        await blue.SyncAsync(ct);
        red.PacketLog.Select(p => p.Packet).OfType<ChatOutcoming>().Should().NotContain(c => c.Message.Contains("duel", StringComparison.OrdinalIgnoreCase), "nothing is said twice");
        blue.PacketLog.Select(p => p.Packet).OfType<ChatOutcoming>().Should().NotContain(c => c.Message.Contains("duel", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Refused_AndTakenBack_TellBothSidesWhyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (red, blue) = await PairAsync("2", ct);
        await using var _ = red;
        await using var __ = blue;
        await red.ChatAsync("/pvp Nb2", ct);
        await NoticeAsync(blue, Notice.AskedYou, ct);

        await blue.ChatAsync("/pvp_refuse Nr2", ct);
        (await NoticeAsync(blue, Notice.Ended, ct)).Reason.Should().Be(DuelReason.RefusedByYou, "refused by this player");
        (await NoticeAsync(red, Notice.Ended, ct)).Reason.Should().Be(DuelReason.RefusedByOther, "refused by the other");
        await red.WaitForAsync<Pvp>(p => p.Mode == 0, Timeout, ct);

        var (red2, blue2) = await PairAsync("3", ct);
        await using var ___ = red2;
        await using var ____ = blue2;
        await red2.ChatAsync("/pvp Nb3", ct);
        await NoticeAsync(blue2, Notice.AskedYou, ct);
        await red2.ChatAsync("/pvp_refuse Nb3", ct);
        (await NoticeAsync(red2, Notice.Ended, ct)).Reason.Should().Be(DuelReason.WithdrawnByYou, "withdrawn by this player");
        (await NoticeAsync(blue2, Notice.Ended, ct)).Reason.Should().Be(DuelReason.WithdrawnByOther, "withdrawn by the other");
    }

    [Fact]
    public async Task ARequestNobodyAnswers_RunsOutAfterThirtySecondsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (red, blue) = await PairAsync("4", ct);
        await using var _ = red;
        await using var __ = blue;
        await red.ChatAsync("/pvp Nb4", ct);
        await NoticeAsync(blue, Notice.AskedYou, ct);

        var late = TimeSpan.FromSeconds(45);
        (await NoticeAsync(red, Notice.Ended, ct, late)).Reason.Should().Be(DuelReason.Expired);
        (await NoticeAsync(blue, Notice.Ended, ct, late)).Reason.Should().Be(DuelReason.Expired);
    }

    [Fact]
    public async Task TheBlock_IsTold_RefusesAtOnce_AndIsKeptWithTheCharacterAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (red, blue) = await PairAsync("5", ct);
        await using var _ = red;
        await NoticeAsync(blue, Notice.BlockState, ct);

        await blue.ChatAsync("/pvp_block on", ct);
        (await NoticeAsync(blue, Notice.BlockState, ct)).Reason.Should().Be(DuelReason.BlockOn);
        await red.ChatAsync("/pvp Nb5", ct);
        (await NoticeAsync(red, Notice.Denied, ct)).Reason.Should().Be(DuelReason.TakesNoDuels, "he takes no duels");

        await blue.DisposeAsync(); // he leaves and comes back: the block stays
        await Task.Delay(500, ct);
        var (back, _) = await server.EnterGameAsync("nb5", "Nb5", ct);
        await using var __ = back;
        await back.SendAsync(new QuestStepsAsk(), ct);
        (await NoticeAsync(back, Notice.BlockState, ct)).Reason.Should().Be(DuelReason.BlockOn, "kept per character");
    }

    [Fact]
    public async Task ACommandOfAnUnknownName_IsDeniedWithItsReasonAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (red, blue) = await PairAsync("6", ct);
        await using var _ = red;
        await using var __ = blue;

        await red.ChatAsync("/pvp Nobody6", ct);

        (await NoticeAsync(red, Notice.Denied, ct)).Reason.Should().Be(DuelReason.NotFound, "not found");
    }
}

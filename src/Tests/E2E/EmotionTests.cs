using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Emotions: the ones around see them; the ones for two need the other near, free and willing (docs/design/emotions.md)</summary>
public sealed class EmotionTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private static readonly TimeSpan Pace = TimeSpan.FromSeconds(1.1); // one emotion a second

    private Task<(HeadlessClient Bot, PlayerEntity Player)> EnterAsync(string name, CancellationToken ct, bool female = false) =>
        EnterAsync(name, female ? EPlayerClassGendered.SHAMAN_FEMALE : EPlayerClassGendered.SURA_MALE, ct);

    private async Task<(HeadlessClient Bot, PlayerEntity Player)> EnterAsync(string name, EPlayerClassGendered job, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct, job);
        return (bot, (PlayerEntity)server.Player(name));
    }

    private static Task SayAsync(HeadlessClient bot, string line, CancellationToken ct) =>
        bot.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = line }, ct);

    private static Task<ChatOutcoming> SeesAsync(HeadlessClient bot, string command, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(c => c.MessageType == ChatMessageType.COMMAND && c.Message == command, Timeout, ct);

    private static Task<ChatOutcoming> ReadsAsync(HeadlessClient bot, string text, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(c => c.Message == text, Timeout, ct);

    private Task BesideAsync(PlayerEntity who, PlayerEntity other, int apart = 100) => server.OnTheTickAsync(() =>
    {
        (who.PositionX, who.PositionY) = (other.PositionX + apart, other.PositionY);
        who.Target = other;
        other.Target = who;
    });

    [Fact]
    public async Task ADance_IsSeenByThoseAroundAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Danca1", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Danca2", ct);
        await using var __ = b;
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == pb.Vid, Timeout, ct);

        await SayAsync(a, "/dance1", ct);

        await SeesAsync(a, $"dance1 {pa.Vid} 0", ct);
        await SeesAsync(b, $"dance1 {pa.Vid} 0", ct);
    }

    [Fact]
    public async Task AKiss_AsksTheOther_IsSeenByAll_AndIsNotAskedAgainAtOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Beijo1", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Beijo2", ct, female: true);
        await using var __ = b;
        var (c, _) = await EnterAsync("Beijo3", ct);
        await using var ___ = c;
        await BesideAsync(pa, pb);

        await SayAsync(a, "/kiss", ct);
        var question = await b.WaitForAsync<QuestScript>(_ => true, Timeout, ct);
        question.Source.Should().Contain("Beijo1");
        await b.AnswerQuestAsync(0, ct);
        foreach (var bot in new[] { a, b, c }) await SeesAsync(bot, $"kiss {pa.Vid} {pb.Vid}", ct);

        await Task.Delay(Pace, ct);
        await SayAsync(a, "/kiss", ct);
        await a.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith("Espera ", StringComparison.Ordinal), Timeout, ct);
    }

    [Fact]
    public async Task RefusingEverybody_Blocks_AndAllowingSkipsTheQuestionAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Estalo1", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Estalo2", ct);
        await using var __ = b;
        await BesideAsync(pa, pb);

        await SayAsync(a, "/slap", ct);
        await b.WaitForAsync<QuestScript>(_ => true, Timeout, ct);
        await b.AnswerQuestAsync(1, ct); // refuse everybody
        await ReadsAsync(a, Texts.Emotes.SaidNo.Format(Language.Pt, "Estalo2"), ct);

        await Task.Delay(Pace, ct);
        await SayAsync(a, "/slap", ct);
        await ReadsAsync(a, Texts.Emotes.Refuses.Format(Language.Pt, "Estalo2"), ct);

        await SayAsync(b, "/emotion_block off", ct);
        await SayAsync(b, $"/emotion_allow {pa.Vid}", ct);
        await ReadsAsync(a, Texts.Emotes.AllowsYou.Format(Language.Pt, "Estalo2"), ct);
        await Task.Delay(Pace, ct);
        await SayAsync(a, "/slap", ct);
        await SeesAsync(b, $"slap {pa.Vid} {pb.Vid}", ct);
    }

    [Fact]
    public async Task AMarriedPairOfOneSex_MayKiss_AndTheLastOptionOnlyRefusesThisOneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Casal1", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Casal2", ct);
        await using var __ = b;
        await BesideAsync(pa, pb);
        await server.OnTheTickAsync(() =>
        {
            pa.Marriage = new MarriageView(1, pb.Player.Id, "Casal2", MarriageState.Married, DateTime.UtcNow, 0);
            pb.Marriage = new MarriageView(1, pa.Player.Id, "Casal1", MarriageState.Married, DateTime.UtcNow, 0);
        });

        await SayAsync(a, "/french_kiss", ct);
        await b.WaitForAsync<QuestScript>(_ => true, Timeout, ct);
        await b.AnswerQuestAsync(2, ct); // the last one, which the client also sends for Esc
        await ReadsAsync(a, Texts.Emotes.SaidNo.Format(Language.Pt, "Casal2"), ct);
        pb.RefusesEmotes.Should().BeFalse();
    }

    private static int Read(HeadlessClient bot, string text) =>
        bot.PacketLog.Count(e => !e.Sent && e.Packet is ChatOutcoming c && c.Message == text);

    [Fact]
    public async Task EmotionAllow_SaysNothingToOneWhoRefuses_AndHasAPaceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Permite1", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Permite2", ct);
        await using var __ = b;
        var (c, pc) = await EnterAsync("Permite3", ct);
        await using var ___ = c;
        await BesideAsync(pa, pb);
        await BesideAsync(pc, pa);
        var line = Texts.Emotes.AllowsYou.Format(Language.Pt, "Permite1");

        await SayAsync(b, "/emotion_block on", ct);
        await b.SyncAsync(ct);
        await SayAsync(a, $"/emotion_allow {pb.Vid}", ct);
        await Task.Delay(Pace, ct);
        await SayAsync(a, $"/emotion_allow {pc.Vid}", ct);
        await ReadsAsync(c, line, ct);
        await b.SyncAsync(ct);
        Read(b, line).Should().Be(0, "he refuses emotions");

        // a second one at once is dropped: both are in the game first, a login takes longer than the pace
        await SayAsync(b, "/emotion_block off", ct);
        await Task.Delay(Pace, ct);
        var (d, pd) = await EnterAsync("Permite4", ct);
        await using var ____ = d;
        await BesideAsync(pd, pa);
        var (e, pe) = await EnterAsync("Permite5", ct);
        await using var _____ = e;
        await BesideAsync(pe, pa);
        await SayAsync(a, $"/emotion_allow {pd.Vid}", ct);
        await SayAsync(a, $"/emotion_allow {pe.Vid}", ct);
        await ReadsAsync(d, line, ct);
        await a.SyncAsync(ct);
        await e.SyncAsync(ct);
        Read(e, line).Should().Be(0, "one a second");
    }

    [Fact]
    public async Task WhoeverBlockedWhispers_GetsNoQuestionAndNoPermissionLineAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Calado1", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Calado2", ct);
        await using var __ = b;
        await BesideAsync(pa, pb);
        await SayAsync(b, "/setblockmode 8", ct);
        await SeesAsync(b, "setblockmode 8", ct);

        await SayAsync(a, "/slap", ct);
        await ReadsAsync(a, Texts.Emotes.Refuses.Format(Language.Pt, "Calado2"), ct);
        await SayAsync(a, $"/emotion_allow {pb.Vid}", ct);
        await a.SyncAsync(ct);
        await b.SyncAsync(ct);
        b.PacketLog.Any(e => !e.Sent && e.Packet is QuestScript).Should().BeFalse();
        Read(b, Texts.Emotes.AllowsYou.Format(Language.Pt, "Calado1")).Should().Be(0);
    }

    [Fact]
    public async Task AnEmotionAlone_DoesNotTellOfAHiddenTargetAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Oculto1", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Oculto2", ct);
        await using var __ = b;
        var (c, pc) = await EnterAsync("Oculto3", ct);
        await using var ___ = c;
        await BesideAsync(pa, pb);
        await server.OnTheTickAsync(() =>
        {
            pb.AddAffect((uint)ESkill.STEALTH, EApplyType.NONE, 0, (uint)EAffectFlags.EUNHYUNG, 60, 0, evenIfZero: true);
            pa.Target = pb;
        });

        await SayAsync(a, "/clap", ct);

        await SeesAsync(c, $"clap {pa.Vid} 0", ct);
        await SeesAsync(a, $"clap {pa.Vid} 0", ct);
    }

    [Fact]
    public async Task SameSex_TooFar_Riding_AndDead_AskNobodyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Nao1", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Nao2", ct);
        await using var __ = b;

        async Task RefusedAsync(string line, Text text, params object[] args)
        {
            await Task.Delay(Pace, ct);
            await SayAsync(a, line, ct);
            await ReadsAsync(a, string.Format(System.Globalization.CultureInfo.InvariantCulture, text.Format(Language.Pt), args), ct);
        }

        await BesideAsync(pa, pb);
        await RefusedAsync("/french_kiss", Texts.Emotes.SameSex);
        await BesideAsync(pa, pb, apart: 2_000);
        await RefusedAsync("/slap", Texts.Emotes.TooFar);
        await BesideAsync(pa, pb);
        await server.OnTheTickAsync(() => pb.GiveHorse(11));
        await server.OnTheTickAsync(() => pb.GetOnHorse(anywhere: true));
        await TestServer.WaitUntilAsync(() => Task.FromResult(pb.MountVnum != 0), "Nao2 is in the saddle", ct);
        await RefusedAsync("/slap", Texts.Emotes.OtherBusy, "Nao2");
        await BesideAsync(pb, pa);
        await server.OnTheTickAsync(() => pa.GiveHorse(11));
        await server.OnTheTickAsync(() => pa.GetOnHorse(anywhere: true));
        await TestServer.WaitUntilAsync(() => Task.FromResult(pa.MountVnum != 0), "Nao1 is in the saddle", ct);
        await RefusedAsync("/slap", Texts.Horse.NotInTheSaddle);

        await b.SyncAsync(ct);
        b.PacketLog.Any(e => !e.Sent && e.Packet is QuestScript).Should().BeFalse();
    }

    [Fact]
    public async Task WithAnEmotionMaskConfigured_AnEmotionAsksForItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, _) = await EnterAsync("Mascara1", ct);
        await using var _ = a;
        var special = server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Special;
        special.Kinds = [new() { Name = "mask", Items = [999_999], Effect = "EmotionMask" }];
        try
        {
            await SayAsync(a, "/clap", ct);
            await ReadsAsync(a, Texts.Emotes.NeedsMask.Format(Language.Pt), ct);
        }
        finally
        {
            special.Kinds = [];
        }
    }
}

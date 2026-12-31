using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Three kingdoms in one place: who reads an ordinary line and a whisper (docs/design/social/kingdom-languages.md)</summary>
public sealed class KingdomLanguageTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private const string Words = "vamos caçar lobos amanhã";

    private static async Task<ChatOutcoming> SaysAsync(HeadlessClient speaker, HeadlessClient reader, string words, CancellationToken ct)
    {
        await speaker.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = words }, ct);
        return await NextAsync(reader, ct);
    }

    // the next line with these words: the lines the bots send to know they are in the game are shorter
    private static Task<ChatOutcoming> NextAsync(HeadlessClient reader, CancellationToken ct) =>
        reader.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.NORMAL && m.Message.Length == "Lingua1 : ".Length + Words.Length, Timeout, ct);

    private static string Scrambled(string speaker, int share) =>
        KingdomLanguage.Scramble($"{speaker} : {Words}", speaker.Length + 3, EEmpire.SHINSOO, share);

    [Fact]
    public async Task AnotherKingdom_ReadsAsFarAsItsSkill_AndTheRingOnEitherSideReadsAllAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        // the row of the language skill, as a realm's skill table has it: a support skill up to 20
        await using var server = new TestServer { SkillRows = ["126\tLanguage\t0\t1\t20\t0\tNONE\t0\t0\t0\t0\t0\t0\t0\t\t\tNONE\t0\t0\t\t0\t0\tNORMAL\t1\t1\t0\t0"] };
        await server.InitializeAsync();
        await using var shinsoo = (await server.EnterGameAsync("lingua1", "Lingua1", ct)).Item1;
        await using var same = (await server.EnterGameAsync("lingua2", "Lingua2", ct)).Item1;
        await using var chunjo = (await server.EnterGameAsync("lingua3", "Lingua3", ct)).Item1;
        await using var jinno = (await server.EnterGameAsync("lingua4", "Lingua4", ct)).Item1;
        var (speaker, reader) = ((PlayerEntity)server.Player("Lingua1"), (PlayerEntity)server.Player("Lingua3"));
        await server.OnTheTickAsync(() =>
        {
            speaker.Empire = EEmpire.SHINSOO;
            ((PlayerEntity)server.Player("Lingua2")).Empire = EEmpire.SHINSOO;
            reader.Empire = EEmpire.CHUNJO;
            ((PlayerEntity)server.Player("Lingua4")).Empire = EEmpire.JINNO;
        });
        var clear = $"Lingua1 : {Words}";

        (await SaysAsync(shinsoo, same, Words, ct)).Message.Should().Be(clear);
        var vid = await server.ReadAsync(() => speaker.Vid);
        foreach (var (bot, kingdom) in new[] { (chunjo, EEmpire.CHUNJO), (jinno, EEmpire.JINNO) })
        {
            var line = await NextAsync(bot, ct);
            (line.Vid, line.Message, line.Empire).Should().Be((vid, Scrambled("Lingua1", 10), kingdom));
        }

        await server.OnTheTickAsync(() => reader.Skills.SetLevel(ESkill.LANGUAGE_SHINSOO, (ESkillLevel)1));
        (await SaysAsync(shinsoo, chunjo, Words, ct)).Message.Should().Be(Scrambled("Lingua1", 20));

        await server.OnTheTickAsync(() => reader.Skills.SetLevel(ESkill.LANGUAGE_SHINSOO, ESkillLevel.MASTER_M1));
        (await SaysAsync(shinsoo, chunjo, Words, ct)).Message.Should().Be(clear);
        await server.OnTheTickAsync(() => reader.Skills.SetLevel(ESkill.LANGUAGE_SHINSOO, ESkillLevel.UNLEARNED));

        // the ring on the reader, then on the speaker
        await server.OnTheTickAsync(() => reader.OverrideSpecialGains(new SpecialGains { LanguageRing = true }));
        (await SaysAsync(shinsoo, chunjo, Words, ct)).Message.Should().Be(clear);
        await server.OnTheTickAsync(() =>
        {
            reader.OverrideSpecialGains(default);
            speaker.OverrideSpecialGains(new SpecialGains { LanguageRing = true });
        });
        (await SaysAsync(shinsoo, chunjo, Words, ct)).Message.Should().Be(clear);
        await server.OnTheTickAsync(() => speaker.OverrideSpecialGains(default));

        // a whisper has no name in its text
        await shinsoo.SendAsync(new WhisperIncoming { NameTo = "Lingua3", Message = Words }, ct);
        var whisper = await chunjo.WaitForAsync<WhisperOutcoming>(m => m.NameFrom == "Lingua1", Timeout, ct);
        whisper.Message.Should().Be(KingdomLanguage.Scramble(Words, 0, EEmpire.SHINSOO, 10)).And.NotBe(Words);

        // nobody learns the language he was born with, by a book or by a point
        var own = await server.ReadAsync(() =>
        {
            speaker.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            var byBook = ((Pallasite.Game.Skills.PlayerSkills)speaker.Skills).CanLearnSkillByBook(ESkill.LANGUAGE_SHINSOO, out _);
            speaker.Skills.SkillUp(ESkill.LANGUAGE_SHINSOO);
            return (byBook, speaker.Skills[ESkill.LANGUAGE_SHINSOO]?.Level);
        });
        own.Should().Be((false, ESkillLevel.UNLEARNED));
        await shinsoo.WaitForAsync<ChatOutcoming>(
            m => m.MessageType == ChatMessageType.INFO && (m.Message == "Já falas a língua do teu reino." || m.Message == "You already speak your kingdom's language."), Timeout, ct);
    }

    [Fact]
    public async Task WithTheRuleOff_EverybodyReadsEverythingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Chat.KingdomLanguages = false };
        await server.InitializeAsync();
        await using var speaker = (await server.EnterGameAsync("lingua5", "Lingua5", ct)).Item1;
        await using var other = (await server.EnterGameAsync("lingua6", "Lingua6", ct)).Item1;
        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player("Lingua6")).Empire = EEmpire.JINNO);

        (await SaysAsync(speaker, other, Words, ct)).Message.Should().Be($"Lingua5 : {Words}");
    }
}

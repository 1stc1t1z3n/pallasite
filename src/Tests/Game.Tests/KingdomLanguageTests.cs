using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Tests;
using Microsoft.Extensions.Options;
using Xunit;

namespace Game.Tests;

/// <summary>What a line of one kingdom reads as to another: the pure rule of docs/design/kingdom-languages.md</summary>
public class KingdomLanguageTests
{
    private static string Read(string text, int share = 0, EEmpire kingdom = EEmpire.SHINSOO) =>
        KingdomLanguage.Scramble(text, 0, kingdom, share);

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 20)]
    [InlineData(2, 23)]
    [InlineData(10, 55)]
    [InlineData(19, 90)]
    [InlineData(20, 100)]
    [InlineData(40, 100)]
    public void TheShareOfALevel(int level, int share) => KingdomLanguage.ReadableShare(level).Should().Be(share);

    [Theory]
    [InlineData(10)]
    [InlineData(20)]
    [InlineData(55)]
    [InlineData(90)]
    public void ThatShareOfTheLettersStays(int share)
    {
        var line = new string('a', 100);
        Read(line, share).Count(c => c == 'a').Should().Be(share);
        Read(line, share).Should().Be(Read(line, share), "the same for every reader of a level");
    }

    [Fact]
    public void OnlyLettersChange_OneForOne_WithTheirCapitals_AndTheStartOfTheLineStays()
    {
        const string line = "Ana : Ola, 123! +-% MUNDO";
        var read = KingdomLanguage.Scramble(line, "Ana : ".Length, EEmpire.SHINSOO, 0);

        read.Should().HaveLength(line.Length).And.StartWith("Ana : ").And.NotBe(line);
        for (var i = 6; i < line.Length; i++)
        {
            if (char.IsLetter(line[i])) char.IsUpper(read[i]).Should().Be(char.IsUpper(line[i]));
            else read[i].Should().Be(line[i]);
        }

        Read(line, 100).Should().Be(line);
    }

    [Fact]
    public void AnAccentedLetter_IsItsBaseLetter() => Read("\u00C1\u00E7\u00E3o \u00E9 \u00FC").Should().Be(Read("Acao e u"));

    [Fact]
    public void TheCodesOfALinkStay_AndItsVisibleTextDoesNot()
    {
        const string link = "|cffffc700|Hitem:13:0:0:0|h[Espada]|h|r";
        var read = Read(link);
        read.Should().StartWith("|cffffc700|Hitem:13:0:0:0|h[").And.EndWith("]|h|r").And.NotContain("Espada");
    }

    [Theory] // nothing that only looks like a code carries clear letters past the table
    [InlineData("|Hola mundo segredo|h")]
    [InlineData("|Hitem:segredo|h")]
    [InlineData("|csegredo!!")]
    [InlineData("| segredo")]
    public void AFalseCode_IsReadAsText(string text) => Read(text).Should().NotContain("segredo");

    [Fact] // CLAUDE.md rule 5: the rule costs a line nothing while nobody of another kingdom is near
    public void ALineAmongItsOwnKingdom_AllocatesItsPacketAndNoMore()
    {
        using var world = new TickWorld(mobs: 0, players: 3);
        for (var i = 0; i < 3; i++) world.Tick();
        var speaker = world.Players[0];
        speaker.NearbyEntities.Count.Should().Be(2);
        var chat = new ChatManager(NSubstitute.Substitute.For<Pallasite.API.ICacheManager>(), NSubstitute.Substitute.For<Pallasite.API.IGameServer>()); // an ordinary line uses neither the cache nor the server
        const string line = "Ana : ola mundo";
        chat.Talk(speaker, line);

        var own = AllocationProbe.Bytes(() => chat.Talk(speaker, line));
        world.Get<IOptions<GameOptions>>().Value.Chat.KingdomLanguages = false;
        var off = AllocationProbe.Bytes(() => chat.Talk(speaker, line));
        world.Get<IOptions<GameOptions>>().Value.Chat.KingdomLanguages = true;
        world.Players[1].Empire = EEmpire.JINNO;
        var foreign = AllocationProbe.Bytes(() => chat.Talk(speaker, line));

        own.Should().Be(off).And.BeLessThan(foreign);
    }

    [Fact]
    public void EachKingdomHasItsOwnTable_OfEveryLetter_WithNoneItself()
    {
        foreach (var table in KingdomLanguage.Tables)
        {
            table.Order().Should().Equal("abcdefghijklmnopqrstuvwxyz");
            table.Where((c, i) => c == 'a' + i).Should().BeEmpty();
        }

        KingdomLanguage.Tables.Distinct().Should().HaveCount(3);
        KingdomLanguage.SkillOf(EEmpire.SHINSOO).Should().Be(ESkill.LANGUAGE_SHINSOO);
        KingdomLanguage.SkillOf(EEmpire.JINNO).Should().Be(ESkill.LANGUAGE_JINNO);
    }
}

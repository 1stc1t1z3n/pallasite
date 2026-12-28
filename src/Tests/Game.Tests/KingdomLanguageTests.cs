using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.API.Core.Models;
using Pallasite.Tests;
using Microsoft.Extensions.Options;
using Xunit;
using Pallasite.Networking;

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
        const string link = "|cffffc700|Hitem:13:0:0:0:0|h[Espada]|h|r";
        var read = Read(link);
        read.Should().StartWith("|cffffc700|Hitem:13:0:0:0:0|h[").And.EndWith("]|h|r").And.NotContain("Espada");
    }

    [Theory] // nothing that only looks like a code carries clear letters past the table
    [InlineData("|Hola mundo segredo|h")]
    [InlineData("|Hitem:segredo|h")]
    [InlineData("|csegredo!!")]
    [InlineData("| segredo")]
    public void AFalseCode_IsReadAsText(string text) => Read(text).Should().NotContain("segredo");

    [Theory] // only an item's link, in its shape: five numbers in hex, then pairs of a bonus and its value, seven pairs at the most
    [InlineData("item:13:0:0:0:0", true)]
    [InlineData("item:4e2a:1:28d5:0:0:1:2bc:35:-5", true)]
    [InlineData("item:1:0:0:0:0:1:1:2:2:3:3:4:4:5:5:6:6:7:7", true)]
    [InlineData("item:ffffffff:ffffffff:ffffffff:ffffffff:ffffffff:ff:ffffffff:1:-32768", true)] // the longest a real item needs
    [InlineData("item:13:0:0:0:0:100:1", false)] // a bonus is one byte
    [InlineData("segredo:13:0:0:0:0", false)]
    [InlineData("item:13:0:0:0", false)]
    [InlineData("item:13:0:0:0:0:1", false)]
    [InlineData("item:13:0:0:0:0:1:1:2:2:3:3:4:4:5:5:6:6:7:7:8:8", false)]
    [InlineData("item:13:0:0:0:123456789", false)]
    [InlineData("item:13:0:0:0:g", false)]
    [InlineData("item:13:0:-1:0:0", false)]
    public void OnlyAnItemsLink_KeepsItsData(string data, bool kept)
    {
        var line = $"|H{data}|h";
        Read(line).StartsWith(line[..^2], StringComparison.Ordinal).Should().Be(kept);
    }

    [Theory] // letters that are not from a to z, of another alphabet or with a mark not listed, change too
    [InlineData("\u03B1\u03B2\u03B3\u03B4\u0393")]
    [InlineData("\u043F\u0440\u0438\u0432\u0435\u0442")]
    [InlineData("\u0159\u015F\u0103\u0142\u017C")]
    [InlineData("\u00AA\u00BA\u00B5")]
    public void EveryLetterChanges_OneForOne(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var read = Read(text);
        read.Should().HaveLength(text.Length);
        read.All(char.IsAsciiLetter).Should().BeTrue();
    }

    [Theory]
    [InlineData(50, 50)]
    [InlineData(101, 100)]
    [InlineData(int.MaxValue, 100)]
    [InlineData(-5, 0)]
    public void ABooksChance_IsAPercent(int value, int chance)
    {
        ItemUseHandler.BookChance(ESkill.LANGUAGE_JINNO, new ItemData { Values = [128, value, 0, 0, 0, 0] }).Should().Be(chance);
        ItemUseHandler.BookChance(ESkill.COMBO, new ItemData { Values = [value, 0, 0, 0, 0, 0] }).Should().Be(chance);
    }

    [Fact] // a chat line is one byte a char, so a letter outside the basic plane reaches no client: the rule needs no case for one
    public void ALetterOutsideTheBasicPlane_NeverReachesAClient()
    {
        ReadOnlySpan<byte> everyByte = Enumerable.Range(1, 255).Select(x => (byte)x).ToArray();
        everyByte.ReadNullTerminatedString().Any(char.IsSurrogate).Should().BeFalse();

        var written = new byte[8];
        written.WriteString("𝐀", 0, written.Length);
        ((ReadOnlySpan<byte>)written).ReadNullTerminatedString().Should().Be("??");
    }

    [Fact] // a chat line is one byte a char, so a letter outside the basic plane reaches no client: the rule needs no case for one
    public void ALetterOutsideTheBasicPlane_NeverReachesAClient()
    {
        ReadOnlySpan<byte> everyByte = Enumerable.Range(1, 255).Select(x => (byte)x).ToArray();
        everyByte.ReadNullTerminatedString().Any(char.IsSurrogate).Should().BeFalse();

        var written = new byte[8];
        written.WriteString("𝐀", 0, written.Length);
        ((ReadOnlySpan<byte>)written).ReadNullTerminatedString().Should().Be("??");
    }

    [Fact] // eight hex digits can spell words: a colour code stays only before the link it colours
    public void AColourCode_StaysOnlyBeforeALink()
    {
        Read("|cfacebead ola").Should().NotContain("facebead");
        Read("|cfacebead|r|cfacebead|Hsegredo:1|h").Should().NotContain("facebead").And.NotContain("segredo");
        Read("|cfff1e6c0|Hitem:10:0:0:0:0|h[a]|h|r").Should().StartWith("|cfff1e6c0|Hitem:10:0:0:0:0|h[");
    }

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

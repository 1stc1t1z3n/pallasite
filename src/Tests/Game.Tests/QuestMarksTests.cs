using AwesomeAssertions;
using CsCheck;
using Pallasite.Game.Quest;
using Xunit;

namespace Game.Tests;

/// <summary>The marks of a quest text (quests-from-files.md, 5c): read once, shown plain to the original client and as tokens to our window</summary>
public sealed class QuestMarksTests
{
    private sealed class LongNames : IMarkNames
    {
        public string? NameOf(MarkKind kind, string arg) => "Garra de Lobo Azul";

        public uint IdOf(MarkKind kind, string arg) => 7;
    }

    private static string[] Wrapped(string template, int max = 20) =>
        [.. QuestMarks.Wrap(QuestMarks.Parse(template, [])!, new LongNames(), max).Select(l => (l.Goes ? "+" : "") + QuestMarks.RenderPlain(l.Pieces, new LongNames(), []))];

    [Fact]
    public void Wrap_BreaksBetweenWords_NeverInsideAName()
    {
        Wrapped("Traz-me cinco garras de lobo, depressa.").Should().Equal("Traz-me cinco garras", "+de lobo, depressa.");
        Wrapped("Traz {item:7}, e volta.").Should().Equal("Traz", "+Garra de Lobo Azul,", "+e volta.");
        Wrapped("Um.{p}Dois e três.").Should().Equal("Um.", "Dois e três.");
        Wrapped("aaaaaaaaaaaaaaaaaaaaaaaaa b").Should().Equal("aaaaaaaaaaaaaaaaaaaa", "+aaaaa b");
        Wrapped("").Should().BeEmpty();
    }

    /// <summary>A strong that goes over the end of a line is closed there and opened again, so a line and a page stand alone</summary>
    [Fact]
    public void Wrap_ClosesAStrongAtTheEndOfALine()
    {
        var lines = QuestMarks.Wrap(QuestMarks.Parse("Lê: *do céu caiu a noite em pedaços*.", [])!, new LongNames(), 12);

        lines.Should().HaveCountGreaterThan(2);
        lines.Should().OnlyContain(l => l.Pieces.Count(p => p.Kind == PieceKind.Strong) % 2 == 0);
        string.Join(" ", lines.Select(l => QuestMarks.RenderPlain(l.Pieces, new LongNames(), []))).Should().Be("Lê: do céu caiu a noite em pedaços.");
    }

    /// <summary>The window wraps by itself: a line that goes on is joined to the one before, another text is a new paragraph</summary>
    [Fact]
    public void TheWindow_GetsTheTextWhole()
    {
        List<WrappedLine> lines = [.. QuestMarks.Wrap(QuestMarks.Parse("Traz cinco garras de lobo.", [])!, Known, 12), .. QuestMarks.Wrap(QuestMarks.Parse("Depressa.", [])!, Known, 12)];

        lines.Should().HaveCount(4);
        System.Text.Encoding.UTF8.GetString(QuestWindow.BodyOf(lines, Known)).Should().Be("Traz cinco garras de lobo.\u0004Depressa.");
    }

    private static readonly string[] Bits = ["a", "lobo", "extraordinariamente", "{item:7}", "*x", "y*", " ", "  ", "{p}", "{{", "é,"];

    [Fact]
    public void Wrap_OfAnyText_KeepsEveryWord_AndNoLineIsTooLong() =>
        Gen.Select(Gen.Int[0, Bits.Length - 1].Select(i => Bits[i]).Array[0, 40], Gen.Int[18, 50]).Sample((parts, max) =>
        {
            if (QuestMarks.Parse(string.Concat(parts), []) is not { } pieces) return;
            var lines = QuestMarks.Wrap(pieces, new LongNames(), max);
            var shown = lines.Select(l => QuestMarks.RenderPlain(l.Pieces, new LongNames(), [])).ToArray();
            string.Concat(shown).Replace(" ", "", StringComparison.Ordinal).Should().Be(QuestMarks.RenderPlain(pieces, new LongNames(), []).Replace(" ", "", StringComparison.Ordinal));
            lines.Should().OnlyContain(l => l.Pieces.Count(p => p.Kind == PieceKind.Strong) % 2 == 0);
            // only what is glued to a name may go over
            shown.Should().OnlyContain(s => s.Length > 0 && (s.Length <= max || !s.Contains("  ", StringComparison.Ordinal) && s.Contains("Garra", StringComparison.Ordinal)));
        });

    private sealed class Names(Dictionary<(MarkKind, string), string> known) : IMarkNames
    {
        public string? NameOf(MarkKind kind, string arg) => known.GetValueOrDefault((kind, arg));

        public uint IdOf(MarkKind kind, string arg) => kind switch
        {
            MarkKind.Item or MarkKind.Monster => uint.Parse(arg, System.Globalization.CultureInfo.InvariantCulture),
            MarkKind.Count => 2,
            MarkKind.Key => QuestMarks.Keys[arg],
            _ => 0,
        };
    }

    private static readonly Names Known = new(new()
    {
        [(MarkKind.Item, "70038")] = "Wolf Claw",
        [(MarkKind.Monster, "106")] = "Grey Wolf",
        [(MarkKind.Npc, "captain")] = "Captain Ardan",
        [(MarkKind.Count, "wolves")] = "20",
    });

    private static List<MarkPiece> Pieces(string template)
    {
        var errors = new List<string>();
        var pieces = QuestMarks.Parse(template, errors);
        errors.Should().BeEmpty();
        return pieces!;
    }

    [Theory]
    [InlineData("Slay {count:wolves} {monster:106}.", "Slay 20 Grey Wolf.")]
    [InlineData("Bring {item:70038} to {npc:captain}.", "Bring Wolf Claw to Captain Ardan.")]
    [InlineData("Bring *{count:wolves}* of them.", "Bring 20 of them.")]
    [InlineData("{monster:106|Lobos Cinza} e {item:70038|Garras}", "Lobos Cinza e Garras")]
    [InlineData("a{p}b", "a b")]
    [InlineData("{{x}} {|} {*} 5", "{x} | * 5")]
    [InlineData("A {item:99999} appears", "A 99999 appears")]
    public void TheMarks_ShowTheNameInPlaceForTheOriginalClient(string template, string shown) =>
        QuestMarks.RenderPlain(Pieces(template), Known, []).Should().Be(shown);

    [Fact]
    public void TheArgumentsOfATemplate_AreFilledOnce_AndANameThatHoldsAMarkStaysPlainText()
    {
        var pieces = Pieces("Hi {0}, you have {1:N0} of {2}.");
        QuestMarks.RenderPlain(pieces, Known, ["{item:70038}", 1234, "x"]).Should().Be("Hi {item:70038}, you have 1,234 of x.");
        QuestMarks.RenderPlain(pieces, Known, ["A"]).Should().Be("Hi A, you have {1} of {2}.");
    }

    [Theory]
    [InlineData("{colour:red}", "is not a mark")]
    [InlineData("{item:abc}", "a vnum")]
    [InlineData("{item:0}", "a vnum")]
    [InlineData("{key:nothing}", "not one of")]
    [InlineData("{npc:Big Boss}", "lower case")]
    [InlineData("{count:wolves|many}", "no words")]
    [InlineData("{monster:106|}", "1 to 32")]
    [InlineData("a {monster:106", "never closed")]
    [InlineData("a } b", "closes nothing")]
    [InlineData("*strong", "never closed")]
    [InlineData("{/skills}", "is not a mark")]
    public void ATextOutsideTheTable_IsAnError(string template, string why)
    {
        var errors = new List<string>();
        QuestMarks.Parse(template, errors).Should().BeNull();
        errors.Should().Contain(e => e.Contains(why, StringComparison.Ordinal));
    }

    [Fact]
    public void TheBody_HasTheTokensOfTheMarks_ForAnItemAndAMonsterOnlyTheirOwnWords()
    {
        var body = QuestMarks.RenderBody(Pieces("Slay *{count:wolves}* {monster:106}, bring {item:70038|Claws}{p}{npc:captain}"), Known, []);

        body[0..5].Should().Equal("Slay "u8.ToArray());
        body[5].Should().Be(0x03);
        body[6..16].Should().Equal(0x01, 5, 2, 0, 0, 0, 2, (byte)'2', (byte)'0', 0x02); // a count: its order, the digits
        body.AsSpan().IndexOf(new byte[] { 0x01, 2, 106, 0, 0, 0, 0, 0x02 }).Should().BeGreaterThan(0, "a monster: its vnum, no words: the client draws the name");
        body.AsSpan().IndexOf(new byte[] { 0x01, 1, 0x96, 0x11, 0x01, 0, 5 }).Should().BeGreaterThan(0, "an item with its own words");
        body.Should().Contain((byte)0x04, "a paragraph");
        body.AsSpan().IndexOf(new byte[] { 0x01, 3, 0, 0, 0, 0, 13 }).Should().BeGreaterThan(0, "an npc: the id is 0 and the words are the name in the player's language (13 bytes)");
    }

    [Fact]
    public void ABodyThatIsTooLong_IsCutAtAPieceOrACharacter_NeverInsideAMark_AndAStrongIsClosed()
    {
        var long_ = "*" + new string('ã', 200) + "{item:70038}" + new string('b', 50) + "*";
        var body = QuestMarks.RenderBody(Pieces(long_), Known, [], max: 100);

        body.Length.Should().BeLessThanOrEqualTo(100);
        body[0].Should().Be(0x03);
        body[^1].Should().Be(0x03, "the strong that was open is closed");
        var text = System.Text.Encoding.UTF8.GetString(body[1..^1]);
        text.Should().MatchRegex("^ã+$", "the cut is on the boundary of a character, and the mark that did not fit is not there at all");
    }

    [Fact]
    public void ABytesBelow0x20InAText_NeverReachTheBodyAsAToken()
    {
        var body = QuestMarks.RenderBody(Pieces("Hi {0}!"), Known, ["a\u0001b\u0004c"]);
        System.Text.Encoding.UTF8.GetString(body).Should().Be("Hi a b c!");
    }

    [Fact]
    public void ACutOfUtf8_NeverSplitsACharacter()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("aãb");
        QuestMarks.Cut(bytes, 2).Should().Equal((byte)'a');
        QuestMarks.Cut(bytes, 3).Should().Equal(System.Text.Encoding.UTF8.GetBytes("aã"));
        QuestMarks.Cut(bytes, 9).Should().Equal(bytes);
    }

    [Fact]
    public void TheShownLength_CountsAMarkAsTheLongestNameOfItsKind_AndTheWordsOfOnesOwnWhenGiven()
    {
        var longest = new Dictionary<MarkKind, int> { [MarkKind.Monster] = 20 };
        QuestMarks.ShownLength(Pieces("Slay {count:wolves} {monster:106}"), longest).Should().Be(5 + 3 + 1 + 20);
        QuestMarks.ShownLength(Pieces("{monster:106|Lobos}"), longest).Should().Be(5);
    }

    [Theory]
    [InlineData("{0:N0}", true)]
    [InlineData("{0:#,##0.00}", true)]
    [InlineData("{0:{x}}", false)]
    [InlineData("{0:a b}", false)]
    [InlineData("{0:a|b}", false)]
    [InlineData("{0:N99}", true)]
    [InlineData("{0:N999999999}", false)]
    [InlineData("{0:D}", true)]
    [InlineData("{0:NN}", false)]
    [InlineData("{0:#,##0.000000000}", false)]
    public void TheFormatOfAnArgument_IsFromAClosedSetOfCharacters(string template, bool fine)
    {
        var errors = new List<string>();
        (QuestMarks.Parse(template, errors) is not null).Should().Be(fine);
    }

    [Fact]
    public void AText_HasAtMostTwelveMarks()
    {
        var errors = new List<string>();
        QuestMarks.Parse(string.Concat(Enumerable.Repeat("{item:70038}", QuestMarks.MaxMarks)), errors).Should().NotBeNull();
        QuestMarks.Parse(string.Concat(Enumerable.Repeat("{item:70038}", QuestMarks.MaxMarks + 1)), errors).Should().BeNull();
        errors.Should().Contain(e => e.Contains("13 marks", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1197)]
    [InlineData(1198)]
    [InlineData(1199)]
    [InlineData(1200)]
    [InlineData(1201)]
    public void AStrong_OpensOnlyWithRoomForItsEnd_SoTheBodyNeverPassesTheLimit(int letters)
    {
        var body = QuestMarks.RenderBody(Pieces("*" + new string('a', letters) + "*"), Known, []);
        body.Length.Should().BeLessThanOrEqualTo(QuestMarks.MaxBody);
        body.Count(b => b == QuestMarks.TokenStrong).Should().BeInRange(0, 2).And.Match(n => n % 2 == 0, "a strong that opens closes");
        // the text before a strong that did not fit is whole
        var plain = QuestMarks.RenderBody(Pieces(new string('a', 1199) + "*bc*"), Known, []);
        plain.Length.Should().BeLessThanOrEqualTo(QuestMarks.MaxBody);
        plain.Count(b => b == QuestMarks.TokenStrong).Should().Be(0, "at 1199 bytes there is no room for both ends");
        var exact = QuestMarks.RenderBody(Pieces(new string('a', 1198) + "*b*"), Known, []);
        exact.Length.Should().Be(1200, "both ends fit and nothing inside");
        exact.Count(b => b == QuestMarks.TokenStrong).Should().Be(2);
    }
}

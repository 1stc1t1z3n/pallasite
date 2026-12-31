using AwesomeAssertions;
using Pallasite.Game;
using Xunit;

namespace Game.Tests;

/// <summary>The original's chat tags: |c colour, |H link start, |h link end, || an escaped bar</summary>
public class ChatTagsTests
{
    [Theory]
    [InlineData("", 0, false)]
    [InlineData("olá, ação", 0, false)]
    [InlineData("a | b", 0, false)]
    [InlineData("|", 0, false)]
    [InlineData("||c", 0, false)] // an escaped bar, then a plain c
    [InlineData("|||c", 0, true)] // an escaped bar, then colour
    [InlineData("|cFFFF0000vermelho|r", 0, true)]
    [InlineData("|Hitem:10:0:0:0:0|h[Espada]|h", 1, false)]
    [InlineData("|cfff1e6c0|Hitem:10:0:0:0:0|h[Espada]|h|r", 1, true)]
    [InlineData("|Hitem:a:0:0:0:0:1:-5|h[a]|h e |Hitem:b:0:0:0:0|h[b]|h", 2, false)]
    [InlineData("||Hitem", 0, false)] // escaped: not a link
    // a link that is not one of an item, whole: -1
    [InlineData("fim|H", -1, false)]
    [InlineData("|Hitem:10|h[a]|h", -1, false)] // too few numbers
    [InlineData("|Hitem:10:0:0:0:0:1|h[a]|h", -1, false)] // a bonus without its value
    [InlineData("|Hitem:10:0:0:0:zz|h[a]|h", -1, false)]
    [InlineData("|Hweb:10:0:0:0:0|h[a]|h", -1, false)] // no other kind of link
    [InlineData("|Hitem:10:0:0:0:0", -1, false)] // the data is not closed
    [InlineData("|Hitem:10:0:0:0:0|h[a]", -1, false)] // the name is not closed
    [InlineData("|Hitem:10:0:0:0:0|h[a]|r|h", -1, false)] // a code inside the name
    [InlineData("|Hitem:10:0:0:0:0|h[a]|h |Hx", -1, false)] // one bad link spoils the line
    [InlineData("|Hitem:10:0:0:0:0|h[a]|h |H", -1, false)] // and so does a bare start at the end
    [InlineData("|Hitem:10:0:0:0:0|h[a]|h|H", -1, false)]
    public void Scan_CountsLinksAndColour(string text, int links, bool colored)
    {
        ChatTags.Scan(text).Should().Be((links, colored));
    }

    // far longer than the chat takes: every bar is looked at, none runs past the end
    [Theory]
    [InlineData("||", 0)]
    [InlineData("|Hitem:10:0:0:0:0|h[a]|h", 1000)]
    public void Scan_ALineFullOfTags(string tag, int links)
    {
        var line = string.Concat(Enumerable.Repeat(tag, 1000));

        ChatTags.Scan(line).Should().Be((links, false));
        ChatTags.Scan(line + "|").Should().Be((links, false));
        ChatTags.Scan(line + "|H").Should().Be((-1, false));
    }

    [Fact]
    public void Scan_ALineFullOfLinkStarts_IsRefused() => ChatTags.Scan(string.Concat(Enumerable.Repeat("|H", 1000))).Should().Be((-1, false));

    [Fact]
    public void Scan_WithoutTags_DoesNotAllocate()
    {
        const string text = "uma mensagem sem tags nenhumas, com acentos: ação";
        ChatTags.Scan(text);

        AllocationProbe.Bytes(() => ChatTags.Scan(text)).Should().Be(0);
    }
}

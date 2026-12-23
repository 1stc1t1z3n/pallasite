using AwesomeAssertions;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Quest;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game.Quest;
using Xunit;

namespace Game.Tests;

/// <summary>The page that ends a dialogue: the skin and the text of what the client gets</summary>
public class QuestDoneTests
{
    private sealed class Ending(IPlayerEntity player) : Quest(new QuestState(), player)
    {
        public override void Init()
        {
        }

        public void Silent() => Done(true);
        public void WithEnter() => Done();
        public void SilentAfterText(string text)
        {
            Text(text);
            Done(true);
        }
    }

    private static (Ending Quest, List<QuestScript> Sent) Make()
    {
        var player = Substitute.For<IPlayerEntity>();
        var sent = new List<QuestScript>();
        player.Connection.When(c => c.Send(Arg.Any<QuestScript>())).Do(c => sent.Add(c.Arg<QuestScript>()));
        return (new Ending(player), sent);
    }

    [Fact]
    public void ASilentDoneAlone_IsThePageDoneWithNoWindow()
    {
        var (quest, sent) = Make();

        quest.Silent();

        var page = sent.Should().ContainSingle().Subject;
        (page.Skin, page.Source).Should().Be(((byte)QuestSkin.NO_WINDOW, "[DONE]"));
    }

    [Fact]
    public void ADoneThatCarriesText_KeepsTheNormalWindow_AndOneWithTheEnterButtonAloneOpensNone()
    {
        var (quest, sent) = Make();

        quest.SilentAfterText("hello");
        quest.WithEnter();

        sent.Select(p => (p.Skin, p.Source)).Should().Equal(
            ((byte)QuestSkin.NORMAL, "hello[ENTER][DONE]"), ((byte)QuestSkin.NO_WINDOW, "[ENTER][DONE]"));
    }

    [Fact]
    public void TheSkinOfThePageThatEnds_DoesNotLeakIntoTheNextOne()
    {
        var (quest, sent) = Make();

        quest.Silent();
        quest.SilentAfterText("hello");

        sent.Select(p => p.Skin).Should().Equal((byte)QuestSkin.NO_WINDOW, (byte)QuestSkin.NORMAL);
    }
}

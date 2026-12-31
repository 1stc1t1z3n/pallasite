using AwesomeAssertions;
using Pallasite.API;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>The small rules of the emotions (docs/design/social/emotions.md)</summary>
public class EmoteRulesTests
{
    [Fact]
    public void TheListOfTheAskedOnes_DropsThoseWhoseWaitIsOver()
    {
        var until = new Dictionary<uint, TimeSpan> { [1] = TimeSpan.FromSeconds(10), [2] = TimeSpan.FromSeconds(40), [3] = TimeSpan.FromSeconds(20) };

        PlayerEntity.DropExpired(until, TimeSpan.FromSeconds(20));

        until.Keys.Should().Equal(2u);
    }

    [Fact]
    public void TheMask_IsAskedByTheListInUse()
    {
        var special = new SpecialItemsOptions();
        special.AsksEmotionMask.Should().BeFalse();

        special.Kinds = [new() { Name = "mask", Items = [1], Effect = "emotionmask" }];
        special.AsksEmotionMask.Should().BeTrue();

        special.Kinds = [];
        special.AsksEmotionMask.Should().BeFalse();
    }

    [Fact]
    public void NoEmotionText_NamesACommand()
    {
        var texts = typeof(Texts.Emotes).GetFields().Select(f => (Text)f.GetValue(null)!).ToList();

        texts.Should().NotBeEmpty();
        foreach (var text in texts)
        {
            (text.Format(Language.Pt) + text.Format(Language.En)).Should().NotContain("/");
        }
    }
}

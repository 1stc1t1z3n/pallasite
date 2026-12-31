using AwesomeAssertions;
using Pallasite.Core.Constants;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Xunit;

namespace Game.Tests;

/// <summary>BAL-04: the experience rules of a kill, by table</summary>
public class ExpRulesTests
{
    // percent by monster level minus player level, -15 or less to +15 or more: the study's table, -10 gives 50 %
    private static readonly int[] Study =
    [
        1, 5, 10, 20, 30, 50, 70, 80, 85, 90, 92, 94, 96, 98, 100, 100,
        105, 110, 115, 120, 125, 130, 135, 140, 145, 150, 155, 160, 165, 170, 180,
    ];

    [Fact]
    public void TheLevelTable_IsTheStudys_ForEveryDifference()
    {
        for (var diff = -20; diff <= 20; diff++)
        {
            ExperienceConstants.GetPercent(50, (uint)(50 + diff)).Should().Be(Study[Math.Clamp(diff, -15, 15) + 15], "difference {0}", diff);
        }
    }

    [Fact]
    public void TheExperienceTable_IsTheOneOfTheItemDrops() =>
        DeltaChances.OriginalNormal.Should().Equal(ExperienceConstants.Table);

    [Fact]
    public void TheFloatTable_FollowsIt()
    {
        ExperienceConstants.GetExperiencePercentageByLevelDifference(50, 40).Should().Be(0.50f);
        ExperienceConstants.GetExperiencePercentageByLevelDifference(50, 65).Should().Be(1.80f);
        ExperienceConstants.GetExperiencePercentageByLevelDifference(50, 50).Should().Be(1.00f);
    }

    [Theory]
    [InlineData(25, 300, 25)]     // under a tenth: untouched
    [InlineData(30, 300, 30)]     // exactly a tenth
    [InlineData(37, 300, 30)]     // over: cut
    [InlineData(1_000_000, 1_000_000_000, 1_000_000)]
    [InlineData(200_000_000, 1_000_000_000, 100_000_000)]
    [InlineData(5, 9, 0)]         // a tenth of 9 is 0 in integers
    [InlineData(0, 300, 0)]
    public void ACapOfATenthOfTheLevel_IsAppliedToTheShare(int exp, uint needed, int expected)
    {
        PartyExperience.Cap(exp, needed).Should().Be(expected);
    }

    [Fact]
    public void AtTheLastLevel_NothingIsCapped_ItGivesNothingAnyway() => PartyExperience.Cap(77, 0).Should().Be(77);

    [Theory]
    [InlineData(1, 0, 0)]
    [InlineData(1, 3, 3)]
    [InlineData(10, 2, 29)]
    [InlineData(89, 3, 267)]
    [InlineData(90, 0, 267)]
    [InlineData(90, 3, 270)]
    [InlineData(91, 0, 270)]     // the last level gave all; nothing new from 91
    [InlineData(91, 3, 270)]
    [InlineData(99, 2, 270)]
    public void StatusPoints_AreGivenOnlyUpToLevel90(int level, int quarters, uint total) =>
        StatusPointRules.Total(level, quarters).Should().Be(total);
}

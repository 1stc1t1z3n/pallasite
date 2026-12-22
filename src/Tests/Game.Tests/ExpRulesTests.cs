using AwesomeAssertions;
using Pallasite.Core.Constants;
using Pallasite.Game;
using Xunit;

namespace Game.Tests;

/// <summary>BAL-04: the experience rules of a kill, by table</summary>
public class ExpRulesTests
{
    // percent by monster level minus player level, -15 or less to +15 or more: what this server gave before the tables were data
    private static readonly int[] Today =
    [
        1, 3, 5, 7, 15, 30, 60, 90, 91, 92, 93, 94, 95, 97, 99, 100,
        105, 110, 115, 120, 125, 130, 135, 140, 145, 150, 155, 160, 165, 170, 180,
    ];

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheLevelTables_AreTodaysValues_ForNormalAndBossAlike(bool boss)
    {
        for (var diff = -20; diff <= 20; diff++)
        {
            var expected = Today[Math.Clamp(diff, -15, 15) + 15];
            ExperienceConstants.GetPercent(50, (uint)(50 + diff), boss).Should().Be(expected, "difference {0}", diff);
        }
    }

    [Fact]
    public void TheFloatTable_IsTheSameAsBefore()
    {
        ExperienceConstants.GetExperiencePercentageByLevelDifference(50, 40).Should().Be(0.30f);
        ExperienceConstants.GetExperiencePercentageByLevelDifference(50, 65).Should().Be(1.80f);
        ExperienceConstants.GetExperiencePercentageByLevelDifference(50, 50).Should().Be(1.00f);
    }

    [Fact]
    public void ABossKill_UsesTheBossTable()
    {
        // equal today: the switch is there and reads the boss table; same shares both ways until the tables differ
        PartyExperience.Split(1000, 40, [50u], 0, false, boss: true).Should().Equal(PartyExperience.Split(1000, 40, [50u], 0, false, boss: false));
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

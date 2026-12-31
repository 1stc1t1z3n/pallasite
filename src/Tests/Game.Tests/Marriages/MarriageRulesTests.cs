using AwesomeAssertions;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>CG-10, part M1: the rules of marriage as functions of data (docs/design/social/marriage.md). Both characters are read again at every last answer</summary>
public class MarriageRulesTests
{
    private static readonly DateTime Now = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);

    private static MarriageOptions Options(Action<MarriageOptions>? change = null)
    {
        var o = new MarriageOptions { EngagementRing = 70001, WeddingRing = 70002, Outfits = [11, 12] };
        change?.Invoke(o);
        return o;
    }

    private static Spouse Ok(uint id, int level = 30, byte kingdom = 1, bool female = false) =>
        new(id, level, kingdom, female, Here: true, Alive: true, Busy: false, Near: true, InPair: false, ChangingKingdom: false,
            HasEngagementRing: true, HasWeddingRing: true, WearsOutfit: true, Yang: 5_000_000);

    private static Marriage Row(double hoursAgo = 48) => Marriage.Engage(1, 2, Now.AddHours(-hoursAgo));

    // ---- engage

    [Fact]
    public void TwoGoodCharacters_MayEngage()
    {
        MarriageRules.Engage(Ok(1), Ok(2), Options(), false).Allowed.Should().BeTrue();
    }

    private static readonly (string Name, MarriageRefusal Reason, Func<Spouse, Spouse> Spoil)[] Spoilers =
    [
        ("not here", MarriageRefusal.NotHere, s => s with { Here = false }),
        ("dead", MarriageRefusal.Dead, s => s with { Alive = false }),
        ("busy", MarriageRefusal.Busy, s => s with { Busy = true }),
        ("far", MarriageRefusal.TooFar, s => s with { Near = false }),
        ("level 24", MarriageRefusal.Level, s => s with { Level = 24 }),
        ("in a pair", MarriageRefusal.AlreadyPaired, s => s with { InPair = true }),
        ("changing kingdom", MarriageRefusal.ChangingKingdom, s => s with { ChangingKingdom = true }),
        ("no ring", MarriageRefusal.NoRing, s => s with { HasEngagementRing = false }),
        ("no outfit", MarriageRefusal.NoOutfit, s => s with { WearsOutfit = false }),
    ];

    public static TheoryData<int, bool> EngageRefusals
    {
        get
        {
            var data = new TheoryData<int, bool>();
            for (var i = 0; i < Spoilers.Length; i++)
            {
                data.Add(i, false);
                data.Add(i, true);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(EngageRefusals))]
    public void EveryConditionOfEachOfTheTwo_RefusesAndSaysWhose(int which, bool partner)
    {
        var (_, reason, spoil) = Spoilers[which];
        var (asker, other) = (Ok(1), Ok(2));
        if (partner) other = spoil(other);
        else asker = spoil(asker);

        var verdict = MarriageRules.Engage(asker, other, Options(), false);

        verdict.Reason.Should().Be(reason);
        verdict.ThePartner.Should().Be(partner);
    }

    [Fact]
    public void TheLevelGap_TheKingdom_TheYang_AndTheOtherCouple_RefuseWithOutBlamingOne()
    {
        MarriageRules.Engage(Ok(1, 30), Ok(2, 46), Options(), false).Reason.Should().Be(MarriageRefusal.LevelGap);
        MarriageRules.Engage(Ok(1, 30), Ok(2, 45), Options(), false).Allowed.Should().BeTrue("15 apart is allowed");
        MarriageRules.Engage(Ok(1, kingdom: 1), Ok(2, kingdom: 2), Options(), false).Reason.Should().Be(MarriageRefusal.Kingdom);
        MarriageRules.Engage(Ok(1) with { Yang = 999_999 }, Ok(2), Options(), false).Reason.Should().Be(MarriageRefusal.NoYang);
        MarriageRules.Engage(Ok(1) with { Yang = 1_000_000 }, Ok(2) with { Yang = 0 }, Options(), false).Allowed.Should().BeTrue("only the one who asks pays");
        MarriageRules.Engage(Ok(1), Ok(2), Options(), true).Reason.Should().Be(MarriageRefusal.ServedAlready);
        MarriageRules.Engage(Ok(1), Ok(1), Options(), false).Reason.Should().Be(MarriageRefusal.SameCharacter);
    }

    [Fact]
    public void AnySex_IsOurChoice_AndTheOwnerTurnsTheOppositeSexRuleBackOn()
    {
        MarriageRules.Engage(Ok(1, female: true), Ok(2, female: true), Options(), false).Allowed.Should().BeTrue();
        MarriageRules.Engage(Ok(1), Ok(2), Options(), false).Allowed.Should().BeTrue();
        var opposite = Options(o => o.RequireOppositeSex = true);
        MarriageRules.Engage(Ok(1), Ok(2), opposite, false).Reason.Should().Be(MarriageRefusal.Sex);
        MarriageRules.Engage(Ok(1), Ok(2, female: true), opposite, false).Allowed.Should().BeTrue();
    }

    [Fact]
    public void WithNoRingsSet_OrSwitchedOff_TheOldLadyIsClosed_AndNoOutfitListAsksForNone()
    {
        MarriageRules.Engage(Ok(1), Ok(2), new MarriageOptions(), false).Reason.Should().Be(MarriageRefusal.Closed);
        MarriageRules.Engage(Ok(1), Ok(2), Options(o => o.Enabled = false), false).Reason.Should().Be(MarriageRefusal.Closed);
        MarriageRules.Engage(Ok(1) with { WearsOutfit = false }, Ok(2) with { WearsOutfit = false }, Options(o => o.Outfits = []), false).Allowed.Should().BeTrue();
    }

    // ---- marry

    [Fact]
    public void TheRow_MustStillBeThisPair_AndEngaged_ForTheWeddingToHappen()
    {
        var row = Row();
        MarriageRules.Marry(row, Ok(1), Ok(2)).Allowed.Should().BeTrue();
        MarriageRules.Marry(row, Ok(2), Ok(1)).Allowed.Should().BeTrue("either may be the one who asks");
        MarriageRules.Marry(row, Ok(1), Ok(3)).Reason.Should().Be(MarriageRefusal.NotPaired);
        row.State = MarriageState.Married;
        MarriageRules.Marry(row, Ok(1), Ok(2)).Reason.Should().Be(MarriageRefusal.NotPaired, "already married");
        row.State = MarriageState.Engaged;
        MarriageRules.Marry(row, Ok(1), Ok(2) with { Near = false }).Should().Be(new MarriageVerdict(MarriageRefusal.TooFar, true));
    }

    // ---- divorce

    [Fact]
    public void ADivorce_WaitsTwentyFourHoursFromTheEngagement()
    {
        MarriageRules.DivorceTogether(Row(23.9), Ok(1), Ok(2), Now, Options()).Reason.Should().Be(MarriageRefusal.TooSoon);
        MarriageRules.DivorceTogether(Row(24), Ok(1), Ok(2), Now, Options()).Allowed.Should().BeTrue();
        MarriageRules.DivorceAlone(Row(23.9), Ok(1), Now, Options()).Reason.Should().Be(MarriageRefusal.TooSoon);
        MarriageRules.DivorceAlone(Row(24), Ok(1), Now, Options()).Allowed.Should().BeTrue();
    }

    [Fact]
    public void DivorceTogether_ReadsBoth_EachNeedsHisRingAndHisHalfOfTheYang()
    {
        var o = Options();
        MarriageRules.DivorceTogether(Row(), Ok(1), Ok(2) with { HasWeddingRing = false }, Now, o).Allowed.Should().BeTrue("no ring is asked: a lost ring holds nobody");
        MarriageRules.DivorceTogether(Row(), Ok(1) with { Yang = 499_999 }, Ok(2), Now, o).Should().Be(new MarriageVerdict(MarriageRefusal.NoYang, false));
        MarriageRules.DivorceTogether(Row(), Ok(1), Ok(2) with { Yang = 499_999 }, Now, o).Should().Be(new MarriageVerdict(MarriageRefusal.NoYang, true));
        MarriageRules.DivorceTogether(Row(), Ok(1), Ok(2) with { Near = false }, Now, o).Should().Be(new MarriageVerdict(MarriageRefusal.TooFar, true));
        MarriageRules.DivorceTogether(Row(), Ok(1), Ok(3), Now, o).Reason.Should().Be(MarriageRefusal.NotPaired);
    }

    [Fact]
    public void DivorceAlone_LooksOnlyAtTheOneWhoAsks_AndPaysTheWholeFee()
    {
        var o = Options();
        MarriageRules.DivorceAlone(Row(), Ok(1) with { Yang = 999_999 }, Now, o).Reason.Should().Be(MarriageRefusal.NoYang);
        MarriageRules.DivorceAlone(Row(), Ok(1) with { HasWeddingRing = false }, Now, o).Allowed.Should().BeTrue();

        // for a married pair the day counts from the wedding, not from the engagement
        var married = Row(1000);
        (married.State, married.MarriedAt) = (MarriageState.Married, Now.AddHours(-23.9));
        MarriageRules.DivorceAlone(married, Ok(1), Now, o).Reason.Should().Be(MarriageRefusal.TooSoon);
        married.MarriedAt = Now.AddHours(-24);
        MarriageRules.DivorceAlone(married, Ok(1), Now, o).Allowed.Should().BeTrue();
        MarriageRules.DivorceAlone(Row(), Ok(9), Now, o).Reason.Should().Be(MarriageRefusal.NotPaired, "a stranger cannot end the pair");
        MarriageRules.DivorceAlone(Row(), Ok(2) with { Yang = 1_000_000 }, Now, o).Allowed.Should().BeTrue("either of the two");
    }

    // ---- love points

    [Theory]
    [InlineData(0, 0, false, 50)]
    [InlineData(10, 0, false, 60)]
    [InlineData(30, 0, false, 80)]
    [InlineData(60, 0, false, 80)] // 30 is the most the days give
    [InlineData(0, 3_999_999, false, 53)]
    [InlineData(0, 30_000_000, false, 80)]
    [InlineData(0, 40_000_000, false, 80)] // 30 is the most the fighting gives without the feather
    [InlineData(20, 30_000_000, false, 100)]
    [InlineData(19, 30_000_000, false, 99)]
    [InlineData(30, 30_000_000, false, 100)] // never above 100
    [InlineData(5, 0, true, 60)]
    [InlineData(20, 0, true, 90)]
    [InlineData(30, 0, true, 90)] // 40 is the most with the feather
    [InlineData(5, 40_000_000, true, 100)]
    [InlineData(4, 40_000_000, true, 98)]
    [InlineData(0, 40_000_000, true, 90)]
    public void LovePoints_AreFiftyPlusTheDaysPlusTheFighting_EachCut_AndNeverOverAHundred(int days, long units, bool feather, int expected)
    {
        MarriageRules.LovePoints(Now.AddDays(-days).AddHours(-3), units, Now, feather).Should().Be(expected);
    }

    [Fact]
    public void WhenTheFeatherEnds_TheNumberMayFall_AndAClockThatWentBackGivesNoDays()
    {
        var engaged = Now.AddDays(-30);
        MarriageRules.LovePoints(engaged, 5_000_000, Now, true).Should().Be(50 + 40 + 5);
        MarriageRules.LovePoints(engaged, 5_000_000, Now, false).Should().Be(50 + 30 + 5, "30 days count 1 a day and cap at 30");
        MarriageRules.LovePoints(engaged, 40_000_000, Now, true).Should().Be(100);
        MarriageRules.LovePoints(engaged, 40_000_000, Now, false).Should().Be(100);
        MarriageRules.LovePoints(Now.AddDays(5), 0, Now, false).Should().Be(50, "an engagement in the future gives no days");
        MarriageRules.LovePoints(engaged, -5, Now, false).Should().Be(80, "a bad number of units is cut to 0");
    }

    [Theory]
    [InlineData(0, 0, 100, false, 0)]
    [InlineData(0, 3_750_000, 50, false, 1_000_000)] // 2000 x 3,750,000 / 2500 / 3 = 1,000,000: level 50, one point
    [InlineData(0, 3_750_000, 50, true, 2_000_000)] // the feather: twice as fast
    [InlineData(500, -1, 50, false, 500)]
    [InlineData(500, 10, 0, false, 500)]
    public void TheFightingUnits_AreTwoThousandTimesTheExperienceOverTheLevelSquaredOverThree(long current, long experience, int level, bool feather, long expected)
    {
        MarriageRules.AddFightUnits(current, experience, level, feather).Should().Be(expected);
    }

    [Fact]
    public void TheFightingUnits_CannotOverflow_WhateverTheExperience_AndStayInsideTheCap()
    {
        MarriageRules.AddFightUnits(0, long.MaxValue, 1, true).Should().Be(Marriage.MaxFightUnits);
        MarriageRules.AddFightUnits(Marriage.MaxFightUnits, long.MaxValue, 1, true).Should().Be(Marriage.MaxFightUnits);
        MarriageRules.AddFightUnits(long.MaxValue, 1, 1, false).Should().Be(Marriage.MaxFightUnits, "a bad stored value is cut first");
        MarriageRules.AddFightUnits(long.MinValue, 0, 1, false).Should().Be(0);
        MarriageRules.AddFightUnits(39_999_999, 3, 1, false).Should().Be(Marriage.MaxFightUnits);
        MarriageRules.AddFightUnits(0, 2_500, 1, false, factor: 5_000).Should().Be(500_000, "half a point of the factor's experience");
    }

    // one day's gain of a level 50: 3,750,000 experience is 1,000,000 units
    [Theory]
    [InlineData(0, 100, 0, 101, 10, 1_000_000, 101, 1_000_000)] // a new day starts the count
    [InlineData(5_000_000, 101, 9_500_000, 101, 10, 5_500_000, 101, 10_000_000)] // cut at the limit of the day
    [InlineData(5_000_000, 101, 10_000_000, 101, 10, 5_000_000, 101, 10_000_000)] // the day is full
    [InlineData(5_000_000, 101, 20_000_000, 101, 10, 5_000_000, 101, 20_000_000)] // a limit that was lowered takes nothing back
    [InlineData(5_000_000, 101, 10_000_000, 100, 10, 5_000_000, 101, 10_000_000)] // a clock that went back gives no new day
    [InlineData(5_000_000, 101, 10_000_000, 101, 0, 6_000_000, 101, 11_000_000)] // 0: no limit
    public void TheFighting_IsCutAtTheDailyLimit(long units, int day, long dayUnits, int today, int limit, long expected, int expectedDay, long expectedDayUnits)
    {
        MarriageRules.Fight(units, day, dayUnits, 3_750_000, 50, false, today, limit).Should().Be((expected, expectedDay, expectedDayUnits));
    }

    [Fact]
    public void TheNumbersOfTheLovePoints_AreOptions()
    {
        var options = new MarriageOptions { LovePointsPerDay = 3, LoveCap = 12, LoveFeatherCap = 20 };
        MarriageRules.LovePoints(Now.AddDays(-2), 5_000_000, Now, false, options).Should().Be(50 + 6 + 5);
        MarriageRules.LovePoints(Now.AddDays(-9), 40_000_000, Now, false, options).Should().Be(50 + 12 + 12);
        MarriageRules.LovePoints(Now.AddDays(-9), 40_000_000, Now, true, options).Should().Be(50 + 20 + 20);
    }

    [Theory]
    [InlineData(50, 0)]
    [InlineData(64, 0)]
    [InlineData(65, 1)]
    [InlineData(79, 1)]
    [InlineData(80, 2)]
    [InlineData(99, 2)]
    [InlineData(100, 3)]
    public void TheStepsOfTheItems_AreFiftyToSixtyFour_SixtyFiveToSeventyNine_EightyToNinetyNine_AndAHundred(int points, int step)
    {
        MarriageRules.Step(points).Should().Be(step);
    }

    [Fact]
    public void ARow_IsAlwaysInOrder_AndKnowsItsPartner()
    {
        var row = Marriage.Engage(9, 4, Now);
        (row.LowPlayerId, row.HighPlayerId, row.State).Should().Be((4u, 9u, MarriageState.Engaged));
        row.PartnerOf(4).Should().Be(9u);
        row.PartnerOf(9).Should().Be(4u);
        var self = () => Marriage.Engage(4, 4, Now);
        self.Should().Throw<ArgumentException>();
    }
}

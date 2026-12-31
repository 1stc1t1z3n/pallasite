using AwesomeAssertions;
using Pallasite.API.Features;
using Pallasite.Features.Arena;

namespace Game.Tests;

/// <summary>AR-07: the formula, the ranks and what a result does to the table (docs/design/combat/arenas.md, section 5). Numbers are invented</summary>
public class ArenaPointsTests
{
    // Wednesday 23 December 2026, 21:30 in Lisbon (winter: UTC)
    private static readonly DateTimeOffset Evening = new(2026, 12, 23, 21, 30, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(1000, 1000, 1.0, 1.0, 16)]
    [InlineData(1200, 1000, 1.0, 1.0, 8)] // the higher wins
    [InlineData(1000, 1200, 1.0, 1.0, 24)] // the lower wins
    [InlineData(1400, 1000, 1.0, 1.0, 3)]
    [InlineData(1000, 1400, 1.0, 1.0, 29)]
    [InlineData(1000, 1000, 0.5, 1.0, 0)] // a draw between equals
    [InlineData(1200, 1000, 0.5, 1.0, -8)] // the higher loses points in a draw
    [InlineData(1000, 1400, 0.5, 1.0, 13)]
    [InlineData(1000, 1000, 1.0, 0.5, 8)] // the second time on a day
    [InlineData(1000, 1000, 1.0, 0.0, 0)] // the third
    public void TheChange_IsTheFormulaOfChess_WithKOf32(int own, int other, double score, double share, int expected) =>
        ArenaRating.Change(own, other, score, share).Should().Be(expected);

    [Theory]
    [InlineData(0, 1.0)]
    [InlineData(1, 0.5)]
    [InlineData(2, 0.0)]
    [InlineData(7, 0.0)]
    public void TheSameOpponents_CountInFullThenHalfThenNothing(int earlier, double share) => ArenaRating.Share(earlier).Should().Be(share);

    [Theory]
    [InlineData(2000, 9, 0, "Por provar")] // under ten matches
    [InlineData(500, 10, 1, "Recruta")]
    [InlineData(999, 10, 1, "Recruta")]
    [InlineData(1000, 10, 2, "Soldado")]
    [InlineData(1149, 10, 2, "Soldado")]
    [InlineData(1150, 10, 3, "Veterano")]
    [InlineData(1300, 10, 4, "Capitão")]
    [InlineData(1450, 10, 5, "Campeão")]
    [InlineData(1599, 10, 5, "Campeão")]
    [InlineData(1600, 10, 6, "Lenda")]
    public void TheRank_IsDecidedByThePointsOnceTheMatchesAreEnough(int points, int matches, int number, string name)
    {
        var season = new ArenaOptions().Season;
        season.RankOf(points, matches).Should().Be(number);
        season.RankName(number, Pallasite.API.Language.Pt).Should().Be(name);
    }

    [Fact]
    public void TheRanksInTheEnglishOfTheTable_AreTheDesigns()
    {
        var season = new ArenaOptions().Season;
        Enumerable.Range(0, 7).Select(n => season.RankName(n, Pallasite.API.Language.En))
            .Should().Equal("Unproven", "Recruit", "Soldier", "Veteran", "Captain", "Champion", "Legend");
    }

    private static ArenaSide Side(int points, int range, params (uint Id, Guid Account)[] who) =>
        new([.. who.Select(w => w.Id)], [.. who.Select(w => w.Account)], points, range);

    private static readonly Guid Ana = Guid.CreateVersion7(), Bruno = Guid.CreateVersion7(), Carla = Guid.CreateVersion7(), Dino = Guid.CreateVersion7();

    private static ArenaMatchInfo OneAgainstOne(int a = 1000, int b = 1000, bool noPoints = false) =>
        new(1, noPoints, Side(a, 0, (1, Ana)), Side(b, 0, (2, Bruno)));

    private static MatchEnded Ended(int number, int winner, bool fought = true, bool aborted = false, params uint[] left) =>
        new(number, [[1], [2]], winner, fought ? 2 : 0, winner == 0 ? [2, 0] : [0, 2], left, aborted, fought);

    private static ArenaLedger Ledger(bool open = true, Action<ArenaOptions>? tweak = null)
    {
        var options = new ArenaOptions { Season = { Open = open } };
        tweak?.Invoke(options);
        return new ArenaLedger(options, TimeZoneInfo.Utc);
    }

    [Fact]
    public void AWin_MovesTheWinnerUpAndTheLoserDown_AndKeepsWinsLossesAndMatches()
    {
        var plan = Ledger().Plan(Ended(1, 0), OneAgainstOne(), Evening);

        plan.Changes.Should().BeEquivalentTo(new[]
        {
            new ScoreChange("points-50-1", 1, 16, 1000), new ScoreChange("matches-50-1", 1, 1), new ScoreChange("wins-50-1", 1, 1),
            new ScoreChange("streak-50-1", 1, 1), ScoreChange.RaiseTo("best-50-1", 1, "streak-50-1"),
            new ScoreChange("points-50-1", 2, -16, 1000), new ScoreChange("matches-50-1", 2, 1), new ScoreChange("losses-50-1", 2, 1),
            ScoreChange.SetTo("streak-50-1", 2, 0), ScoreChange.RaiseTo("best-50-1", 2, "streak-50-1"),
        });
        plan.Entries.Should().BeEquivalentTo(new[] { new ScoreEntry("last-50-1", 1, 2, 16, 0), new ScoreEntry("last-50-1", 2, 1, -16, 1) });
        plan.Waits.Should().BeEmpty();
    }

    [Fact]
    public void ADraw_MovesByTheFormulaWithHalfAWin_AndHasNoWinner()
    {
        var plan = Ledger().Plan(Ended(1, -1), OneAgainstOne(1200, 1000), Evening);

        plan.Changes.Should().Contain(new ScoreChange("points-50-1", 1, -8, 1000)).And.Contain(new ScoreChange("points-50-1", 2, 8, 1000));
        plan.Changes.Should().NotContain(c => c.List.StartsWith("wins", StringComparison.Ordinal) || c.List.StartsWith("losses", StringComparison.Ordinal));
        plan.Changes.Should().Contain(ScoreChange.SetTo("streak-50-1", 1, 0)).And.Contain(ScoreChange.SetTo("streak-50-1", 2, 0), "a draw ends a streak");
        plan.Entries.Should().BeEquivalentTo(new[] { new ScoreEntry("last-50-1", 1, 2, -8, 2), new ScoreEntry("last-50-1", 2, 1, 8, 2) });
    }

    [Fact]
    public void APair_BothMoveTheSame_ByTheAverageOfThePoints_InTheListOfTwo()
    {
        var info = new ArenaMatchInfo(2, false, Side(1100, 1, (1, Ana), (3, Carla)), Side(1000, 1, (2, Bruno), (4, Dino)));
        var plan = Ledger().Plan(new MatchEnded(1, [[1, 3], [2, 4]], 0, 2, [2, 0], [], false, true), info, Evening);

        var expected = ArenaRating.Change(1100, 1000, 1);
        plan.Changes.Where(c => c.List == "points-75-2").Select(c => (c.PlayerId, c.Add)).Should().BeEquivalentTo(
            new (uint, int)[] { (1, expected), (3, expected), (2, -expected), (4, -expected) });
    }

    [Fact]
    public void WhileTheSeasonIsClosed_TheMatchesCountForTheRecordWithNoPoints_AndALeaveIsNotCounted()
    {
        var ledger = Ledger(open: false);
        var plan = ledger.Plan(Ended(1, 0), OneAgainstOne(), Evening);
        plan.Changes.Should().NotContain(c => c.List.StartsWith("points", StringComparison.Ordinal), "the points are off");
        plan.Changes.Should().Contain(new ScoreChange("matches-50-1", 1, 1)).And.Contain(new ScoreChange("wins-50-1", 1, 1))
            .And.Contain(new ScoreChange("losses-50-1", 2, 1)).And.Contain(new ScoreChange("streak-50-1", 1, 1))
            .And.Contain(ScoreChange.RaiseTo("best-50-1", 1, "streak-50-1")).And.Contain(ScoreChange.SetTo("streak-50-1", 2, 0));
        plan.Entries.Should().BeEquivalentTo(new[] { new ScoreEntry("last-50-1", 1, 2, 0, 0), new ScoreEntry("last-50-1", 2, 1, 0, 1) });
        ledger.Plan(Ended(2, 0, fought: false, left: 1), OneAgainstOne(), Evening).Should().Be(ArenaPlan.Nothing, "no waits while the season is closed");
    }

    [Fact]
    public void AnAbortedMatch_CountsForNothing_AndAResultReportedTwice_CountsOnce()
    {
        var ledger = Ledger();
        ledger.Plan(Ended(1, 0, aborted: true), OneAgainstOne(), Evening).Should().Be(ArenaPlan.Nothing);
        ledger.Plan(Ended(2, 0), OneAgainstOne(), Evening).Changes.Should().NotBeEmpty();
        ledger.Plan(Ended(2, 0), OneAgainstOne(), Evening).Changes.Should().BeEmpty("the same number again");
    }

    [Fact]
    public void AMatchBetweenTwoRankings_MovesNoPoints_CountsForNoRecordAndNoStreak_AndIsInTheLastMatchesOfBothEachInItsOwnRanking()
    {
        var info = new ArenaMatchInfo(1, true, Side(1000, 0, (1, Ana)), Side(1000, 1, (2, Bruno))); // a lower and an upper player
        var plan = Ledger().Plan(Ended(1, 0), info, Evening);
        plan.Changes.Should().BeEmpty();
        plan.Entries.Should().BeEquivalentTo(new[] { new ScoreEntry("last-50-1", 1, 2, 0, 0), new ScoreEntry("last-75-1", 2, 1, 0, 1) });
    }

    [Fact]
    public void EachSideWritesToItsOwnRankingList()
    {
        var info = new ArenaMatchInfo(1, false, Side(1000, 0, (1, Ana)), Side(1000, 1, (2, Bruno)));
        var plan = Ledger().Plan(Ended(1, 0), info, Evening);
        plan.Changes.Where(c => c.PlayerId == 1).Should().OnlyContain(c => c.List.EndsWith("-50-1", StringComparison.Ordinal));
        plan.Changes.Where(c => c.PlayerId == 2).Should().OnlyContain(c => c.List.EndsWith("-75-1", StringComparison.Ordinal));
    }

    [Fact]
    public void TheStreakCountsAtTheFirstMeetingOfTheDay_TheSecondGivesHalfThePointsAndTheLastMatch_AndALossEndsItAtAny()
    {
        var ledger = Ledger();
        var second = (Plan: ledger.Plan(Ended(1, 0), OneAgainstOne(), Evening), Again: ledger.Plan(Ended(2, 0), OneAgainstOne(), Evening));
        second.Plan.Changes.Should().Contain(new ScoreChange("streak-50-1", 1, 1));
        second.Again.Changes.Should().Contain(new ScoreChange("points-50-1", 1, 8, 1000), "half the points");
        second.Again.Changes.Should().Contain(new ScoreChange("wins-50-1", 1, 1)).And.Contain(new ScoreChange("matches-50-1", 1, 1));
        second.Again.Changes.Should().NotContain(c => c.PlayerId == 1 && (c.List.StartsWith("streak", StringComparison.Ordinal) && c.Op == ScoreOp.Add || c.List.StartsWith("best", StringComparison.Ordinal)),
            "a win at the second meeting leaves the streak and the best as they are");
        second.Again.Changes.Should().Contain(ScoreChange.SetTo("streak-50-1", 2, 0), "the loser's streak ends");
        second.Again.Entries.Should().Contain(new ScoreEntry("last-50-1", 1, 2, 8, 0));

        var loss = ledger.Plan(Ended(3, 1), OneAgainstOne(), Evening); // the third meeting counts for nothing at all
        loss.Should().Be(ArenaPlan.Nothing);
        var other = Ledger();
        other.Plan(Ended(1, 0), OneAgainstOne(), Evening);
        other.Plan(Ended(2, 1), OneAgainstOne(), Evening).Changes.Should().Contain(ScoreChange.SetTo("streak-50-1", 1, 0), "a loss at the second meeting ends the streak");
    }

    [Fact]
    public void AMatchThatEndsBeforeTheFirstRound_MovesNothing_TheOneWhoLeftWaits_TheOtherIsPutBackAtTheHead()
    {
        var plan = Ledger().Plan(Ended(1, 1, fought: false, left: 1), OneAgainstOne(), Evening);

        plan.Changes.Should().BeEmpty();
        plan.Waits.Should().Equal([(Ana, 1u, 5)]);
        plan.Requeue.Should().ContainSingle().Which.Ids.Should().Equal(2u);
    }

    [Fact]
    public void WhoLeavesAgainOnTheSameEvening_WaitsLonger_AndTheNextDayStartsOver()
    {
        var ledger = Ledger();
        ledger.Plan(Ended(1, 1, fought: false, left: 1), OneAgainstOne(), Evening).Waits.Single().Minutes.Should().Be(5);
        ledger.Plan(Ended(2, 1, fought: false, left: 1), OneAgainstOne(), Evening).Waits.Single().Minutes.Should().Be(10);
        ledger.Plan(Ended(3, 1, fought: false, left: 1), OneAgainstOne(), Evening).Waits.Single().Minutes.Should().Be(15);
        ledger.Plan(Ended(4, 1, fought: false, left: 1), OneAgainstOne(), Evening.AddDays(1)).Waits.Single().Minutes.Should().Be(5);
    }

    [Fact]
    public void TheSameOpponents_CountInFull_ThenHalf_ThenNothing_AndTheDayChangesAtSixNotAtMidnight()
    {
        var ledger = Ledger();
        int Moved(int number, DateTimeOffset at) => ledger.Plan(Ended(number, 0), OneAgainstOne(), at).Changes
            .Where(c => c.List == "points-50-1" && c.PlayerId == 1).Select(c => c.Add).DefaultIfEmpty(0).Single();

        Moved(1, Evening).Should().Be(16);
        Moved(2, Evening.AddMinutes(10)).Should().Be(8);
        Moved(3, Evening.AddMinutes(20)).Should().Be(0);
        Moved(4, new DateTimeOffset(2026, 12, 24, 0, 30, 0, TimeSpan.Zero)).Should().Be(0, "after midnight it is the same day");
        Moved(5, new DateTimeOffset(2026, 12, 24, 5, 59, 0, TimeSpan.Zero)).Should().Be(0);
        Moved(6, new DateTimeOffset(2026, 12, 24, 6, 1, 0, TimeSpan.Zero)).Should().Be(16, "a new day");
    }

    [Fact]
    public void AMatchThatCountsHalf_GivesHalfThePoints_ButAWholeWin()
    {
        var ledger = Ledger();
        ledger.Plan(Ended(1, 0), OneAgainstOne(), Evening);
        var second = ledger.Plan(Ended(2, 0), OneAgainstOne(), Evening.AddMinutes(5)).Changes;

        second.Should().Contain(new ScoreChange("points-50-1", 1, 8, 1000)).And.Contain(new ScoreChange("points-50-1", 2, -8, 1000));
        second.Should().Contain(new ScoreChange("wins-50-1", 1, 1)).And.Contain(new ScoreChange("losses-50-1", 2, 1)).And.Contain(new ScoreChange("matches-50-1", 1, 1));
    }

    [Fact]
    public void WhenTheDayChanges_TheCountsAndTheLeavesOfTheDaysBeforeAreForgotten()
    {
        var ledger = Ledger();
        ledger.Plan(Ended(1, 0), OneAgainstOne(), Evening);
        ledger.Plan(Ended(2, 1, fought: false, left: 1), OneAgainstOne(), Evening);
        ledger.Remembered.Should().Be(2);

        ledger.Plan(Ended(3, 0), OneAgainstOne(), Evening.AddDays(1));
        ledger.Remembered.Should().Be(1, "only the new day's count is left");
    }

    [Fact]
    public void InAPair_TheLimitIsPerOpponentAccount_SoChangingThePartnerDoesNotHelp()
    {
        var ledger = Ledger();
        var first = new ArenaMatchInfo(2, false, Side(1000, 1, (1, Ana), (3, Carla)), Side(1000, 1, (2, Bruno), (4, Dino)));
        var swapped = new ArenaMatchInfo(2, false, Side(1000, 1, (1, Ana), (5, Guid.CreateVersion7())), Side(1000, 1, (2, Bruno), (6, Guid.CreateVersion7())));
        var ended = new MatchEnded(1, [[1, 3], [2, 4]], 0, 2, [2, 0], [], false, true);

        ledger.Plan(ended, first, Evening).Changes.Single(c => c.List == "points-75-2" && c.PlayerId == 1).Add.Should().Be(16);
        ledger.Plan(ended with { Number = 2 }, swapped, Evening).Changes.Single(c => c.List == "points-75-2" && c.PlayerId == 1).Add
            .Should().Be(8, "Ana and Bruno met already today, whoever their partners are");
    }
}

using AwesomeAssertions;
using Pallasite.Game.GuildWars;

namespace Game.Tests;

/// <summary>The arithmetic of a guild war (docs/design/guilds/guild-wars.md): who wins, and what the ladder does</summary>
public class LadderRulesTests
{
    [Theory]
    [InlineData(10, 5, 1)]
    [InlineData(5, 10, -1)]
    [InlineData(0, 0, 0)]
    [InlineData(7, 7, 0)]
    public void Result_IsTheSignOfTheDifference(int first, int second, int expected) =>
        LadderRules.Outcome(first, second).Should().Be(expected);

    [Theory]
    [InlineData(1000, false, 50, 70)] // 5 % to the winner, 7 % off the loser
    [InlineData(1000, true, 25, 70)] // the same pair within 12 hours: half the gain, the same loss
    [InlineData(999, false, 49, 69)] // rounded down
    [InlineData(19, false, 0, 1)]
    [InlineData(10, false, 0, 0)]
    [InlineData(0, false, 0, 0)]
    [InlineData(-50, false, 0, 0)] // never negative
    [InlineData(1_000_000, false, 50_000, 70_000)]
    [InlineData(int.MaxValue, false, 107_374_182, 150_323_855)] // no overflow
    public void Points_FromTheLosersLadder(int loser, bool repeated, int gain, int loss) =>
        LadderRules.Points(loser, repeated).Should().Be((gain, loss));

    [Theory]
    [InlineData(1000, 70, 930)]
    [InlineData(50, 70, 0)]
    public void Lose_NeverGoesBelowZero(int points, int loss, int expected) =>
        LadderRules.Lose(points, loss).Should().Be(expected);

    [Theory]
    [InlineData(30, 0, 30)] // the first kill of a player in a while: the victim's level
    [InlineData(30, 1, 15)] // the second inside the window: half
    [InlineData(31, 1, 15)] // rounded down
    [InlineData(30, 2, 0)] // from the third on: nothing
    [InlineData(30, 50, 0)]
    [InlineData(1, 1, 0)]
    [InlineData(0, 0, 0)]
    public void KillPoints_FallWithTheKillsOfTheSameVictim(int level, int recent, int expected) =>
        LadderRules.KillPoints(level, recent).Should().Be(expected);

    [Theory]
    [InlineData(0, 5, false)]
    [InlineData(4, 5, false)]
    [InlineData(5, 5, true)]
    [InlineData(60, 5, true)]
    [InlineData(0, 0, true)] // a minimum of 0 never holds the ladder
    public void Moves_OnlyWhenTheWinnerMadeTheMinimumOfKills(int winnerKills, int minimum, bool expected) =>
        LadderRules.Moves(winnerKills, minimum).Should().Be(expected);
}

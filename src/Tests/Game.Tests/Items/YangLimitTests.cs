using AwesomeAssertions;
using Pallasite.Game;

namespace Game.Tests;

/// <summary>The one rule of the yang a character may hold (YangLimit), at its edges</summary>
public class YangLimitTests
{
    [Theory]
    [InlineData(0L, 1_999_999_999L, false)]
    [InlineData(0L, 2_000_000_000L, true)]
    [InlineData(1_999_999_999L, 2_000_000_000L, true)]
    [InlineData(2_000_000_000L, 2_000_000_000L, false)] // at the limit, receiving nothing
    [InlineData(2_500_000_000L, 2_500_000_000L, false)] // above it, receiving nothing
    [InlineData(2_500_000_000L, 2_400_000_000L, false)] // above it and giving: never refused
    [InlineData(2_500_000_000L, 2_500_000_001L, true)]
    [InlineData(100L, 50L, false)]
    public void Refuses_WhenTheEndIsAtTheLimitOrMore_AndItIsAGain(long current, long final, bool refused) =>
        YangLimit.Refuses(current, final).Should().Be(refused);

    [Theory]
    [InlineData(0L, 0L, false)]
    [InlineData(2_000_000_000L, 0L, false)]
    [InlineData(1_999_999_999L, 0L, false)]
    [InlineData(1_999_999_999L, 1L, true)]
    [InlineData(1_000_000_000L, 999_999_999L, false)]
    [InlineData(1_000_000_000L, 1_000_000_000L, true)]
    public void RefusesAdding_IsTheSameRuleForAnAmount(long current, long add, bool refused) =>
        YangLimit.RefusesAdding(current, add).Should().Be(refused);

    [Theory]
    [InlineData(-5L, 0u)]
    [InlineData(1_999_999_999L, 1_999_999_999u)]
    [InlineData(2_000_000_000L, 1_999_999_999u)]
    [InlineData(5_000_000_000L, 1_999_999_999u)]
    public void CutAmount_IsWhatACharacterCanHold(long amount, uint expected) =>
        YangLimit.CutAmount(amount).Should().Be(expected);
}

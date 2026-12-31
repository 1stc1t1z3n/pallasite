using AwesomeAssertions;
using Pallasite.Game.Lands;
using Xunit;

namespace Game.Tests;

// the fees of a guild's smith (docs/design/guilds/guild-land.md): worked out in more than the 32 bits they are kept in
public class GuildSmithTests
{
    [Theory]
    [InlineData(10_000, true, false, 9_000)]
    [InlineData(10_000, false, false, 10_000)]
    [InlineData(10_000, false, true, 30_000)]
    [InlineData(uint.MaxValue, false, true, int.MaxValue)]
    public void TheFee_IsAShareOfTheTowns(uint town, bool member, bool abroad, uint expected) =>
        GuildSmith.Fee(town, member, abroad).Should().Be(expected);

    [Theory]
    [InlineData(9, 0)]
    [InlineData(10, 1)]
    [InlineData(int.MaxValue, 214_748_364)]
    public void TheShare_IsATenthOfAStrangersFee_AlsoOfTheLargest(uint fee, long expected) =>
        GuildSmith.ShareOf(fee).Should().Be(expected);
}

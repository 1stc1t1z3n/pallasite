using AwesomeAssertions;
using Pallasite.API.Game.Types;
using Pallasite.Game.KingdomWar;
using Xunit;

namespace Game.Tests;

public sealed class KingdomWarScoreTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(29, 1)]
    [InlineData(30, 1)]
    [InlineData(39, 1)]
    [InlineData(40, 2)]
    [InlineData(49, 2)]
    [InlineData(50, 3)]
    [InlineData(99, 3)]
    public void AVictimCountsByHisLevel(int level, int points) => KingdomWarScore.Of(new KingdomWarPoints(), level).Should().Be(points);

    [Fact]
    public void AVictimCountsAtLeastOne_WhateverTheTableSays() => KingdomWarScore.Of(new KingdomWarPoints { From50 = 0 }, 60).Should().Be(1);

    [Theory]
    [InlineData(1, 0L, 5, 2, 0L, 5, true)] // fewer points
    [InlineData(2, 9L, 5, 2, 3L, 5, true)] // the same, reached later
    [InlineData(2, 3L, 5, 2, 9L, 5, false)]
    [InlineData(0, 0L, 1, 0, 0L, 5, true)] // nobody scored: the fewer fighters left
    public void Behind(int points, long at, int standing, int other, long otherAt, int otherStanding, bool behind) =>
        KingdomWarScore.Behind((EEmpire.SHINSOO, points, at, standing), (EEmpire.CHUNJO, other, otherAt, otherStanding)).Should().Be(behind);

    [Fact]
    public void Behind_AtLast_TheLaterInTheOrderOfTheKingdoms() =>
        KingdomWarScore.Behind((EEmpire.JINNO, 0, 0, 1), (EEmpire.SHINSOO, 0, 0, 1)).Should().BeTrue();
}

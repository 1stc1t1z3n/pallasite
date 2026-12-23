using AwesomeAssertions;
using Pallasite.Game.Quest;
using Xunit;

namespace Game.Tests;

public class MonsterKindsTests
{
    [Theory]
    [InlineData(171u, 101u)]
    [InlineData(172u, 102u)]
    [InlineData(173u, 103u)]
    [InlineData(174u, 104u)]
    [InlineData(175u, 105u)]
    [InlineData(176u, 106u)]
    [InlineData(177u, 107u)]
    [InlineData(179u, 109u)]
    public void TheSecondKind_IsTheFirst(uint second, uint first) => MonsterKinds.Of(second).Should().Be(first);

    [Theory]
    [InlineData(101u)]
    [InlineData(108u)]
    [InlineData(178u)]
    [InlineData(20016u)]
    public void AnythingElse_IsItself(uint id) => MonsterKinds.Of(id).Should().Be(id);
}

using AwesomeAssertions;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>Berserk and Fear (docs/design/berserk-fear.md). The Fear percents are the public page's: https://en-wiki.metin2.gameforge.com/index.php/Fear</summary>
public class StanceRulesTests
{
    [Theory]
    [InlineData(20, 15)] // M1
    [InlineData(30, 24)] // G1
    [InlineData(40, 37)] // P
    [InlineData(0, 0)]
    public void FearBySkillLevel(int level, int percent) => PlayerEntity.FearPercentAt(30, level).Should().Be(percent);

    [Theory]
    [InlineData(100, 0, 0, 100)]
    [InlineData(100, 20, 0, 120)]
    [InlineData(100, 0, 37, 63)]
    [InlineData(100, 20, 37, 75)]
    [InlineData(0, 20, 37, 0)]
    [InlineData(int.MaxValue, 20, 0, int.MaxValue)]
    public void DamageOfAHit(int damage, int berserk, int fear, int expected) => Entity.StanceDamage(damage, berserk, fear).Should().Be(expected);
}

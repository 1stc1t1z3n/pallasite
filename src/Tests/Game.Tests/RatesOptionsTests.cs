using AwesomeAssertions;
using Pallasite.Game.Extensions;
using Xunit;

namespace Game.Tests;

/// <summary>BAL-01: the experience rate by level range</summary>
public class RatesOptionsTests
{
    /// <summary>The launch profile: x2.5 from 1 to 69, x2 from 70 to 98, x1 from 99</summary>
    private static RatesOptions Launch() => new()
    {
        Exp = [new ExpRateBand { From = 1, Rate = 250 }, new ExpRateBand { From = 70, Rate = 200 }, new ExpRateBand { From = 99, Rate = 100 }],
    };

    [Theory]
    [InlineData(0u, 100)]
    [InlineData(1u, 250)]
    [InlineData(69u, 250)]
    [InlineData(70u, 200)]
    [InlineData(98u, 200)]
    [InlineData(99u, 100)]
    [InlineData(120u, 100)]
    public void TheLaunchProfile_PicksTheBandOfTheLevel(uint level, int rate) => Launch().ExpRateFor(level).Should().Be(rate);

    [Fact]
    public void WithoutConfiguration_EveryLevelIsX1() =>
        Levels.Select(l => new RatesOptions().ScaleExp(15, l)).Should().AllBeEquivalentTo(15);

    private static readonly uint[] Levels = [1, 50, 99];

    [Fact]
    public void TheBandsMayComeInAnyOrder()
    {
        var rates = new RatesOptions { Exp = [new ExpRateBand { From = 70, Rate = 200 }, new ExpRateBand { From = 1, Rate = 250 }] };
        (rates.ExpRateFor(69), rates.ExpRateFor(70)).Should().Be((250, 200));
    }

    [Theory]
    [InlineData(15, 69u, 37)] // 37.5, cut
    [InlineData(15, 70u, 30)]
    [InlineData(0, 1u, 0)]
    [InlineData(int.MaxValue, 1u, int.MaxValue)] // no wrap around
    public void TheExperienceOfAKill_IsScaledByTheRateOfTheCharactersLevel(int exp, uint level, int expected) =>
        Launch().ScaleExp(exp, level).Should().Be(expected);

    [Fact]
    public void ANegativeLevelOrRate_IsInvalid()
    {
        Launch().IsValid.Should().BeTrue();
        new RatesOptions { Exp = [new ExpRateBand { From = -1, Rate = 100 }] }.IsValid.Should().BeFalse();
        new RatesOptions { Exp = [new ExpRateBand { From = 1, Rate = -5 }] }.IsValid.Should().BeFalse();
        new RatesOptions { Exp = [new ExpRateBand { From = 1, Rate = RatesOptions.MaxRate + 1 }] }.IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData(100u, 50, 150u)]
    [InlineData(100u, -30, 70u)]
    [InlineData(100u, -100, 0u)]
    [InlineData(100u, -500, 0u)]
    [InlineData(uint.MaxValue - 5, 10, uint.MaxValue)] // no wrap of the unsigned total
    [InlineData(uint.MaxValue, int.MaxValue, uint.MaxValue)]
    public void TheExperienceTotal_NeverWrapsNorGoesBelowZero(uint total, int value, uint expected) =>
        Pallasite.Game.World.Entities.PlayerEntity.AddedExperience(total, value).Should().Be(expected);
}

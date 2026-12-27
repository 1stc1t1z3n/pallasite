using AwesomeAssertions;
using Pallasite.Game.Marriages;
using Xunit;

namespace Game.Tests;

public class MarriageOptionsTests
{
    [Fact]
    public void TheDefaults_AreValid()
    {
        new MarriageOptions().IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(0, 30, 30)]
    [InlineData(25, 4, 30)]
    [InlineData(25, 601, 30)]
    [InlineData(25, 30, 59)]
    [InlineData(25, 30, 86401)]
    public void ABadNumber_IsRefused(int minLevel, int answerSeconds, int ceremonySeconds)
    {
        new MarriageOptions { MinLevel = minLevel, AnswerSeconds = answerSeconds, CeremonySeconds = ceremonySeconds }.IsValid.Should().BeFalse();
    }

    [Fact]
    public void AnImpossibleFeeOrPercentOrRange_IsRefused()
    {
        new MarriageOptions { EngageYang = -1 }.IsValid.Should().BeFalse();
        new MarriageOptions { DivorceAloneYang = long.MaxValue }.IsValid.Should().BeFalse("more than a character holds");
        new MarriageOptions { RingMpPercent = 101 }.IsValid.Should().BeFalse();
        new MarriageOptions { RangeMeters = 0 }.IsValid.Should().BeFalse();
        MarriageOptions.Error.Should().Contain("Game:Marriage");
    }
}

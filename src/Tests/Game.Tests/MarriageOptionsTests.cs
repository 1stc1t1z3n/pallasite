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
    public void AnImpossibleNumberOfTheLovePointsOrItems_IsRefused()
    {
        new MarriageOptions { LoveCap = 41 }.IsValid.Should().BeFalse();
        new MarriageOptions { LoveFeatherCap = -1 }.IsValid.Should().BeFalse();
        new MarriageOptions { LoveFightPointsPerDay = 51 }.IsValid.Should().BeFalse();
        new MarriageOptions { LovePointsPerDay = -1 }.IsValid.Should().BeFalse();
        new MarriageOptions { Tiers = new() { Attack = [1, 2, 3] } }.IsValid.Should().BeFalse("four steps, or none");
        new MarriageOptions { Tiers = new() { Guard = [1, 2, 3, 100] } }.IsValid.Should().BeFalse("all the damage is not a guard");
        new MarriageOptions { Tiers = new() { Guard = [1, 2, 3, 99] } }.IsValid.Should().BeTrue();
    }

    [Fact]
    public void AnImpossibleFeeOrPercentOrRange_IsRefused()
    {
        new MarriageOptions { EngageYang = -1 }.IsValid.Should().BeFalse();
        new MarriageOptions { DivorceAloneYang = long.MaxValue }.IsValid.Should().BeFalse("more than a character holds");
        new MarriageOptions { RingMpPercent = 101 }.IsValid.Should().BeFalse();
        new MarriageOptions { RangeMeters = 0 }.IsValid.Should().BeFalse();
        MarriageOptions.Error.Should().Contain("Game:Marriage");

        // a wedding map asks for the Planner and points on the map; no map (weddings closed) asks for nothing
        new MarriageOptions { WeddingMap = "a_map" }.IsValid.Should().BeFalse("no Planner");
        new MarriageOptions { WeddingMap = "a_map", PlannerNpc = 1 }.IsValid.Should().BeTrue();
        new MarriageOptions { WeddingMap = "a_map", PlannerNpc = 1, PlannerSpot = new MapSpot { X = -1 } }.IsValid.Should().BeFalse();
        new MarriageOptions { MaxWeddings = 0 }.IsValid.Should().BeFalse();
        foreach (var music in (string[])["two words.mp3", "line\nbreak.mp3", "bell\a.mp3", "folder/song.mp3", "quote\".mp3", "canção.mp3", new string('a', 65)])
        {
            new MarriageOptions { WeddingMusic = music }.IsValid.Should().BeFalse("it goes into a command line");
        }

        new MarriageOptions { WeddingMusic = "Wedding-march_2.mp3" }.IsValid.Should().BeTrue();
        new MarriageOptions { EmptyHallSeconds = 0 }.IsValid.Should().BeFalse("a hall would close before anybody is in");
        new MarriageOptions { EmptyHallPauseSeconds = -1 }.IsValid.Should().BeFalse();
    }
}

using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.Game;
using Pallasite.Game.Extensions;

namespace Game.Tests;

/// <summary>The state of the horse, with the numbers of docs/design/characters/horse-numbers.md: a case table</summary>
public class HorseRulesTests
{
    private static readonly DateTime T0 = new(2026, 12, 23, 20, 0, 0, DateTimeKind.Utc);
    private readonly HorseOptions _o = new();

    private static PlayerData Horse(byte level) => new()
    {
        HorseLevel = level, HorseHealth = HorseRules.MaxHealth(level), HorseStamina = HorseRules.Full,
    };

    [Theory]
    [InlineData(1, 24 * 60)]
    [InlineData(10, 60 * 60)]
    [InlineData(11, 180 * 60)]
    [InlineData(20, 585 * 60)]
    [InlineData(21, 720 * 60)]
    [InlineData(30, 1170 * 60)]
    public void TheMinutesOfRiding_AreThoseOfTheTable(byte level, int seconds) => HorseRules.RideSeconds(level, _o).Should().Be(seconds);

    [Theory]
    [InlineData(1, 4)]
    [InlineData(30, 33)]
    public void TheHealthPoints_AreThreePlusTheLevel(byte level, int points) => HorseRules.MaxHealth(level).Should().Be(points);

    [Theory]
    [InlineData(1, 20101u)]
    [InlineData(10, 20101u)]
    [InlineData(11, 20104u)]
    [InlineData(21, 20107u)]
    [InlineData(30, 20107u)]
    public void TheNumberTheOthersSee_GoesByKind(byte level, uint vnum) => HorseRules.MountVnum(level, 0).Should().Be(vnum);

    [Fact]
    public void TheCoats_AreTheThreeNumbersOfAKind() =>
        new[] { HorseRules.MountVnum(25, 0), HorseRules.MountVnum(25, 1), HorseRules.MountVnum(25, 2) }.Should().Equal(20107u, 20108u, 20109u);

    [Fact]
    public void OneHealthPoint_IsLostForEverySixHoursOutside_AndTheRestOfAnHourIsKeptAtHome()
    {
        var p = Horse(1);
        HorseRules.Mount(p, T0, _o);
        HorseRules.Health(p, T0.AddHours(5.9), _o).Should().Be(4);
        HorseRules.Health(p, T0.AddHours(6), _o).Should().Be(3);
        HorseRules.Health(p, T0.AddHours(13), _o).Should().Be(2);

        HorseRules.Dismount(p, T0.AddHours(8), _o); // 1 point gone, 2 hours toward the next
        p.HorseHealth.Should().Be(3);
        HorseRules.Health(p, T0.AddHours(100), _o).Should().Be(3, "at home no time passes");
        HorseRules.Mount(p, T0.AddHours(100), _o);
        HorseRules.Health(p, T0.AddHours(104), _o).Should().Be(2, "the 2 hours kept and 4 more");
    }

    [Fact]
    public void ARidingHorse_NeverGoesBelowDead()
    {
        var p = Horse(1);
        HorseRules.Mount(p, T0, _o);
        HorseRules.Health(p, T0.AddDays(30), _o).Should().Be(0);
    }

    [Fact]
    public void Stamina_GoesDownRiding_AndComesBackAtHalfThePace_AlsoWhileAway()
    {
        var p = Horse(1); // 24 minutes of riding
        HorseRules.Mount(p, T0, _o);
        HorseRules.Stamina(p, T0.AddMinutes(12), riding: true, _o).Should().Be(HorseRules.Full / 2);
        HorseRules.Dismount(p, T0.AddMinutes(12), _o);
        p.HorseStamina.Should().Be(HorseRules.Full / 2);
        HorseRules.Stamina(p, T0.AddMinutes(24), riding: false, _o).Should().Be(HorseRules.Full / 2 + HorseRules.Full / 4, "half the pace: 12 minutes give back a quarter");
        HorseRules.Stamina(p, T0.AddDays(2), riding: false, _o).Should().Be(HorseRules.Full);
        HorseRules.Stamina(p, T0.AddHours(3), riding: true, _o).Should().Be(0);
    }

    // a horse of level 27 has 30 points
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    [InlineData(9, 1)]
    [InlineData(10, 2)]
    [InlineData(21, 2)]
    [InlineData(22, 3)]
    [InlineData(30, 3)]
    public void TheHealthBar_IsDeadThenUpTo30_UpTo70_Above(int points, int bar) => HorseRules.HealthBar(points, 27).Should().Be(bar);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(300, 0)]
    [InlineData(301, 1)]
    [InlineData(900, 1)]
    [InlineData(901, 2)]
    [InlineData(2100, 2)]
    [InlineData(2101, 3)]
    public void TheStaminaBar_IsEmptyUpTo10_ThenTheSameSteps(int milli, int bar) => HorseRules.StaminaBar(milli).Should().Be(bar);

    [Fact]
    public void GettingOnAndOffOften_StillLosesLife_NoFractionOfASecondIsLost()
    {
        var p = Horse(1);
        var t = T0;
        for (var i = 0; i < 43_200; i++) // 43,200 rides of half a second: six hours outside in all
        {
            HorseRules.Mount(p, t, _o);
            HorseRules.Dismount(p, t.AddMilliseconds(500), _o);
            t = t.AddSeconds(1);
        }

        p.HorseHealth.Should().Be(3);
    }

    [Fact]
    public void ACrash_IsCountedOnlyUpToTheLastSave()
    {
        var p = Horse(1);
        HorseRules.Mount(p, T0, _o);
        HorseRules.Checkpoint(p, T0.AddHours(7), _o); // the save of a mounted player: 7 hours outside, one point gone, one hour toward the next
        p.HorseHealth.Should().Be(3);
        p.HorseOutSince.Should().Be(T0.AddHours(7));

        HorseRules.AtLogin(p, _o); // the server was down for days
        p.HorseOutSince.Should().BeNull("the horse is at home");
        HorseRules.Health(p, T0.AddDays(5), _o).Should().Be(3);
        p.HorseOutMs.Should().Be(3_600_000, "counted to the save and not a moment more: the hour toward the next point");
    }

    [Theory]
    [InlineData(1, 26, 35, 18, 9)] // the wiki's table and the original's: every row, the kinds begin at 1, 11 and 21
    [InlineData(5, 30, 40, 20, 10)]
    [InlineData(10, 35, 46, 23, 12)]
    [InlineData(11, 40, 53, 27, 13)]
    [InlineData(15, 44, 58, 29, 15)]
    [InlineData(16, 44, 59, 30, 15)] // the wiki's page has the STR of 15 at 16
    [InlineData(22, 55, 74, 37, 18)]
    [InlineData(20, 48, 64, 32, 16)]
    [InlineData(21, 53, 71, 36, 18)]
    [InlineData(23, 57, 74, 38, 19)] // the wiki's page has the DEX of 22 at 23
    [InlineData(29, 65, 87, 43, 22)]
    [InlineData(30, 67, 89, 45, 22)]
    public void Stats_AsTheTable(byte level, int str, int dex, int vit, int iq) =>
        HorseRules.Stats(level).Should().Be((str, dex, vit, iq));

    /// <summary>Armour: the six public values, the levels between in a straight line</summary>
    [Theory]
    [InlineData(1, 32)]
    [InlineData(10, 37)]
    [InlineData(11, 41)]
    [InlineData(20, 46)]
    [InlineData(21, 50)]
    [InlineData(30, 59)]
    public void Armour_AsTheTable(byte level, int armour) => HorseRules.Armour(level).Should().Be(armour);
}

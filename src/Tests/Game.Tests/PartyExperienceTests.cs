using AwesomeAssertions;
using Pallasite.API.Game.Party;
using Pallasite.Core.Constants;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Xunit;

namespace Game.Tests;

/// <summary>BAL-05: the sums of a kill shared by a party</summary>
#pragma warning disable CA5394 // a seeded, repeatable simulation: not security
public class PartyExperienceTests
{
    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 12)]
    [InlineData(3, 18)]
    [InlineData(4, 26)]
    [InlineData(5, 40)]
    [InlineData(6, 53)]
    [InlineData(7, 70)]
    [InlineData(8, 100)]
    public void TheDefaultBonus_IsTheWikisBySharingMembers(int members, int percent) =>
        new RatesOptions().PartyBonusFor(members).Should().Be(percent);

    [Fact]
    public void AConfiguredBonus_ReplacesTheDefault_AndIsValidated()
    {
        var rates = new RatesOptions { PartyBonus = [1, 2, 3, 4, 5, 6, 7] };
        rates.IsValid.Should().BeTrue();
        rates.PartyBonusFor(2).Should().Be(1);
        rates.PartyBonusFor(8).Should().Be(7);
        new RatesOptions { PartyBonus = [1, 2] }.IsValid.Should().BeFalse("seven values or none");
        new RatesOptions { PartyBonus = [1, 2, 3, 4, 5, 6, -1] }.IsValid.Should().BeFalse();
        new RatesOptions { PartyBonus = [1, 2, 3, 4, 5, 6, RatesOptions.MaxPartyBonus + 1] }.IsValid.Should().BeFalse();
        new RatesOptions().IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData(15, 1u, 1u)]
    [InlineData(15, 1u, 5u)]
    [InlineData(1000, 60u, 50u)]
    [InlineData(1000, 40u, 90u)]
    public void Alone_IsTheSoloKill_InBothModes(int exp, uint monsterLevel, uint level)
    {
        var solo = (int)(exp * ExperienceConstants.GetExperiencePercentageByLevelDifference(level, monsterLevel));
        PartyExperience.Split(exp, monsterLevel, [level], 0, byLevel: false).Should().Equal(solo);
        PartyExperience.Split(exp, monsterLevel, [level], 0, byLevel: true).Should().Equal(solo);
    }

    [Theory]
    [InlineData(new uint[] { 50, 50 }, 12, new[] { 560, 560 })]
    [InlineData(new uint[] { 50, 50, 50 }, 18, new[] { 393, 393, 393 })]
    [InlineData(new uint[] { 50, 50, 50, 50 }, 26, new[] { 315, 315, 315, 315 })]
    [InlineData(new uint[] { 50, 50, 50, 50, 50, 50, 50, 50 }, 105, new[] { 256, 256, 256, 256, 256, 256, 256, 256 })] // 100 + 5 after 30 minutes
    public void SameLevels_ShareThePoolEvenly_InBothModes(uint[] levels, int bonus, int[] expected)
    {
        PartyExperience.Split(1000, 50, levels, bonus, byLevel: false).Should().Equal(expected);
        PartyExperience.Split(1000, 50, levels, bonus, byLevel: true).Should().Equal(expected);
    }

    [Fact]
    public void EvenParts_IgnoreTheLevels_ButEachKeepsItsOwnLevelFactor()
    {
        // pool 1120 (two members, 12 %), 560 each; the monster is level 50: level 40 has a factor of 1.50, level 60 of 0.30
        PartyExperience.Split(1000, 50, [40u, 60u], 12, byLevel: false).Should().Equal(840, 168);
    }

    [Fact]
    public void ByLevel_ShareInProportionToLevel_EachWithItsOwnLevelFactor()
    {
        // pool 1120; weights 40 and 60 of 100: 448 and 672, then the factors 1.50 and 0.30
        PartyExperience.Split(1000, 50, [40u, 60u], 12, byLevel: true).Should().Equal(672, 201);
    }

    [Fact]
    public void NeverMoreInTotalThanThePool_AndEveryShareIsTheExactSumCutDown()
    {
        var random = new Random(7);
        for (var round = 0; round < 2000; round++)
        {
            var count = random.Next(1, 9);
            var levels = Enumerable.Range(0, count).Select(_ => (uint)random.Next(1, 106)).ToArray();
            var monsterLevel = (uint)random.Next(1, 106);
            var exp = random.Next(0, 2_000_000);
            var bonus = random.Next(0, 106);
            var byLevel = random.Next(2) == 0;

            var shares = PartyExperience.Split(exp, monsterLevel, levels, bonus, byLevel);

            var pool = (decimal)exp * (100 + bonus) / 100;
            shares.Sum(s => (decimal)s).Should().BeLessThanOrEqualTo(pool * 1.8m, "1.8 is the highest factor of the table");
            for (var i = 0; i < count; i++)
            {
                var factor = (decimal)Math.Round(ExperienceConstants.GetExperiencePercentageByLevelDifference(levels[i], monsterLevel) * 100) / 100;
                var part = byLevel ? (decimal)levels[i] / levels.Sum(l => (long)l) : 1m / count;
                shares[i].Should().Be((int)Math.Floor(Math.Round(pool * part * factor, 6)), "computed another way");
            }
        }
    }

    [Fact]
    public void WhenEveryoneIsAtTheMonstersLevel_TheTotalIsThePoolOrLessByRounding()
    {
        for (var members = 1; members <= 8; members++)
        {
            var bonus = new RatesOptions().PartyBonusFor(members);
            var total = PartyExperience.Split(997, 40, Enumerable.Repeat(40u, members).ToArray(), bonus, byLevel: false).Sum();
            var pool = 997 * (100 + bonus) / 100;
            total.Should().BeLessThanOrEqualTo(pool);
            total.Should().BeGreaterThan(pool - members);
        }
    }

    [Fact]
    public void NothingToShare_NoMonsterExperienceOrNoMembers_IsZero()
    {
        PartyExperience.Split(0, 10, [10u, 10u], 12, byLevel: false).Should().Equal(0, 0);
        PartyExperience.Split(100, 10, [], 12, byLevel: true).Should().BeEmpty();
    }

    [Fact]
    public void ANewParty_SharesInEqualPartsByDefault() => new PartyData().DistributeMode.Should().Be(PartyExperience.EqualParts);
}

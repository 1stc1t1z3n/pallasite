using AwesomeAssertions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Xunit;

namespace Game.Tests;

/// <summary>BAL-11: the sash's absorption cap, from <c>Game:Sash:MaxAbsorption</c>, applied where the bonus is read</summary>
public class SashCapTests
{
    private const uint SASH = 85004, SWORD = 10;

    private static ItemData SashProto() => new()
    {
        Id = SASH, Size = 1, Type = (byte)EItemType.COSTUME, Subtype = (byte)EItemSubtype.COSTUME_SASH, Values = [4, 0, 0, 0, 0, 0],
    };

    private static ItemInstance SashWith(int absorption)
    {
        var sash = new ItemInstance { ItemId = SASH, Count = 1 };
        (sash.Sockets[0], sash.Sockets[1]) = (absorption, (int)SWORD);
        return sash;
    }

    [Theory]
    [InlineData(25, 20, 20)] // an older item above the cap is cut
    [InlineData(20, 20, 20)]
    [InlineData(11, 20, 11)]
    [InlineData(25, 15, 15)]
    [InlineData(20, 25, 20)]
    [InlineData(25, 25, 25)]
    public void Absorption_IsCutAtTheCap_NeverRaised(int stored, int cap, int expected) =>
        Sash.Absorption(SashWith(stored), SashProto(), cap).Should().Be(expected);

    [Fact]
    public void ReadingAnItemAboveTheCap_DoesNotChangeIt()
    {
        var sash = SashWith(25);
        Sash.Absorption(sash, SashProto(), 20);
        sash.Sockets[0].Should().Be(25);
    }

    [Theory]
    [InlineData(1, 0, 20, 5, 5)]
    [InlineData(3, 0, 20, 11, 19)]
    [InlineData(3, 0, 15, 11, 15)]
    [InlineData(3, 0, 10, 10, 10)]
    [InlineData(4, 11, 12, 11, 12)]
    [InlineData(4, 12, 12, 12, 12)] // already at the cap: nothing to gain
    [InlineData(4, 17, 25, 17, 22)]
    public void TheCombination_NeverGivesMoreThanTheCap(int grade, int current, int cap, int min, int max) =>
        Sash.CombineAbsorption(grade, current, cap).Should().Be((min, max));

    [Fact]
    public void TheBonusRead_IsTheOneOfTheCap()
    {
        var items = Substitute.For<IItemManager>();
        items.GetItem(SWORD).Returns(new ItemData { Id = SWORD, Type = (byte)EItemType.WEAPON, Values = [0, 0, 0, 100, 100, 0] });
        int[] Read(int stored, int cap)
        {
            var bonus = new int[256];
            Sash.AddBonuses(items, SashWith(stored), SashProto(), bonus, cap);
            return bonus;
        }

        Read(25, 20).Should().Equal(Read(20, 20));
        Read(25, 25).Should().NotEqual(Read(20, 25));
    }

    [Theory]
    [InlineData(20, true)]
    [InlineData(1, true)]
    [InlineData(25, true)]
    [InlineData(0, false)]
    [InlineData(26, false)]
    [InlineData(-3, false)]
    public void TheOption_MustBeFrom1To25(int cap, bool valid) =>
        new SashOptions { MaxAbsorption = cap }.IsValid.Should().Be(valid);

    [Fact]
    public void WithoutConfiguration_TheCapIs20() => new GameOptions().Sash.MaxAbsorption.Should().Be(20);
}

using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.Game.Persistence;
using Pallasite.Game.Shops;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>What the silk bundle keeps of a shop's prices (docs/design/economy/private-shops.md)</summary>
public class ShopPricesTests
{
    private static PrivateShop.Slot Slot(uint item, uint price, byte count = 1, byte place = 0) =>
        new(new ItemInstance { ItemId = item, Count = count }, price, place, 0, item, count, [], []);

    [Theory]
    [InlineData(300, 1, 300)]
    [InlineData(1000, 3, 333)]
    [InlineData(2, 200, 0)]
    [InlineData(uint.MaxValue, 1, uint.MaxValue)]
    [InlineData(300, 0, 300)] // a count of 0 divides by nothing
    public void ThePriceIsOfOnePiece_RoundedDown(uint asked, byte count, uint one) =>
        PlayerEntity.MergeShopPrices([Slot(19, asked, count)], []).Should().Equal(new ShopPriceData(19, one));

    [Fact]
    public void OfAnItemThatIsThereTwice_TheLaterPlaceCounts() =>
        PlayerEntity.MergeShopPrices([Slot(19, 700, place: 5), Slot(19, 100, place: 2), Slot(20, 5, place: 3)], []).Should()
            .BeEquivalentTo([new ShopPriceData(19, 700), new ShopPriceData(20, 5)]);

    [Fact]
    public void TheNewShopComesFirst_ThenTheOlderPrices() =>
        PlayerEntity.MergeShopPrices([Slot(30, 3), Slot(19, 9, place: 1)], [new(19, 1), new(20, 2)]).Should()
            .Equal(new ShopPriceData(30, 3), new ShopPriceData(19, 9), new ShopPriceData(20, 2));

    [Fact]
    public void AtMost40_TheOldestAreCut()
    {
        ShopPriceData[] older = [.. Enumerable.Range(1, 40).Select(i => new ShopPriceData((uint)i, 1))];

        var kept = PlayerEntity.MergeShopPrices([Slot(100, 5), Slot(101, 6, place: 1)], older);

        kept.Should().HaveCount(40).And.StartWith([new ShopPriceData(100, 5), new ShopPriceData(101, 6)]);
        kept[^1].ItemId.Should().Be(38);
    }
}

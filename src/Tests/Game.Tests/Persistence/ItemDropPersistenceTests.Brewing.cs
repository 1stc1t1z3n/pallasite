using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Brewing;
using Pallasite.Game.Persistence;
using Xunit;

namespace Game.Tests;

/// <summary>Potion brewing (docs/design/items/potion-brewing.md) with a real queue</summary>
public partial class ItemDropPersistenceTests
{
    private const uint HERB_ITEM = 27621, JUICE_ITEM = 27624;

    [Fact]
    public async Task Brewing_RefusedByTheDatabase_KeepsIngredientsAndYang_AndAddsNoDrinkAsync()
    {
        _itemManager.GetItem(HERB_ITEM).Returns(new ItemData { Id = HERB_ITEM, Size = 1, Flags = 1 << 2 });
        _itemManager.GetItem(JUICE_ITEM).Returns(new ItemData { Id = JUICE_ITEM, Size = 1, Flags = 1 << 2 });
        var first = new ItemInstance { ItemId = HERB_ITEM, Count = 20 };
        var second = new ItemInstance { ItemId = HERB_ITEM, Count = 25 };
        (await _player.Inventory.PlaceItemAsync(first)).Should().BeTrue();
        (await _player.Inventory.PlaceItemAsync(second)).Should().BeTrue();
        _player.Player.Gold = 5000;
        await Queue.FlushAsync();
        await FailOnAsync(FAIL_INSERT); // the drinks cannot be written

        var brewing = () => _player.ExchangeStacksAsync([(first, 20), (second, 10)], 1000, [new ItemInstance { ItemId = JUICE_ITEM, Count = 30 }]);

        await brewing.Should().ThrowAsync<DeadLetterException>();
        _player.Inventory.Items.Where(i => i.ItemId == HERB_ITEM).Select(i => (int)i.Count).Order().Should().Equal(20, 25);
        _player.Inventory.Items.Should().NotContain(i => i.ItemId == JUICE_ITEM);
        _player.Player.Gold.Should().Be(5000);
    }

    [Fact]
    public async Task ASecondDrinkWhileTheFirstIsWritten_IsKeptAsync()
    {
        var proto = new ItemData { Id = JUICE_ITEM, Size = 1, Type = (byte)EItemType.USE, Subtype = 7, Values = [(int)EApplyType.MOV_SPEED, 180, 15, 0, 0, 0] };
        _itemManager.GetItem(JUICE_ITEM).Returns(proto);
        var first = new ItemInstance { ItemId = JUICE_ITEM, Count = 1 };
        var second = new ItemInstance { ItemId = JUICE_ITEM, Count = 1 };
        (await _player.Inventory.PlaceItemAsync(first)).Should().BeTrue();
        (await _player.Inventory.PlaceItemAsync(second)).Should().BeTrue();
        await Queue.FlushAsync();

        var service = new BrewingService(NullLogger<BrewingService>.Instance, Substitute.For<IFileProvider>(), _itemManager);
        var one = service.DrinkLastingAsync(_player, first, proto);
        var two = service.DrinkLastingAsync(_player, second, proto);
        await Task.WhenAll(one, two);

        _player.Inventory.Items.Where(i => i.ItemId == JUICE_ITEM).Should().ContainSingle();
    }
}

using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.Game.Alchemist;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>The Alchemist (docs/design/items/alchemist.md) with a real queue: a unit the database refuses leaves the piece and makes no fragment</summary>
public partial class ItemDropPersistenceTests
{
    private const uint OLD_PIECE = 27601, FRAGMENT_ITEM = 27600;

    [Fact]
    public async Task Dismantling_RefusedByTheDatabase_KeepsThePiece_AndMakesNoFragmentAsync()
    {
        _itemManager.GetItem(OLD_PIECE).Returns(new ItemData
        {
            Id = OLD_PIECE, Size = 1, Type = (byte)EItemType.WEAPON, Limits = [new ItemLimitData { Type = (byte)ELimitType.LEVEL, Value = 1 }],
        });
        _itemManager.GetItem(FRAGMENT_ITEM).Returns(new ItemData { Id = FRAGMENT_ITEM, Size = 1, Flags = 1 << 2 });
        var made = new ItemInstance { ItemId = FRAGMENT_ITEM, Count = 4 };
        _itemManager.CreateItem(Arg.Any<ItemData>(), Arg.Any<byte>()).Returns(made);
        var piece = new ItemInstance { ItemId = OLD_PIECE, Count = 1 };
        (await _player.Inventory.PlaceItemAsync(piece)).Should().BeTrue();
        await Queue.FlushAsync();
        await FailOnAsync(FAIL_INSERT); // the fragments cannot be written

        var service = new AlchemistService(NullLogger<AlchemistService>.Instance, Substitute.For<IFileProvider>(), _itemManager) { Roller = (_, _) => 0 };
        AlchemistFile.TryParse($$"""
            { "npcs": [ 9001 ], "fragment": {{FRAGMENT_ITEM}}, "playerLevel": 1, "amounts": [ 4 ], "bands": [ { "fromLevel": 1, "percent": [ 100 ] } ] }
            """, out var file, out var error).Should().BeTrue(error);
        service.Set(file);

        var taking = () => service.ExchangeAsync(_player, piece);

        await taking.Should().ThrowAsync<DeadLetterException>();
        _player.Inventory.Items.Should().Contain(i => ReferenceEquals(i, piece));
        _player.Inventory.Items.Should().NotContain(i => i.ItemId == FRAGMENT_ITEM);
    }

    [Fact]
    public async Task MakingACrystal_RefusedByTheDatabase_KeepsFragmentsYangAndTheFirstTryAsync()
    {
        _itemManager.GetItem(FRAGMENT_ITEM).Returns(new ItemData { Id = FRAGMENT_ITEM, Size = 1, Flags = 1 << 2 });
        var first = new ItemInstance { ItemId = FRAGMENT_ITEM, Count = 20 };
        var second = new ItemInstance { ItemId = FRAGMENT_ITEM, Count = 25 };
        (await _player.Inventory.PlaceItemAsync(first)).Should().BeTrue();
        (await _player.Inventory.PlaceItemAsync(second)).Should().BeTrue();
        _player.Player.Gold = 5000;
        await Queue.FlushAsync();
        await FailOnAsync(FAIL_UPDATE); // the second stack keeps 15: that write is refused
        var tried = false;

        var making = () => _player.ExchangeStacksAsync([(first, 20), (second, 10)], 1000, [], () => tried = true, () => tried = false);

        await making.Should().ThrowAsync<DeadLetterException>();
        _player.Inventory.Items.Where(i => i.ItemId == FRAGMENT_ITEM).Select(i => (int)i.Count).Order().Should().Equal(20, 25);
        _player.Player.Gold.Should().Be(5000);
        tried.Should().BeFalse();
    }

    [Fact]
    public async Task MakingACrystal_WithAnUnknownOutcome_KeepsTheMarkOfTheFirstTryAsync()
    {
        _itemManager.GetItem(FRAGMENT_ITEM).Returns(new ItemData { Id = FRAGMENT_ITEM, Size = 1, Flags = 1 << 2 });
        using var entity = EntityOfSelection(await SelectAsync());
        var fragments = new ItemInstance { ItemId = FRAGMENT_ITEM, Count = 40 };
        (await entity.Inventory.PlaceItemAsync(fragments)).Should().BeTrue();
        await Queue.FlushAsync();
        LoseTheNextCommit();
        var tried = false;

        var making = () => entity.ExchangeStacksAsync([(fragments, 30)], 0, [], () => tried = true, () => tried = false);

        await making.Should().ThrowExactlyAsync<WriteOutcomeUnknownException>();
        tried.Should().BeTrue("the row may be stored: nothing is put back");
        fragments.Count.Should().Be(10);
    }
}

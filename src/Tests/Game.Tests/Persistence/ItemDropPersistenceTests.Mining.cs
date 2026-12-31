using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.Core.Event;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Mining;
using Pallasite.Game.Persistence;
using Xunit;

namespace Game.Tests;

/// <summary>Mining (docs/design/items/mining.md) with a real queue: a unit the database refuses puts back what the smelting and the dig took, once</summary>
public partial class ItemDropPersistenceTests
{
    private const uint PICK_ITEM = 27501, ORE_ITEM = 27520, REFINED_ITEM = 27521, SPIRIT_ITEM = 27522, SMELTER_NPC = 27531;

    private MiningService Miner()
    {
        var service = new MiningService(NullLogger<MiningService>.Instance, Options.Create(new GameOptions()), Substitute.For<IFileProvider>(), _itemManager, new EventSystem());
        MiningFile.TryParse($$"""
            { "pickaxes": [ {{string.Join(", ", Enumerable.Range(0, 10).Select(i => PICK_ITEM + i))}} ], "pickaxeNpc": {{SMELTER_NPC}}, "spiritStones": [ {{SPIRIT_ITEM}} ],
              "ores": [ { "ore": {{ORE_ITEM}}, "refined": {{REFINED_ITEM}}, "price": 1000, "smelter": {{SMELTER_NPC}} } ], "places": [] }
            """, out var file, out var error).Should().BeTrue(error);
        service.Set(file);
        service.Roller = (min, _) => min; // every draw at the bottom: the smelting succeeds
        return service;
    }

    [Fact]
    public async Task Smelting_RefusedByTheDatabase_PutsTheOreTheStoneAndTheYangBack_Once()
    {
        var service = Miner();
        var ore = new ItemInstance { ItemId = ORE_ITEM, Count = 100 };
        var stone = new ItemInstance { ItemId = SPIRIT_ITEM, Count = 2 };
        (await _player.Inventory.PlaceItemAsync(ore)).Should().BeTrue();
        (await _player.Inventory.PlaceItemAsync(stone)).Should().BeTrue();
        _player.SetPoint(Pallasite.API.Game.Types.Entities.EPoint.GOLD, 5000);
        await Queue.FlushAsync();
        await FailOnAsync(FAIL_INSERT); // the refined ore cannot be written

        var smelting = () => service.SmeltAsync(_player, SMELTER_NPC, ore);

        await smelting.Should().ThrowAsync<DeadLetterException>();
        ore.Count.Should().Be(100);
        stone.Count.Should().Be(2, "put back once, not twice");
        _player.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.GOLD).Should().Be(5000, "the yang is back once");
        _player.Inventory.Items.Should().NotContain(i => i.ItemId == REFINED_ITEM);
    }

    [Fact]
    public async Task ADigsPoint_RefusedByTheDatabase_PutsThePointBack_AndEndsTheDig()
    {
        var service = Miner();
        var pickaxe = new ItemInstance { ItemId = PICK_ITEM, Count = 1 };
        (await _player.Inventory.PlaceItemAsync(pickaxe)).Should().BeTrue();
        await Queue.FlushAsync();
        _player.Bag.RemoveItem(pickaxe);
        pickaxe.Window = WindowType.INVENTORY;
        pickaxe.Position = (uint)(_player.Inventory.Size + (int)EquipmentSlot.WEAPON);
        _player.Inventory.EquipmentWindow.SetItem(pickaxe, (ushort)pickaxe.Position).Should().BeTrue();
        pickaxe.Sockets[MiningService.PointsSocket] = 5;
        var session = new DigSession
        {
            Vein = null!, Map = null!, Pickaxe = pickaxe, Grade = 0, Draw = new DigDraw(5, 100, 1, 1, 0, 0), StartedAt = 0, At = (_player.PositionX, _player.PositionY), Length = TimeSpan.Zero,
        };
        _player.Digging = session;
        await FailOnAsync(FAIL_UPDATE); // the pickaxe row cannot be written

        var finishing = () => service.FinishAsync(_player, session);

        await finishing.Should().ThrowAsync<DeadLetterException>();
        pickaxe.Sockets[MiningService.PointsSocket].Should().Be(5, "the point is put back");
        _player.Digging.Should().BeNull();
    }

    [Fact]
    public async Task AFailedUpgrade_RefusedByTheDatabase_KeepsTheOldPoints_AndThePickaxeInTheBagAsync()
    {
        var service = Miner();
        service.Roller = (_, _) => 100; // above every chance: the upgrade fails and takes a tenth
        var pickaxe = new ItemInstance { ItemId = PICK_ITEM + 1, Count = 1 }; // +1: the chance of +0 is 100 %
        pickaxe.Sockets[MiningService.PointsSocket] = (int)MiningRules.PointsToFull[1];
        (await _player.Inventory.PlaceItemAsync(pickaxe)).Should().BeTrue();
        await Queue.FlushAsync();
        await FailOnAsync(FAIL_UPDATE);

        var upgrading = () => service.UpgradeAsync(_player, pickaxe);

        await upgrading.Should().ThrowAsync<DeadLetterException>();
        pickaxe.Sockets[MiningService.PointsSocket].Should().Be((int)MiningRules.PointsToFull[1], "the old points are back");
        _player.Inventory.Items.Should().Contain(i => ReferenceEquals(i, pickaxe) && i.ItemId == PICK_ITEM + 1, "the pickaxe is still in the bag, the same grade");
    }

    [Fact]
    public async Task Smelting_ThatFailsAfterTheCommit_GivesNothingBack()
    {
        var service = Miner();
        var ore = new ItemInstance { ItemId = ORE_ITEM, Count = 100 };
        var stone = new ItemInstance { ItemId = SPIRIT_ITEM, Count = 2 };
        (await _player.Inventory.PlaceItemAsync(ore)).Should().BeTrue();
        (await _player.Inventory.PlaceItemAsync(stone)).Should().BeTrue();
        _player.SetPoint(Pallasite.API.Game.Types.Entities.EPoint.GOLD, 5000);
        await Queue.FlushAsync();
        _serverCache.FailDel = key => key.StartsWith("item:", StringComparison.Ordinal); // the unit commits, then the cache entry of the ore is deleted: that fails

        var smelting = () => service.SmeltAsync(_player, SMELTER_NPC, ore);

        await smelting.Should().ThrowAsync<InvalidOperationException>();
        stone.Count.Should().Be(1, "the database took it: nothing is put back");
        _player.Inventory.Items.Should().NotContain(i => ReferenceEquals(i, ore), "the ore stays spent");
        _player.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.GOLD).Should().Be(4000);
    }
}

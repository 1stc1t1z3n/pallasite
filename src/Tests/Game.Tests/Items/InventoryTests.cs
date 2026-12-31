using AwesomeAssertions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.PlayerUtils;

namespace Game.Tests;

public class InventoryTests
{
    /// <summary>The quick bar looks at the bag only when the bag says so: no way of writing a cell may be silent</summary>
    [Fact]
    public async Task Written_IsToldAtEveryWayACellIsWrittenAsync()
    {
        var itemManager = Substitute.For<IItemManager>();
        itemManager.GetItem(Arg.Any<uint>()).Returns(new ItemData { WearFlags = (uint)EWearFlags.BODY, Size = 1 });
        var inv = new Inventory(itemManager, Substitute.For<ICacheManager>(), Substitute.For<IItemRepository>(), 0,
            WindowType.INVENTORY, 5, 2, 1);
        var item = new ItemInstance { ItemId = 1 };
        var worn = new ItemInstance { ItemId = 1, Position = (uint)(inv.Size + (int)EquipmentSlot.BODY) };
        var told = false;
        inv.Written = () => told = true;

        void Told(string way)
        {
            told.Should().BeTrue(way);
            told = false;
        }

        await inv.PlaceItemAsync(new ItemInstance { ItemId = 1 });
        Told("placed on a free cell");
        await inv.PlaceItemAsync(item, 3);
        Told("placed on a given cell");
        inv.MoveItem(item, 3, 4);
        item.Position = 4;
        Told("moved");
        inv.RemoveItem(item);
        Told("removed");
        inv.TryPlaceFirstFree(item);
        Told("first free cell");
        inv.Detach([item]);
        Told("detached");
        inv.Attach([item]);
        Told("attached");
        inv.RemoveItem(item);
        Told("removed again");
        inv.PutBack(item);
        Told("put back");
        inv.SetEquipment(worn, (ushort)worn.Position);
        Told("worn");
        inv.RemoveEquipment(worn);
        Told("taken off");
        inv.EquipmentWindow.SetItem(worn);
        Told("written to the worn places directly");
        inv.Mark(item);
        inv.Unmark(item);
        Told("no longer busy");
        inv.Sealed = true;
        inv.Sealed = false;
        Told("no longer sealed");
    }

    [Fact]
    public void SetEquipment_TriggersWearEvent()
    {
        var itemManager = Substitute.For<IItemManager>();
        itemManager
            .GetItem(Arg.Any<uint>())
            .Returns(new ItemData { WearFlags = (uint)EWearFlags.BODY, Size = 1 });
        var inv = new Inventory(itemManager,
            Substitute.For<ICacheManager>(), Substitute.For<IItemRepository>(), 0, WindowType.INVENTORY, 1, 1,
            1);
        var changed = 0;
        inv.OnSlotChanged += (_, _) => changed++;

        var pos = (ushort)inv.EquipmentWindow.GetWearPosition(itemManager, 1);
        inv.SetEquipment(new ItemInstance { ItemId = 1 }, pos);

        inv.EquipmentWindow.Body!.ItemId.Should().Be(1);
        changed.Should().Be(1);
    }

    [Fact]
    public void RemoveEquipment_TriggersWearEvent()
    {
        var itemManager = Substitute.For<IItemManager>();
        itemManager
            .GetItem(Arg.Any<uint>())
            .Returns(new ItemData { WearFlags = (uint)EWearFlags.BODY, Size = 1 });

        var inv = new Inventory(itemManager,
            Substitute.For<ICacheManager>(), Substitute.For<IItemRepository>(), 0, WindowType.INVENTORY, 1, 1,
            1);
        var changed = 0;
        inv.OnSlotChanged += (_, _) => changed++;

        inv.RemoveEquipment(new ItemInstance { Position = (ushort)(inv.Size + (int)EquipmentSlot.BODY) });

        inv.EquipmentWindow.Body.Should().BeNull();
        changed.Should().Be(1);
    }
}

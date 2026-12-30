using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Extensions;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.World.Entities;

// The belt and its own bag (docs/design/belts.md). The cells are kept by Equipment; here is what may go in and what keeps the belt on
public partial class PlayerEntity
{
    // the order the cells open in, so that what is open is a growing rectangle of the client's 4 x 4 grid
    private static readonly int[] BeltOpenOrder = [0, 1, 4, 5, 2, 6, 8, 9, 10, 3, 7, 11, 12, 13, 14, 15];

    private BeltOptions Belts => _scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Belts ?? new BeltOptions();

    /// <summary>A position past the bag that is a worn place, not a cell of the belt's bag</summary>
    internal bool IsWornPosition(long position) => position >= Inventory.Size && !Bag.IsBeltCell(position);

    internal bool IsWornBelt(ItemInstance item) => ReferenceEquals(Inventory.EquipmentWindow.GetItem(EquipmentSlot.BELT), item);

    /// <summary>The cells a belt of this kind opens: none without a belt, or with belts off</summary>
    private int BeltCellsOpenedBy(ItemData? belt) =>
        belt is not null && Belts is { Enabled: true } options ? options.CellsOf(belt.Values.ElementAtOrDefault(0)) : 0;

    /// <summary>Potions and what is used like one, our choice (the public wiki lets any item in)</summary>
    private static bool GoesInABelt(ItemData proto) => proto.IsType(EItemType.USE) && proto.Subtype is Potions.USE_POTION or
        Potions.USE_POTION_NODELAY or ItemUseHandler.USE_ABILITY_UP or ItemUseHandler.USE_AFFECT or ItemUseHandler.USE_CURE_POISON;

    /// <summary>The item may go to this cell of the belt's bag: the cell is open and the item is of a kind that goes in. Not whether it is empty</summary>
    internal bool BeltTakes(ItemInstance item, ushort position)
    {
        var cell = (int)(position - Belts.BagStart);
        if (!Bag.IsBeltCell(position) || Inventory.EquipmentWindow.GetItem(EquipmentSlot.BELT) is not { } belt) return false;
        var open = BeltCellsOpenedBy(_itemManager.GetItem(belt.ItemId));
        return Array.IndexOf(BeltOpenOrder, cell, 0, open) >= 0 && _itemManager.GetItem(item.ItemId) is { } proto && GoesInABelt(proto);
    }

    /// <summary>Every cell that holds something stays open with <paramref name="next"/> in place of the worn belt (null: with none)</summary>
    internal bool BeltKeepsAll(ItemData? next)
    {
        var cells = ((Equipment)Inventory.EquipmentWindow).Belt;
        var open = BeltCellsOpenedBy(next);
        for (var i = open; i < BeltOpenOrder.Length; i++)
        {
            if (cells[BeltOpenOrder[i]] is not null) return false;
        }

        return true;
    }
}

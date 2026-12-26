using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;

namespace Pallasite.API;

public interface IEquipment
{
    uint Owner { get; }
    ItemInstance? Body { get; }
    ItemInstance? Head { get; }
    ItemInstance? Shoes { get; }
    ItemInstance? Bracelet { get; }
    ItemInstance? Weapon { get; }
    ItemInstance? Necklace { get; }
    ItemInstance? Earrings { get; }
    ItemInstance? Shield { get; }
    ItemInstance? Costume { get; }
    ItemInstance? Hair { get; }
    ItemInstance? CostumeWeapon { get; }
    ItemInstance? Sash { get; }

    /// <summary>The worn arrows (slot 9, <see cref="EquipmentSlot.ARROW"/>) a bow shoots</summary>
    ItemInstance? Arrow { get; }

    /// <summary>The two special places (slots 7 and 8, <see cref="EquipmentSlot.UNIQUE1"/> and <see cref="EquipmentSlot.UNIQUE2"/>): rings, gloves, coins; equal places</summary>
    ItemInstance? Unique1 { get; }
    ItemInstance? Unique2 { get; }
    bool SetItem(ItemInstance item);
    bool SetItem(ItemInstance item, ushort position);
    ItemInstance? GetItem(EquipmentSlot slot);
    ItemInstance? GetItem(ushort position);
    bool RemoveItem(ItemInstance item);
    void Send(IPlayerEntity player);
    bool IsSuitable(IItemManager itemManager, ItemInstance item, ushort position);
    long GetWearPosition(IItemManager itemManager, uint itemId);
}
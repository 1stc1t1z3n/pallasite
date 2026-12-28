using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;

namespace Pallasite.Game.PlayerUtils;

public class Equipment : IEquipment
{
    public uint Owner { get; }
    public ItemInstance? Body { get; private set; }
    public ItemInstance? Head { get; private set; }
    public ItemInstance? Shoes { get; private set; }
    public ItemInstance? Bracelet { get; private set; }
    public ItemInstance? Weapon { get; private set; }
    public ItemInstance? Necklace { get; private set; }
    public ItemInstance? Earrings { get; private set; }
    public ItemInstance? Shield { get; private set; }
    public ItemInstance? Costume { get; private set; }
    public ItemInstance? Hair { get; private set; }
    public ItemInstance? CostumeWeapon { get; private set; }
    public ItemInstance? Sash { get; private set; }
    public ItemInstance? Arrow { get; private set; }
    public ItemInstance? Unique1 { get; private set; }
    public ItemInstance? Unique2 { get; private set; }

    private long _offset;

    /// <summary>Told at every write of a place (<see cref="Inventory.Written"/>)</summary>
    internal Action? Written { get; init; }

    public Equipment(uint owner, long offset)
    {
        Owner = owner;
        _offset = offset;
    }

    public bool SetItem(ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return SetItem(item, (ushort)item.Position);
    }

    public bool SetItem(ItemInstance item, ushort position)
    {
        Written?.Invoke(); // before the write: the tick looks after this is over
        switch ((EquipmentSlot)(position - _offset))
        {
            case EquipmentSlot.BODY:
                Body = item;
                return true;
            case EquipmentSlot.HEAD:
                Head = item;
                return true;
            case EquipmentSlot.SHOES:
                Shoes = item;
                return true;
            case EquipmentSlot.BRACELET:
                Bracelet = item;
                return true;
            case EquipmentSlot.WEAPON:
                Weapon = item;
                return true;
            case EquipmentSlot.NECKLACE:
                Necklace = item;
                return true;
            case EquipmentSlot.EARRING:
                Earrings = item;
                return true;
            case EquipmentSlot.SHIELD:
                Shield = item;
                return true;
            case EquipmentSlot.COSTUME:
                Costume = item;
                return true;
            case EquipmentSlot.HAIR:
                Hair = item;
                return true;
            case EquipmentSlot.COSTUME_WEAPON:
                CostumeWeapon = item;
                return true;
            case EquipmentSlot.COSTUME_SASH:
                Sash = item;
                return true;
            case EquipmentSlot.ARROW:
                Arrow = item;
                return true;
            case EquipmentSlot.UNIQUE1:
                Unique1 = item;
                return true;
            case EquipmentSlot.UNIQUE2:
                Unique2 = item;
                return true;
        }

        return false;
    }

    public ItemInstance? GetItem(EquipmentSlot slot)
    {
        switch (slot)
        {
            case EquipmentSlot.BODY:
                return Body;
            case EquipmentSlot.HEAD:
                return Head;
            case EquipmentSlot.SHOES:
                return Shoes;
            case EquipmentSlot.BRACELET:
                return Bracelet;
            case EquipmentSlot.WEAPON:
                return Weapon;
            case EquipmentSlot.NECKLACE:
                return Necklace;
            case EquipmentSlot.EARRING:
                return Earrings;
            case EquipmentSlot.SHIELD:
                return Shield;
            case EquipmentSlot.COSTUME:
                return Costume;
            case EquipmentSlot.HAIR:
                return Hair;
            case EquipmentSlot.COSTUME_WEAPON:
                return CostumeWeapon;
            case EquipmentSlot.COSTUME_SASH:
                return Sash;
            case EquipmentSlot.ARROW:
                return Arrow;
            case EquipmentSlot.UNIQUE1:
                return Unique1;
            case EquipmentSlot.UNIQUE2:
                return Unique2;
        }

        return null;
    }

    public ItemInstance? GetItem(ushort position)
    {
        return GetItem((EquipmentSlot)(position - _offset));
    }

    public bool RemoveItem(ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Written?.Invoke();
        switch ((EquipmentSlot)(item.Position - _offset))
        {
            case EquipmentSlot.BODY:
                Body = null;
                return true;
            case EquipmentSlot.HEAD:
                Head = null;
                return true;
            case EquipmentSlot.SHOES:
                Shoes = null;
                return true;
            case EquipmentSlot.BRACELET:
                Bracelet = null;
                return true;
            case EquipmentSlot.WEAPON:
                Weapon = null;
                return true;
            case EquipmentSlot.NECKLACE:
                Necklace = null;
                return true;
            case EquipmentSlot.EARRING:
                Earrings = null;
                return true;
            case EquipmentSlot.SHIELD:
                Shield = null;
                return true;
            case EquipmentSlot.COSTUME:
                Costume = null;
                return true;
            case EquipmentSlot.HAIR:
                Hair = null;
                return true;
            case EquipmentSlot.COSTUME_WEAPON:
                CostumeWeapon = null;
                return true;
            case EquipmentSlot.COSTUME_SASH:
                Sash = null;
                return true;
            case EquipmentSlot.ARROW:
                Arrow = null;
                return true;
            case EquipmentSlot.UNIQUE1:
                Unique1 = null;
                return true;
            case EquipmentSlot.UNIQUE2:
                Unique2 = null;
                return true;
        }

        return false;
    }

    public void Send(IPlayerEntity player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (Body is not null)
        {
            player.SendItem(Body);
        }

        if (Head is not null)
        {
            player.SendItem(Head);
        }

        if (Shoes is not null)
        {
            player.SendItem(Shoes);
        }

        if (Bracelet is not null)
        {
            player.SendItem(Bracelet);
        }

        if (Weapon is not null)
        {
            player.SendItem(Weapon);
        }

        if (Necklace is not null)
        {
            player.SendItem(Necklace);
        }

        if (Earrings is not null)
        {
            player.SendItem(Earrings);
        }

        if (Shield is not null)
        {
            player.SendItem(Shield);
        }

        if (Costume is not null)
        {
            player.SendItem(Costume);
        }

        if (Hair is not null)
        {
            player.SendItem(Hair);
        }

        if (CostumeWeapon is not null)
        {
            player.SendItem(CostumeWeapon);
        }

        if (Sash is not null)
        {
            player.SendItem(Sash);
        }

        if (Arrow is not null)
        {
            player.SendItem(Arrow);
        }

        if (Unique1 is not null)
        {
            player.SendItem(Unique1);
        }

        if (Unique2 is not null)
        {
            player.SendItem(Unique2);
        }
    }

    public bool IsSuitable(IItemManager itemManager, ItemInstance item, ushort position)
    {
        ArgumentNullException.ThrowIfNull(itemManager);
        ArgumentNullException.ThrowIfNull(item);
        var proto = itemManager.GetItem(item.ItemId);
        if (proto is null)
        {
            return false;
        }

        var wearFlags = (EWearFlags)proto.WearFlags;

        switch ((EquipmentSlot)(position - _offset))
        {
            case EquipmentSlot.BODY:
                return (wearFlags & EWearFlags.BODY) == EWearFlags.BODY;
            case EquipmentSlot.HEAD:
                return (wearFlags & EWearFlags.HEAD) == EWearFlags.HEAD;
            case EquipmentSlot.SHOES:
                return (wearFlags & EWearFlags.SHOES) == EWearFlags.SHOES;
            case EquipmentSlot.BRACELET:
                return (wearFlags & EWearFlags.BRACELET) == EWearFlags.BRACELET;
            case EquipmentSlot.WEAPON:
                return (wearFlags & EWearFlags.WEAPON) == EWearFlags.WEAPON;
            case EquipmentSlot.NECKLACE:
                return (wearFlags & EWearFlags.NECKLACE) == EWearFlags.NECKLACE;
            case EquipmentSlot.EARRING:
                return (wearFlags & EWearFlags.EARRINGS) == EWearFlags.EARRINGS;
            case EquipmentSlot.SHIELD:
                return (wearFlags & EWearFlags.SHIELD) == EWearFlags.SHIELD;
            case EquipmentSlot.ARROW:
                return (wearFlags & EWearFlags.ARROW) == EWearFlags.ARROW;
            case EquipmentSlot.UNIQUE1:
            case EquipmentSlot.UNIQUE2:
                return (wearFlags & EWearFlags.UNIQUE) == EWearFlags.UNIQUE && proto.IsType(EItemType.UNIQUE);
            case EquipmentSlot.COSTUME:
                return proto.IsType(EItemType.COSTUME) && proto.IsSubtype(EItemSubtype.COSTUME_BODY);
            case EquipmentSlot.HAIR:
                return proto.IsType(EItemType.COSTUME) && proto.IsSubtype(EItemSubtype.COSTUME_HAIR);
            case EquipmentSlot.COSTUME_WEAPON:
                return proto.IsType(EItemType.COSTUME) && proto.IsSubtype(EItemSubtype.COSTUME_WEAPON);
            case EquipmentSlot.COSTUME_SASH:
                return proto.IsType(EItemType.COSTUME) && proto.IsSubtype(EItemSubtype.COSTUME_SASH);
            default:
                return false;
        }
    }

    public long GetWearPosition(IItemManager itemManager, uint itemId)
    {
        ArgumentNullException.ThrowIfNull(itemManager);
        var proto = itemManager.GetItem(itemId);
        if (proto is null)
        {
            return _offset + (ushort)EquipmentSlot.BODY;
        }

        var slot = proto.GetWearSlot()!.Value;
        // both special places are equal: the first if it is empty, otherwise the second (a third item swaps with the second)
        if (slot == EquipmentSlot.UNIQUE1 && Unique1 is not null) slot = EquipmentSlot.UNIQUE2;
        return (long)slot + _offset;
    }
}
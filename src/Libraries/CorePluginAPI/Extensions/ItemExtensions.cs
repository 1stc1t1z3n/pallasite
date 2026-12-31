using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;

namespace Pallasite.API.Extensions;

public static class ItemExtensions
{
    /// <summary>What a bound item refuses on top of its table: giving, dropping, selling, the storage and a private shop</summary>
    private const EAntiFlags BoundRefuses = EAntiFlags.GIVE | EAntiFlags.DROP | EAntiFlags.SELL | EAntiFlags.SAFEBOX | EAntiFlags.MYSHOP;

    /// <summary>
    /// The anti flags the client is shown for this very item: the table's, plus those a bound item adds. The same bits as the table's
    /// (TPacketGCItemSet.anti_flags), so a client that reads them needs nothing new.
    /// </summary>
    public static uint AntiFlagsOnTheWire(this ItemInstance item, ItemData? proto)
    {
        ArgumentNullException.ThrowIfNull(item);
        return (proto?.AntiFlags ?? 0) | (item.Bound ? (uint)BoundRefuses : 0);
    }

    extension(ItemData item)
    {
        public uint MinWeaponBaseDamage => (uint)item.Values[3];
        public uint MaxWeaponBaseDamage => (uint)item.Values[4];
        public uint MinMagicWeaponBaseDamage => (uint)item.Values[1];
        public uint MaxMagicWeaponBaseDamage => (uint)item.Values[2];

        /// <summary>
        /// Weapon damage added additionally to the base damage
        /// </summary>
        /// <returns></returns>
        public uint AdditionalWeaponDamage => (uint)item.Values[5];

        public uint MinWeaponDamage => item.MinWeaponBaseDamage + item.AdditionalWeaponDamage;
        public uint MaxWeaponDamage => item.MaxWeaponBaseDamage + item.AdditionalWeaponDamage;
        public uint MinMagicWeaponDamage => item.MinMagicWeaponBaseDamage + item.AdditionalWeaponDamage;
        public uint MaxMagicWeaponDamage => item.MaxMagicWeaponBaseDamage + item.AdditionalWeaponDamage;

        public int GetApplyValue(EApplyType type)
        {
            var apply = item.Applies.FirstOrDefault(x => (EApplyType)x.Type == type);

            return (int)(apply?.Value ?? 0);
        }

        public bool IsType(EItemType type)
        {
            return (EItemType)item.Type == type;
        }

        public bool IsSubtype(EItemSubtype subtype)
        {
            return (EItemSubtype)item.Subtype == subtype;
        }

        public EquipmentSlot? GetWearSlot()
        {
            if (item.IsType(EItemType.COSTUME))
            {
                if (item.IsSubtype(EItemSubtype.COSTUME_BODY))
                {
                    return EquipmentSlot.COSTUME;
                }

                if (item.IsSubtype(EItemSubtype.COSTUME_HAIR))
                {
                    return EquipmentSlot.HAIR;
                }

                if (item.IsSubtype(EItemSubtype.COSTUME_WEAPON))
                {
                    return EquipmentSlot.COSTUME_WEAPON;
                }

                if (item.IsSubtype(EItemSubtype.COSTUME_SASH))
                {
                    return EquipmentSlot.COSTUME_SASH;
                }
            }

            return ((EWearFlags)item.WearFlags).GetWearSlot();
        }
    }

    extension(IItemManager itemManager)
    {
        public EquipmentSlot? GetWearSlot(uint itemId)
        {
            var proto = itemManager.GetItem(itemId);
            if (proto is null)
            {
                return null;
            }

            return proto.GetWearSlot();
        }
    }

    private static EquipmentSlot? GetWearSlot(this EWearFlags wearFlags)
    {
        if ((wearFlags & EWearFlags.BELT) == EWearFlags.BELT)
        {
            return EquipmentSlot.BELT;
        }

        if ((wearFlags & EWearFlags.HEAD) == EWearFlags.HEAD)
        {
            return EquipmentSlot.HEAD;
        }

        if ((wearFlags & EWearFlags.SHOES) == EWearFlags.SHOES)
        {
            return EquipmentSlot.SHOES;
        }

        if ((wearFlags & EWearFlags.BRACELET) == EWearFlags.BRACELET)
        {
            return EquipmentSlot.BRACELET;
        }

        if ((wearFlags & EWearFlags.WEAPON) == EWearFlags.WEAPON)
        {
            return EquipmentSlot.WEAPON;
        }

        if ((wearFlags & EWearFlags.NECKLACE) == EWearFlags.NECKLACE)
        {
            return EquipmentSlot.NECKLACE;
        }

        if ((wearFlags & EWearFlags.EARRINGS) == EWearFlags.EARRINGS)
        {
            return EquipmentSlot.EARRING;
        }

        if ((wearFlags & EWearFlags.BODY) == EWearFlags.BODY)
        {
            return EquipmentSlot.BODY;
        }

        if ((wearFlags & EWearFlags.SHIELD) == EWearFlags.SHIELD)
        {
            return EquipmentSlot.SHIELD;
        }

        if ((wearFlags & EWearFlags.ARROW) == EWearFlags.ARROW)
        {
            return EquipmentSlot.ARROW;
        }

        // a special item (the type is checked where it is worn): the first of the two special places; the equipment window picks the second when this one is taken
        if ((wearFlags & EWearFlags.UNIQUE) == EWearFlags.UNIQUE)
        {
            return EquipmentSlot.UNIQUE1;
        }

        // Unknown wear flags: not equippable (avoid crashing the packet handler on odd protos)
        return null;
    }

    extension(IItemRepository repository)
    {
        public async Task<ItemInstance?> GetItemAsync(ICacheManager cacheManager,
            Guid id)
        {
            ArgumentNullException.ThrowIfNull(cacheManager);
            var key = "item:" + id;

            if (await cacheManager.Server.ExistsAsync(key) > 0)
            {
                try
                {
                    return await cacheManager.Server.GetAsync<ItemInstance>(key);
                }
                catch (Exception) // stale or corrupt cache entry: evict and re-populate from DB
                {
                    await cacheManager.Server.DelAsync(key);
                }
            }

            var item = await repository.GetItemAsync(id);
            if (item is not null)
            {
                await cacheManager.Server.SetAsync(key, item);
            }

            return item;
        }
    }

    extension(ItemInstance item)
    {
        public async Task<bool> DestroyAsync(ICacheManager cacheManager, IItemRepository? itemRepository = null)
        {
            ArgumentNullException.ThrowIfNull(cacheManager);
            var key = "item:" + item.Id;

            // The database first: login rebuilds the inventory from it, and if it throws nothing changed yet.
            if (itemRepository is not null)
            {
                await itemRepository.DeleteItemAsync(item);
            }

            var removedFromCache = await cacheManager.Server.DelAsync(key) != 0;

            // Without the database delete the item only disappears from Redis and comes back on next login.
            return itemRepository is not null || removedFromCache;
        }

        public Task PersistAsync(IItemRepository itemRepository)
        {
            ArgumentNullException.ThrowIfNull(itemRepository);
            return itemRepository.SaveItemAsync(item);
        }

        /// <summary>
        /// Sets the item position, window, and owner, persists the item and removes its cache entry (the write-behind
        /// queue writes it again after the commit)
        /// </summary>
        public async Task SetAsync(ICacheManager cacheManager, uint owner, WindowType window,
            uint pos, IItemRepository itemRepository)
        {
            ArgumentNullException.ThrowIfNull(cacheManager);
            ArgumentNullException.ThrowIfNull(itemRepository);
            var previousOwner = item.PlayerId;
            var previousWindow = item.Window;
            var previousPosition = item.Position;

            item.PlayerId = owner;
            item.Window = window;
            item.Position = pos;
            try
            {
                await itemRepository.SaveItemToDatabaseAsync(item);
            }
            catch
            {
                // nothing was written, so the item stays where it was (callers check this)
                item.PlayerId = previousOwner;
                item.Window = previousWindow;
                item.Position = previousPosition;
                throw;
            }

            // Removed, never written: inside a write unit the row is not committed yet, and a cache ahead of the
            // database is what the next login would load. The write-behind queue caches the row after the commit.
            await cacheManager.Server.DelAsync("item:" + item.Id);
        }
    }
}
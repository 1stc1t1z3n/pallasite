using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;

namespace Pallasite.Game.World.Entities;

/// <summary>What a dungeon takes at its entry (docs/design/dungeons/dungeon-pieces.md, P13). All on the tick</summary>
public partial class PlayerEntity
{
    /// <summary>A stack of the bag that may be spent: not worn, not a key, not in a trade, a shop, the sash window or a move under way, not expired</summary>
    private bool Spendable(ItemInstance item, uint vnum) =>
        item.ItemId == vnum && item.Window == WindowType.INVENTORY && item.Position < Inventory.Size && !IsHeld(item);

    internal int SpendableOf(uint vnum)
    {
        var count = 0;
        foreach (var item in Inventory.Items)
        {
            if (Spendable(item, vnum)) count += item.Count;
        }

        return count;
    }

    /// <summary>
    /// Uses up <paramref name="count"/> of <paramref name="vnum"/> (the caller saw that there are so many). Memory and client now, the rows queued:
    /// inside a write unit they go with it. No wait, so nothing happens between the check and the taking
    /// </summary>
    /// <returns>How many it took: less than <paramref name="count"/> only if there were not so many</returns>
    internal int Spend(uint vnum, int count)
    {
        var wanted = count;
        using var move = MoveScope.Begin(MoveReason.Used);
        foreach (var item in Inventory.Items.Where(i => Spendable(i, vnum)).ToList())
        {
            if (count <= 0) break;
            var take = (byte)Math.Min(count, item.Count);
            count -= take;
            TakeFrom(item, take);
        }

        return wanted - count;
    }

    /// <summary>May one of this very stack be spent: in the bag and free (<see cref="Spend"/>)</summary>
    internal bool MaySpend(ItemInstance item) => Inventory.Items.Contains(item) && Spendable(item, item.ItemId);

    /// <summary>Spends one of this very stack. False, and nothing changes: it may not be spent</summary>
    internal bool SpendOne(ItemInstance item)
    {
        if (!MaySpend(item)) return false;
        using var move = MoveScope.Begin(MoveReason.Used);
        TakeFrom(item, 1);
        return true;
    }

    private void TakeFrom(ItemInstance item, byte take)
    {
        if (take == item.Count)
        {
            var cell = (ushort)item.Position;
            RemoveItem(item);
            this.SendRemoveItem(item.Window, cell);
            QueueItemDelete(item);
            _ = item.DestroyAsync(_cacheManager); // the cache entry only: the row is in the queue
        }
        else
        {
            item.Count -= take;
            this.SendItem(item);
            QueueItem(item);
            _ = ForgetCachedItemAsync(item);
        }
    }
}

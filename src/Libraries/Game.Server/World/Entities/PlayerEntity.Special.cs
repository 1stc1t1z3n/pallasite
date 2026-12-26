using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

// The two special equipment places (docs/design/special-slots.md): what may be put on, and the time of the items that run out
public partial class PlayerEntity
{
    /// <summary>He wears the item that makes the rank rise faster by kill (<see cref="SpecialItemsOptions.AlignmentByKillItem"/>)</summary>
    internal bool WearsTheFasterByKillItem => HasUniqueItemEquipped(_special.AlignmentByKillItem);

    private static readonly EquipmentSlot[] SpecialSlots = [EquipmentSlot.UNIQUE1, EquipmentSlot.UNIQUE2];

    /// <summary>The time clocks of a special item, by its data (the original's rule): value 0 is the time, value 2 tells which clock</summary>
    private enum SpecialClock
    {
        None,

        /// <summary>Minutes of wearing: the minutes left are in socket 2, the seconds counted of the running minute in socket 1</summary>
        Wear,

        /// <summary>Real time from the creation: the end (unix seconds) is in socket 2, in the bag, in the storage and offline</summary>
        Real,
    }

    private static SpecialClock ClockOf(ItemData proto) =>
        !proto.IsType(EItemType.UNIQUE) || proto.Values.Length < 3 || proto.Values[0] <= 0 ? SpecialClock.None
        : proto.Values[2] == 0 ? SpecialClock.Wear : SpecialClock.Real;

    /// <summary>
    /// Why this special item may not be put on now, or null. <paramref name="swapped"/> is the one a third item would swap out (the second place):
    /// it does not count against the new one. Taking off is never refused here
    /// </summary>
    internal Text? WhyNotWearSpecial(ItemInstance item) => _itemManager.GetItem(item.ItemId) is { } proto ? WhyNotWearSpecial(item, proto) : null;

    /// <inheritdoc cref="WhyNotWearSpecial(ItemInstance)"/>
    internal Text? WhyNotWearSpecial(ItemInstance item, ItemData proto)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(proto);
        if (!proto.IsType(EItemType.UNIQUE) || ((EWearFlags)proto.WearFlags & EWearFlags.UNIQUE) == 0) return null;
        if (HitClock - _lastAttackAt < TimeSpan.FromMilliseconds(_special.PutOnAfterAttackMs)) return Texts.Items.SpecialNotAfterAttack;
        var equipment = Inventory.EquipmentWindow;
        // both places full: the new one takes the place of the second, which does not count
        var swapped = equipment.Unique1 is not null && equipment.Unique2 is not null && !ReferenceEquals(item, equipment.Unique1) && !ReferenceEquals(item, equipment.Unique2)
            ? equipment.Unique2 : null;
        foreach (var slot in SpecialSlots)
        {
            var other = equipment.GetItem(slot);
            if (other is null || ReferenceEquals(other, item) || ReferenceEquals(other, swapped)) continue;
            if (other.ItemId == item.ItemId) return Texts.Items.SpecialSame;
            if (_special.Excludes(other.ItemId, item.ItemId)) return Texts.Items.SpecialSameKind;
        }

        return null;
    }

    // ---- the time ----

    private TimeSpan _wearCountedAt = Never;
    private HashSet<Guid>? _warned;
    private long _wearSavedAt;

    /// <summary>
    /// Every second, on the tick: the time worn of the special items on the wearing clock (only here, so only while worn and in the game). A minute is taken at every
    /// 60 seconds; the client is told once a minute, the player five minutes before the end, and the item goes when it reaches 0. Nothing is saved here
    /// except every <see cref="SpecialItemsOptions.SaveMinutes"/> minutes, and at every exit (<see cref="SaveWornTimes"/>).
    /// </summary>
    private void TickWornTime()
    {
        var now = HitClock;
        if (_wearCountedAt == Never) _wearCountedAt = now;
        var seconds = (int)(now - _wearCountedAt).TotalSeconds;
        if (seconds <= 0) return;
        _wearCountedAt += TimeSpan.FromSeconds(seconds); // the part of a second stays for the next time
        var equipment = Inventory.EquipmentWindow;
        for (var i = 0; i < SpecialSlots.Length; i++)
        {
            if (equipment.GetItem(SpecialSlots[i]) is not { } item || _expiring.Contains(item)) continue;
            if (_itemManager.GetItem(item.ItemId) is not { } proto || ClockOf(proto) != SpecialClock.Wear) continue;
            var sockets = item.Sockets;
            if (sockets[2] <= 0) sockets[2] = proto.Values[0]; // made before the time was written
            sockets[1] += seconds;
            var minutes = sockets[1] / 60;
            if (minutes == 0) continue;
            sockets[1] -= minutes * 60;
            sockets[2] = Math.Max(0, sockets[2] - minutes);
            if (sockets[2] == 0)
            {
                End(item, proto);
                continue;
            }

            this.SendItem(item);
            if (_special.WarnMinutes > 0 && sockets[2] <= _special.WarnMinutes && Warned(item)) this.SendText(Texts.Items.SpecialAboutToEnd, NameOf(proto), sockets[2]);
        }

        var unix = _time.GetUtcNow().ToUnixTimeSeconds();
        if (unix - _wearSavedAt >= _special.SaveMinutes * 60L)
        {
            _wearSavedAt = unix;
            SaveWornTimes();
        }
    }

    /// <summary>Queues the rows of the special items that count wearing time (the time left and the seconds of the minute): in the unit of the logout, when one is taken off, at an interval</summary>
    internal void SaveWornTimes()
    {
        var equipment = Inventory.EquipmentWindow;
        for (var i = 0; i < SpecialSlots.Length; i++)
        {
            if (equipment.GetItem(SpecialSlots[i]) is { } item && !_expiring.Contains(item) && _itemManager.GetItem(item.ItemId) is { } proto && ClockOf(proto) == SpecialClock.Wear)
            {
                QueueItem(item);
            }
        }
    }

    /// <summary>The five minutes before: true the first time for this item (one line, not one at every minute)</summary>
    private bool Warned(ItemInstance item) => (_warned ??= []).Add(item.Id);

    private static string NameOf(ItemData proto) => proto.TranslatedName.Length > 0 ? proto.TranslatedName : proto.Name;

    /// <summary>The clock of a real-time item (in the bag or worn): its end is written at the first look, it runs out past it. Returns true when it handled the item</summary>
    private bool CheckRealTimeSpecial(ItemInstance item, ItemData proto, long now)
    {
        if (ClockOf(proto) != SpecialClock.Real) return false;
        var sockets = item.Sockets;
        if (sockets[2] == 0)
        {
            sockets[2] = (int)Math.Min(int.MaxValue, now + proto.Values[0]);
            if (!_deadLettered) _writeBehind?.SaveItem(item, _session);
            this.SendItem(item);
        }
        else if (now > sockets[2])
        {
            End(item, proto);
        }
        else if (_special.WarnMinutes > 0 && sockets[2] - now <= _special.WarnMinutes * 60L && Warned(item))
        {
            this.SendText(Texts.Items.SpecialAboutToEnd, NameOf(proto), (int)((sockets[2] - now + 59) / 60));
        }

        return true;
    }

    /// <summary>A special item whose time has ended: the player is told, the row is deleted and the item leaves the slot or the bag (the way of every item that expires)</summary>
    private void End(ItemInstance item, ItemData proto)
    {
        if (_expiring.Contains(item) || Bag.IsBusy(item)) return;
        this.SendText(Texts.Items.SpecialEnded, NameOf(proto));
        _expiring.Add(item);
        Bag.Mark(item);
        ExpiryInFlight = ExpireAsync(item);
    }

    /// <summary>The end of a special item's time is past (the same words as <see cref="IsExpired"/>): a wearing clock at 0, a real-time one past its date</summary>
    private bool SpecialEnded(ItemInstance item, ItemData proto) => ClockOf(proto) switch
    {
        SpecialClock.Real => item.Sockets[2] != 0 && _time.GetUtcNow().ToUnixTimeSeconds() > item.Sockets[2],
        _ => false,
    };
}

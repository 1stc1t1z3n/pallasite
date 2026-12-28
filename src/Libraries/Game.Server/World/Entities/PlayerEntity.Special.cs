using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.Core.Event;
using Pallasite.Game.Persistence;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence.Entities;

namespace Pallasite.Game.World.Entities;

// The two special equipment places (docs/design/special-slots.md): what may be put on, and the time of the items that run out
public partial class PlayerEntity
{
    private SpecialGains _specialGains;

    /// <summary>
    /// The third hand: the yang of a kill (all its piles in one amount) goes straight to the purse, in one write, the way picking a pile up does (the higher yang is committed
    /// before it counts). False when it cannot (no third hand, a yang unit of the market in flight, the limit of the purse, a player that was refused a write): the caller
    /// leaves the piles on the ground. The call is on the tick; the commit is awaited without blocking it, a yang unit is open meanwhile (the snapshots wait and a logout
    /// waits for it, <see cref="YangSettledAsync"/>), and what comes after the await is posted back to the tick through the event queue. Refused: the yang is taken
    /// back and <paramref name="refused"/> runs on the tick (the piles fall to the ground). A failure of another kind is logged and the outcome is treated as unknown
    /// (nothing of this player is written again in this session, as for the market). The write queue commits in batches (one transaction, up to 256 changes,
    /// the last write of a player wins): the commit of a kill is written with whatever else was queued, and a refused batch refuses all of it, by the usual dead-letter rule.
    /// </summary>
    internal bool TryTakeYangAtOnce(uint amount, Action? refused = null)
    {
        if (!_specialGains.ThirdHand || amount == 0 || !CanReceiveReward || YangBusy || _deadLettered || _yangUnknown || _handedOver ||
            YangLimit.RefusesAdding(GetPoint(EPoint.GOLD), amount) || _scope.ServiceProvider.GetService<EventSystem>() is not { } events) return false;
        var gold = GetPoint(EPoint.GOLD);
        var added = Math.Min(amount, uint.MaxValue - gold);
        BeginYang(); // before the gold changes: no snapshot is written in between
        SetPoint(EPoint.GOLD, gold + added);
        GameEventManager.RunWithoutWaiting(CommitYangAsync(events, added, refused), _logger);
        return true;
    }

    private async Task CommitYangAsync(EventSystem events, uint added, Action? refused)
    {
        var (committed, unknown) = (false, false);
        Exception? failure = null;
        try
        {
            using var move = MoveScope.Begin(MoveReason.YangPickedUp);
            SyncRow();
            if (_writeBehind is not null) await _writeBehind.SavePlayerCommittedAsync(Player, _session);
            committed = true;
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
        {
            // refused: nobody has it
        }
        catch (Exception e)
        {
            (unknown, failure) = (true, e); // the database may or may not have it
        }

        // this part may be on another thread: the tick does it (the event queue is the one thing that is safe to ask from there)
        events.EnqueueEvent(() =>
        {
            try
            {
                if (committed) this.SendPointChange(EPoint.GOLD, added); // told as yang picked up from the ground
                else if (!unknown)
                {
                    SetPoint(EPoint.GOLD, GetPoint(EPoint.GOLD) - Math.Min(added, GetPoint(EPoint.GOLD)));
                    refused?.Invoke(); // the yang falls to the ground, as it does without the third hand
                }
            }
            catch (Exception e)
            {
                _logger.LogWarning(e, "The yang of a kill could not be given back (the map or the player is gone)"); // nothing thrown on the tick
            }
            finally
            {
                EndYang(unknown);
            }

            return TimeSpan.Zero;
        }, TimeSpan.Zero);
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure); // seen by RunWithoutWaiting
    }

    /// <summary>What the two worn special items give, as of the last change of the equipment</summary>
    SpecialGains IHasSpecialGains.SpecialGains => _specialGains;

    /// <summary>He wears the third hand: the kill asks before it makes anything to hand over</summary>
    internal bool HasThirdHand => _specialGains.ThirdHand;

    /// <summary>For tests: the gains as if the equipment gave them (the equipment itself gives them at its next change)</summary>
    internal void OverrideSpecialGains(SpecialGains gains) => _specialGains = gains;

    /// <summary>He wears the item that makes the negative rank recover faster by kill (the effect RankByKill)</summary>
    internal bool WearsTheFasterByKillItem => _specialGains.RankByKill;

    /// <summary>Works out what the items of the two special places give: one look at each place, at a change of the equipment</summary>
    private SpecialGains WornSpecialGains()
    {
        var gains = default(SpecialGains);
        var equipment = Inventory.EquipmentWindow;
        for (var i = 0; i < SpecialSlots.Length; i++)
        {
            if (equipment.GetItem(SpecialSlots[i]) is { } item && _special.Find(item.ItemId) is { } found) gains = gains.With(found.Effect, found.Percent);
        }

        return gains;
    }

    private static readonly EquipmentSlot[] SpecialSlots = [EquipmentSlot.UNIQUE1, EquipmentSlot.UNIQUE2];

    /// <summary>Socket 2 of a wearing-clock item whose time ran out: never 0, which a later session reads as "never written"</summary>
    internal const int EndedMark = -1;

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
        // the lovers' items go only on a married character; one who is wearing one when the marriage ends keeps it on, with no effect
        if (Marriage is not { State: MarriageState.Married } && _special.Find(item.ItemId) is { } kind &&
            default(SpecialGains).With(kind.Effect, kind.Percent).LoverItems != 0) return Texts.Marriage.OnlyMarried;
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
            if (sockets[2] < 0) continue; // ended: CheckRealTimeSpecial ends it at every second until it starts
            // 0 here means the item was made before its time was written. An item that ran out is never saved as 0, because a later session would read it as "never
            // written" and give the whole time again: it is saved as EndedMark (-1), which every session reads as ended
            if (sockets[2] == 0) sockets[2] = proto.Values[0];
            sockets[1] += seconds;
            var minutes = sockets[1] / 60;
            if (minutes == 0) continue;
            sockets[1] -= minutes * 60;
            sockets[2] = Math.Max(0, sockets[2] - minutes);
            if (sockets[2] == 0)
            {
                sockets[2] = EndedMark;
                End(item, proto); // busy: it stays at the mark and the next second tries again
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

    /// <summary>The clock of a real-time item (in the bag or worn): its end is written when it is made (<see cref="ItemManager.CreateItem"/>), at the first look only for an item made before; it runs out past it. Returns true when it handled the item</summary>
    private bool CheckRealTimeSpecial(ItemInstance item, ItemData proto, long now)
    {
        var clock = ClockOf(proto);
        if (clock == SpecialClock.Wear && item.Sockets[2] < 0)
        {
            End(item, proto); // the time ran out (it may have been busy then, or in an earlier session): every second until it goes
            return true;
        }

        if (clock != SpecialClock.Real) return false;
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
        SpecialClock.Wear => item.Sockets[2] < 0,
        _ => false,
    };
}

using Microsoft.Extensions.Logging;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Extensions;
using Pallasite.Game.Jewellery;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.World.Entities;

// Refined ore in jewellery (docs/design/items/ore-in-jewellery.md): the use of the diamond and the ore, the bonus of a worn piece and the clock of its ores.
public partial class PlayerEntity
{
    private static readonly EquipmentSlot[] JewellerySlots = [EquipmentSlot.BRACELET, EquipmentSlot.NECKLACE, EquipmentSlot.EARRING];

    // the piece whose clock runs in each of those places, and up to when its time is already taken off; the tick only
    private readonly ItemInstance?[] _oreWorn = new ItemInstance?[3];
    private readonly TimeSpan[] _oreSince = new TimeSpan[3];

    private HashSet<Guid>? _oddSockets; // warned about once

    /// <summary><see cref="JewelleryRules.Read"/>, with one warning for a piece whose values are not ours</summary>
    private (int Filled, int Open, int Left) OresOf(ItemInstance item)
    {
        if (!JewelleryRules.Read(item.Sockets, out var filled, out var open, out var left) && (_oddSockets ??= []).Add(item.Id))
        {
            _logger.LogWarning("Item {Item} ({Id}) has sockets {Filled}, {Open}, {Left}, which no diamond or ore wrote: read as none", item.ItemId, item.Id,
                item.Sockets[0], item.Sockets[1], item.Sockets[2]);
        }

        return (filled, open, left);
    }

    /// <summary>A diamond (a place opens or not) or an ore (it goes in or breaks) on a piece; either is used up. A refusal keeps it</summary>
    internal async Task UseOnJewelleryAsync(ItemInstance used, byte use, ItemInstance piece, ItemData pieceProto, JewelleryOres? ores)
    {
        var (filled, open, left) = JewelleryRules.Takes(pieceProto) ? OresOf(piece) : default;
        var diamond = use == JewelleryRules.UseOpenPlace;
        var refusal = !JewelleryRules.Takes(pieceProto) ? Texts.Jewellery.NotJewellery
            : piece.Position >= Inventory.Size ? Texts.Jewellery.TakeOffFirst
            // as with anything bound, it does not go into what can change hands: nothing in an upgrade says otherwise
            : used.Bound && !piece.Bound && (pieceProto.AntiFlags & WayOut.Trade) == 0 ? Texts.Jewellery.Bound
            : diamond ? open >= JewelleryRules.Places ? Texts.Jewellery.AllPlacesOpen : null
            : filled >= JewelleryRules.Places ? Texts.Jewellery.Full
            : filled >= open ? Texts.Jewellery.NoOpenPlace
            : ores?.Fits(used.ItemId, piece.ItemId) != true ? Texts.Jewellery.WrongOre
            : null;
        if (refusal is not null)
        {
            this.SendText(refusal);
            return;
        }

        var success = RollInclusive(1, 100) <= (diamond ? JewelleryRules.OpenChance : JewelleryRules.OreChance(filled + 1));
        var sockets = piece.Sockets;
        if (success)
        {
            sockets = diamond
                ? [filled, open + 1, left]
                : [filled + 1, open, JewelleryRules.Seconds(filled + 1)];
        }

        await RefineAsync([(used, (byte)1)], piece, 0, false, 0, (sockets, piece.Attributes), failed: !success);
        this.SendText(diamond
            ? success ? Texts.Jewellery.PlaceOpened : Texts.Jewellery.PlaceFailed
            : success ? Texts.Jewellery.OreIn : Texts.Jewellery.OreFailed);
    }

    /// <summary>The ores' part of a worn piece's bonuses: of its own fixed ones only, never of the added ones</summary>
    private void AddOreBonus(ItemInstance item, ItemData? proto)
    {
        if (!JewelleryRules.Takes(proto)) return;
        var filled = OresOf(item).Filled;
        if (filled == 0) return;
        foreach (var apply in proto!.Applies)
        {
            _equipmentBonus[apply.Type] += JewelleryRules.Extra((int)apply.Value, filled); // a skill apply is dropped with the rest of them
        }
    }

    /// <summary>A place of jewellery changed: what came off has its time taken (the started second whole), what went on starts counting</summary>
    private void CountOreSlot(EquipmentSlot slot, ItemInstance? item)
    {
        var i = Array.IndexOf(JewellerySlots, slot);
        if (i < 0 || ReferenceEquals(item, _oreWorn[i])) return;
        if (_oreWorn[i] is { } off) RunOres(off, (int)Math.Ceiling((HitClock - _oreSince[i]).TotalSeconds));
        _oreWorn[i] = item;
        _oreSince[i] = HitClock;
    }

    /// <summary>Every second, on the tick: the time worn comes off the newest ore in memory; the row is written only when an ore ends</summary>
    private void TickOreClocks()
    {
        var now = HitClock;
        var equipment = Inventory.EquipmentWindow;
        for (var i = 0; i < JewellerySlots.Length; i++)
        {
            var item = equipment.GetItem(JewellerySlots[i]);
            if (!ReferenceEquals(item, _oreWorn[i])) // put on by the load of the character: the clock starts here
            {
                (_oreWorn[i], _oreSince[i]) = (item, now);
                continue;
            }

            if (item is null || Bag.IsBusy(item)) continue;
            var seconds = (int)(now - _oreSince[i]).TotalSeconds;
            if (seconds <= 0) continue;
            _oreSince[i] += TimeSpan.FromSeconds(seconds); // the part of a second stays for the next time
            if (!RunOres(item, seconds)) continue;
            QueueItem(item);
            this.SendItem(item);
            RecalculateEquipmentBonus();
            this.SendPoints();
        }
    }

    /// <summary>Logout and map change: the time worn is taken and the rows go with the character's save</summary>
    internal void BookOreClocks()
    {
        for (var i = 0; i < JewellerySlots.Length; i++)
        {
            if (_oreWorn[i] is not { } item || !ReferenceEquals(item, Inventory.EquipmentWindow.GetItem(JewellerySlots[i]))) continue;
            var seconds = (int)Math.Ceiling((HitClock - _oreSince[i]).TotalSeconds);
            _oreSince[i] = HitClock;
            var had = OresOf(item).Filled;
            RunOres(item, seconds);
            if (had > 0) QueueItem(item);
        }
    }

    /// <summary>Takes <paramref name="seconds"/> off the ores of a piece; true when one of them ended</summary>
    private bool RunOres(ItemInstance item, int seconds)
    {
        var proto = _itemManager.GetItem(item.ItemId);
        if (seconds <= 0 || !JewelleryRules.Takes(proto)) return false;
        var (had, open, time) = OresOf(item);
        if (had == 0) return false;
        var sockets = item.Sockets;
        var (filled, left) = JewelleryRules.Run(had, time, seconds);
        (sockets[0], sockets[1], sockets[2]) = (filled, open, left);
        if (filled == had) return false;
        this.SendText(Texts.Jewellery.OreSpent, NameOf(proto!));
        return true;
    }
}

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.World.Entities;

// The items lost at death with a negative rank (CG-04, docs/design/combat/pvp-modes.md): the draw, the write and then the ground
public partial class PlayerEntity
{
    /// <summary>How far from the place of the death an item may lie, in each direction</summary>
    private const int DeathItemSpread = 140;

    /// <summary>What was held when he died, noted before the death closes the shop and the windows. Null: this death takes no item</summary>
    private HashSet<ItemInstance>? _heldAtDeath;

    /// <summary>The writes of the items lost that are not over, of every death; tests wait on it</summary>
    internal Task DeathItemsInFlight { get; private set; } = Task.CompletedTask;

    private DeathItemsOptions DeathItemRules => (_scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Death ?? new DeathOptions()).Items;

    /// <summary>First thing of a death: a trade closes, so what lay in it is drawn as the rest of the bag; what his own shop or a window holds is not lost</summary>
    private void NoteHeldAtDeath()
    {
        _heldAtDeath = null;
        if (RealShownAlignment >= 0) return;
        Trade?.Abort(this, TradeEnd.Died);
        _heldAtDeath = [.. Bag.ItemList.Concat(Worn()).Where(IsHeld)];
    }

    /// <summary>The real rank in the units of the bands: a cape hides it from the others, not from what a death takes</summary>
    private short RealShownAlignment => (short)(Player.Alignment / 10);

    private IEnumerable<ItemInstance> Worn()
    {
        foreach (var slot in WornSlots)
        {
            if (Inventory.EquipmentWindow.GetItem(slot) is { } item) yield return item;
        }
    }

    /// <summary>
    /// The death was one that counts (<see cref="Damage"/> decides): draws what is lost, takes it out of the bag and off the body in this same step, so no
    /// save, trade or second death finds it again, and queues the deletes. It lies on the ground only when the database has them. Tick
    /// </summary>
    private void LoseItemsAtDeath()
    {
        if (_heldAtDeath is not { } held) return;
        _heldAtDeath = null;
        var rules = DeathItemRules;
        if (!rules.Enabled || GetPoint(EPoint.LEVEL) < rules.MinLevel || rules.BandAt(RealShownAlignment) is not { } band || IsStaff) return;
        if (Map is not Map map) return;
        // a session that writes nothing more has nothing to lose: the next login reads the database
        if (_deadLettered || _handedOver || _yangUnknown || LeftTheGame || _writeBehind is { } queue && !(queue.Accepting && queue.IsCurrent(_session))) return;

        var worn = Worn().ToList();
        var lost = new List<ItemInstance>();
        var won = DrawLost(Bag.ItemList.ToList(), band.BagPercent, band.BagItems, lost);
        won |= DrawLost(worn, band.WornPercent, band.WornItems, lost);
        var guards = rules.GuardItemsInUse(_special.ClassicItems);
        if (won && worn.Find(i => guards.Contains(i.ItemId)) is { } guard) lost = [guard];
        lost.RemoveAll(i => held.Contains(i) || !MayFall(i));
        if (lost.Count == 0) return;

        foreach (var item in lost)
        {
            if (item.Position < Inventory.Size) ClearShortcutsOf((ushort)item.Position);
            RemoveItem(item);
            this.SendRemoveItem(item.Window, (ushort)item.Position);
        }

        var writing = LeaveOnGroundAsync(lost, map, PositionX, PositionY);
        DeathItemsInFlight = DeathItemsInFlight.IsCompleted ? writing : Task.WhenAll(DeathItemsInFlight, writing);
    }

    /// <summary>One roll: true when it is won, with 1 to <paramref name="most"/> of <paramref name="from"/> added, drawn without repeating. Reorders <paramref name="from"/></summary>
    private bool DrawLost(List<ItemInstance> from, double percent, int most, List<ItemInstance> lost)
    {
        if (from.Count == 0 || most <= 0 || RollInclusive(1, 10_000) > percent * 100) return false;
        var count = Math.Min(RollInclusive(1, most), from.Count);
        for (var i = 0; i < count; i++)
        {
            var pick = RollInclusive(i, from.Count - 1);
            (from[i], from[pick]) = (from[pick], from[i]);
            lost.Add(from[i]);
        }

        return true;
    }

    /// <summary>Neither bound, nor held, nor a quest's, nor refused by its table</summary>
    private bool MayFall(ItemInstance item) =>
        !item.Bound && !IsHeld(item) && !(IsWornBelt(item) && !BeltKeepsAll(null)) && _itemManager.GetItem(item.ItemId) is { } proto && !proto.IsType(EItemType.QUEST) &&
        (proto.AntiFlags & WayOut.Death) == 0;

    /// <summary>
    /// One unit deletes the rows, and then the items lie on the ground, also when the player has left meanwhile. A write that is refused, or whose outcome
    /// is not known, leaves nothing on the ground and ends the session: the next login has what the database has, so nothing is there twice
    /// </summary>
    private async Task LeaveOnGroundAsync(List<ItemInstance> lost, Map map, int x, int y)
    {
        var committing = false;
        try
        {
            _writeBehind?.DetachUnit(); // the blow may come from a flow with a unit of its own: this one answers for itself
            using var move = MoveScope.Begin(MoveReason.DroppedAtDeath);
            using var unit = BeginCommitUnit();
            // not QueueItemDelete: it skips a refused session in silence, and an empty unit would count as written
            foreach (var item in lost) _writeBehind?.DeleteItem(item.Id, Player.Id, _session);
            committing = true;
            await unit.CommitAsync();
        }
#pragma warning disable CA1031 // nobody awaits it: every failure ends here
        catch (Exception e)
#pragma warning restore CA1031
        {
            KnownNotWritten(e, committing, "loss of items at death"); // says so in the log when the outcome is not known
            AbortSession($"the {lost.Count} items lost at a death were not written ({e.GetType().Name})");
            return;
        }

        await Task.WhenAll(lost.Select(ForgetLostAsync)); // before the ground: whoever picks one up has its own entry
        for (var i = 0; i < lost.Count; i++)
        {
            var (atX, atY) = i == 0 ? (x, y) : (x + RollInclusive(-DeathItemSpread, DeathItemSpread), y + RollInclusive(-DeathItemSpread, DeathItemSpread));
            if (!map.IsPositionInside(atX, atY) || map.IsAttr(new Coordinates((uint)atX, (uint)atY), EMapAttributes.BLOCK | EMapAttributes.OBJECT)) (atX, atY) = (x, y);
            map.AddGroundItem(lost[i], atX, atY);
        }

        if (!IsGone) TellLost(lost);
    }

    private async Task ForgetLostAsync(ItemInstance item)
    {
        try
        {
            await item.DestroyAsync(_cacheManager);
        }
#pragma warning disable CA1031 // the row is gone: a cache that fails must not keep the item off the ground
        catch (Exception e)
#pragma warning restore CA1031
        {
            _logger.LogWarning(e, "The cache entry of the item {Id} lost at a death was not removed", item.Id);
        }
    }

    /// <summary>The names of what he lost, in as many lines as the chat needs</summary>
    private void TellLost(List<ItemInstance> lost)
    {
        var room = ChatOutcoming.MaxMessageLength - Texts.Combat.DeathItemsLost.Format(this.Language, "").Length;
        var line = "";
        foreach (var item in lost)
        {
            var name = _itemManager.GetItem(item.ItemId) is { } proto ? NameOf(proto) : Texts.Items.UnknownItem.Format(this.Language);
            if (item.Count > 1) name += $" x{item.Count}";
            if (line.Length > 0 && line.Length + 2 + name.Length > room)
            {
                this.SendText(Texts.Combat.DeathItemsLost, line);
                line = "";
            }

            line += line.Length == 0 ? name : ", " + name;
        }

        this.SendText(Texts.Combat.DeathItemsLost, line);
    }
}

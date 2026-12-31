using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Drops;

namespace Pallasite.Game.World.Entities;

// Boxes with prizes (S2-68, docs/design/items/item-boxes.md): one use of the box item, one write unit for the box that goes and what comes
// (items, yang, experience), all or nothing. Decided and changed in one step with no await, the way a quest reward is (Quest.CompleteAsync).
public partial class PlayerEntity
{
    /// <summary>What opening a box did</summary>
    internal enum BoxResult { Opened, NoSpace, TooMuchYang, Unavailable }

    /// <summary>The text of <see cref="BoxResult.Unavailable"/>: he is dead, or a reward, his yang or the box itself waits for a write</summary>
    internal Text WhyNoBox => Dead ? Texts.Refusal.Dead : Texts.Refusal.Pending;

    /// <summary>
    /// Opens <paramref name="box"/> (one of its stack) with its <paramref name="group"/>. Refused, with the box untouched, when there is
    /// no room for the result that needs the most room, or the most yang a result gives would take the player to the yang
    /// limit: both are asked before the roll, so a refused box cannot be opened again and again until a small prize falls. The room of the
    /// box itself is not counted. A refused database puts back every count, the box, the yang and the experience, and throws
    /// <see cref="DeadLetterException"/>; an unknown outcome ends the session (<see cref="WriteWasNotDone"/>).
    /// A chest also takes one of its <paramref name="key"/>, in the same unit.
    /// </summary>
    internal async Task<BoxResult> OpenBoxAsync(ItemInstance box, BoxGroup group, ItemInstance? key = null)
    {
        ArgumentNullException.ThrowIfNull(box);
        ArgumentNullException.ThrowIfNull(group);
        var bag = Bag;
        bool CanGo(ItemInstance item) => !IsHeld(item) && item.Window == WindowType.INVENTORY && item.Position < bag.Size &&
                                         ReferenceEquals(bag.GetItem((ushort)item.Position), item) && item.Count > 0;
        if (!CanReceiveReward || RewardPending || YangBusy || !CanGo(box) || key is not null && !CanGo(key))
        {
            return BoxResult.Unavailable;
        }

        int CellsOf(uint vnum) => Math.Max((int)(_itemManager.GetItem(vnum)?.Size ?? 1), 1);

        // the worst case first (the roll comes after it, so nothing is learned by trying)
        if (YangLimit.RefusesAdding(Player.Gold, group.BiggestYang())) return BoxResult.TooMuchYang;
        // with the box held, as in the grant that follows: both see the same bag, so the box's own stack is not room that only the check has
        Action? undoWorst;
        bag.Mark(box);
        if (key is not null) bag.Mark(key);
        try
        {
            undoWorst = StageItems(MakeItems(group.BiggestItems(CellsOf)), out _, out _);
        }
        finally
        {
            bag.Unmark(box);
            if (key is not null) bag.Unmark(key);
        }

        if (undoWorst is null) return BoxResult.NoSpace;
        undoWorst();

        var rolled = group.Roll(Random);
        var yang = rolled.Where(r => r.Kind == BoxKind.Yang).Sum(r => (long)r.Count);
        var experience = rolled.Where(r => r.Kind == BoxKind.Experience).Sum(r => (long)r.Count);
        var made = MakeItems(rolled.Where(r => r.Kind == BoxKind.Item));

        using var move = MoveScope.BeginWithLines(MoveReason.BoxOpened); // one operation, every line with its item
        var granted = await GrantAsync(new Grant(made, (uint)yang, experience, box, Takes: key is null ? null : [(key, (byte)1)]));
        if (granted.Outcome == GrantOutcome.Unavailable) return BoxResult.Unavailable;
        if (granted.Outcome == GrantOutcome.TooMuchYang) return BoxResult.TooMuchYang;
        if (!granted.Done)
        {
            // the worst case fitted, so a roll of it cannot fail: if it does the staging is not monotonic. Nothing was touched, and it is told
            _logger.LogWarning("A box {Box} of {Player} found no room for a roll after the worst case fitted: refused", box.ItemId, Player.Id);
            return BoxResult.NoSpace;
        }

        if (!granted.Shown) return BoxResult.Opened; // left meanwhile: the database has it, the client is gone
        foreach (var r in rolled)
        {
            switch (r.Kind)
            {
                case BoxKind.Item:
                    this.SendText(Texts.Boxes.GotItem, r.Count, _itemManager.GetItem(r.Vnum)?.TranslatedName ?? r.Vnum.ToString());
                    break;
                case BoxKind.Yang:
                    this.SendText(Texts.Boxes.GotYang, r.Count);
                    break;
                default:
                    this.SendText(Texts.Boxes.GotExperience, r.Count);
                    break;
            }
        }

        return BoxResult.Opened;
    }

    /// <summary>What gives a new item of a chest or a quest its bonuses; null without the game's services (a test)</summary>
    internal PlayerUtils.CreationBonuses? Creation { get; }

    /// <summary>New items for <paramref name="results"/> (the ones that are items), not in the bag yet</summary>
    private List<ItemInstance> MakeItems(IEnumerable<BoxEntry> results)
    {
        var made = new List<ItemInstance>();
        foreach (var r in results)
        {
            if (_itemManager.GetItem(r.Vnum) is not { } proto) continue;
            var item = _itemManager.CreateItem(proto, (byte)r.Count);
            Creation?.Draw(proto, item);
            made.Add(item);
        }

        return made;
    }
}

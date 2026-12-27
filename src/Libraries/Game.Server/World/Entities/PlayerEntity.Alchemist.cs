using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.World.Entities;

public partial class PlayerEntity
{
    /// <summary>An item whose use starts an affect is being written: one at a time</summary>
    private bool _affectUseWriting;

    /// <summary>
    /// One of <paramref name="item"/> for an affect (a drink, a potion, the crystal): the item and the rows in one write, then
    /// <paramref name="add"/> if he is still there. A second one used while the first is written is left as it is
    /// </summary>
    internal async Task UseForAffectAsync(ItemInstance item, AffectData[] affects, Action add)
    {
        if (_affectUseWriting) return;
        _affectUseWriting = true;
        try
        {
            await UseOneAsync(item, affects);
            if (!LeftTheGame) add();
        }
        finally
        {
            _affectUseWriting = false;
        }
    }

    /// <summary>The stacks of an item in the bag that may be spent: not a dungeon key, not held, by cell</summary>
    internal IEnumerable<ItemInstance> Spendable(uint item) => Inventory.Items.OfNumber(item)
        .Where(i => i.Window == WindowType.INVENTORY && i.Position < Bag.Size && !IsHeld(i)).OrderBy(i => i.Position);

    /// <summary>
    /// A price paid from several stacks, and what comes of it, as one write unit (the crystal, the brewing): what goes from each stack
    /// and the yang, what the caller queues besides and the new items. A refused write puts all of it back
    /// </summary>
    internal async Task<Granted> ExchangeStacksAsync(IReadOnlyList<(ItemInstance Stack, byte Count)> spend, uint yang, IReadOnlyList<ItemInstance> made,
        Action? mark = null, Action? unmark = null)
    {
        // the first stack goes with the grant itself; the rest are held and written by it
        var rest = spend.Skip(1).Select(x => (x.Stack, x.Count, Before: x.Stack.Count)).ToList();
        var charged = 0u;
        foreach (var x in rest) Bag.Mark(x.Stack);
        try
        {
            var granted = await GrantAsync(new Grant(made, Spend: spend[0].Stack, SpendCount: spend[0].Count, InUnit: () =>
            {
                foreach (var (stack, count, before) in rest)
                {
                    if (before == count) QueueItemDelete(stack);
                    else
                    {
                        stack.Count -= count;
                        QueueItem(stack);
                    }
                }

                var gold = Player.Gold;
                AddPoint(EPoint.GOLD, -(int)yang);
                charged = gold - Player.Gold;
                mark?.Invoke();
            }, Undo: () =>
            {
                foreach (var (stack, _, before) in rest) stack.Count = before;
                Player.Gold += charged;
                unmark?.Invoke();
            }));

            if (granted.Done)
            {
                foreach (var (stack, count, before) in rest)
                {
                    if (before == count) await RemoveAndForgetAsync(stack);
                    else this.SendItem(stack);
                }
            }

            return granted;
        }
        finally
        {
            foreach (var x in rest) Bag.Unmark(x.Stack);
        }
    }
}

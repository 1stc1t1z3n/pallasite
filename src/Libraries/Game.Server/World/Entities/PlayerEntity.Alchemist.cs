using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

public partial class PlayerEntity
{
    /// <summary>A crystal whose use is still being written: a second one waits its turn</summary>
    internal bool CrystalInUse { get; set; }

    /// <summary>
    /// The price of a crystal as one write unit: what goes from each stack and the yang, what the caller queues besides (the mark of the
    /// first try) and the crystal, if there is one. A refused write puts all of it back
    /// </summary>
    internal async Task<Granted> PayForCrystalAsync(IReadOnlyList<(ItemInstance Stack, byte Count)> spend, uint yang, ItemInstance? crystal,
        Action mark, Action unmark)
    {
        // the first stack goes with the grant itself; the rest are held and written by it
        var rest = spend.Skip(1).Select(x => (x.Stack, x.Count, Before: x.Stack.Count)).ToList();
        var charged = 0u;
        foreach (var x in rest) Bag.Mark(x.Stack);
        try
        {
            var granted = await GrantAsync(new Grant(crystal is null ? [] : [crystal], Spend: spend[0].Stack, SpendCount: spend[0].Count, InUnit: () =>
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
                mark();
            }, Undo: () =>
            {
                foreach (var (stack, _, before) in rest) stack.Count = before;
                Player.Gold += charged;
                unmark();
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

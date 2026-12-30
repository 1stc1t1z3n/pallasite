using Pallasite.API;
using Pallasite.Game.World.Entities;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Items;

namespace Pallasite.Game.Commands;

[Command("ip", "Clears inventory and equipped items")]
[Command("ipurge", "Clears inventory and equipped items")]
public class ClearInventoryCommand : ICommandHandler
{
    public async Task ExecuteAsync(CommandContext ctx)
    {
        // every worn slot, not a hand-made list (it had left the shield out)
        var items = ctx.Player.Inventory.Items
            .Concat(((PlayerUtils.Equipment)ctx.Player.Inventory.EquipmentWindow).Belt.ToArray())
            .Concat(Enum.GetValues<EquipmentSlot>().Select(ctx.Player.Inventory.EquipmentWindow.GetItem))
            .OfType<ItemInstance>()
            .ToArray();
        var destroyed = new List<string>();
        try
        {
            foreach (var item in items)
            {
                if (ctx.Player is PlayerEntity { } owner && owner.IsHeld(item)) continue; // expired, in a window or being written
                var (id, count) = (item.ItemId, item.Count);
                if (await ctx.Player.DestroyItemAsync(item)) destroyed.Add($"{id} x{count}"); // the row first: a refused one stays, in memory too
            }
        }
        finally
        {
            // in the line of the command also when it stops half way
            GmCommandChange.Note($"{ctx.Player.Name}: destroyed {destroyed.Count} items: {GmCommandChange.Listed(destroyed)}");
        }

        ctx.Player.SendInventory();
    }
}
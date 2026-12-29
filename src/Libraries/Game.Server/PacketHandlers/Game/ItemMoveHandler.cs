using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

public class ItemMoveHandler : IGamePacketHandler<ItemMove>
{
    private readonly ILogger<ItemMoveHandler> _logger;

    public ItemMoveHandler(ILogger<ItemMoveHandler> logger)
    {
        _logger = logger;
    }

    public async Task ExecuteAsync(GamePacketContext<ItemMove> ctx, CancellationToken token = default)
    {
        var player = ctx.Connection.Player;
        if (player is null)
        {
            ctx.Connection.Close();
            return;
        }

        _logger.LogDebug("Move item from {FromWindow},{FromPosition} to {ToWindow},{ToPosition}", ctx.Packet.FromWindow,
            ctx.Packet.FromPosition, ctx.Packet.ToWindow, ctx.Packet.ToPosition);

        if (player is PlayerEntity { OwnShop: not null }) return; // a shop is open: nothing in the bag or on the body moves
        if (player is PlayerEntity quizzed && quizzed.RefuseInQuiz()) return;

        // Get moved item
        var item = player.GetItem(ctx.Packet.FromWindow, ctx.Packet.FromPosition);
        if (item is null)
        {
            _logger.LogDebug("Moved item not found!");
            return;
        }

        if (player is PlayerEntity holder && holder.IsKey(item)) // a key of a dungeon stays in its cell
        {
            holder.SayWhy(Texts.Dungeons.KeyStays);
            return;
        }

        if (AutoElixirs.IsOn(item)) return; // an elixir that is on stays where it is

        if (player is PlayerEntity worn && !worn.CanUnequip(item))
        {
            worn.SayWhy(worn.WhyNotTakeOff(item)); // the weapon stays on under a weapon costume (F2-05)
            return;
        }

        // A stack moved over another of its kind joins it; a part of a stack moved to a free slot splits it (the bag's
        // stacks: PlayerEntity.Stacks.cs). Anything else is a plain move.
        if (player is PlayerEntity bag && ctx.Packet.FromWindow == WindowType.INVENTORY && ctx.Packet.ToWindow == WindowType.INVENTORY)
        {
            var target = player.GetItem(ctx.Packet.ToWindow, ctx.Packet.ToPosition);
            if (target is not null)
            {
                if (bag.CanJoinStacks(item, target))
                {
                    await bag.JoinStacksAsync(item, target, ctx.Packet.Count);
                    return;
                }
            }
            else if (ctx.Packet.Count > 0 && ctx.Packet.Count < item.Count &&
                     await bag.SplitStackAsync(item, ctx.Packet.ToPosition, ctx.Packet.Count))
            {
                return;
            }
        }

        // a special item that may not go on now says why (the check itself is in IsSpaceAvailable)
        if (player is PlayerEntity special && ctx.Packet.ToWindow == WindowType.INVENTORY && ctx.Packet.ToPosition >= player.Inventory.Size &&
            special.WhyNotWearSpecial(item) is { } refused)
        {
            special.SendText(refused);
            return;
        }

        // Check if target space is available
        if (player.IsSpaceAvailable(item, ctx.Packet.ToWindow, ctx.Packet.ToPosition))
        {
            // remove from old space
            player.RemoveItem(item);

            // place item
            await player.SetItemAsync(item, ctx.Packet.ToWindow, ctx.Packet.ToPosition);

            // send item movement to client
            player.SendRemoveItem(ctx.Packet.FromWindow, ctx.Packet.FromPosition);
            player.SendItem(item);
        }
        else if (player is PlayerEntity refusedOne)
        {
            refusedOne.SayWhy(refusedOne.WhyNotThere(item, ctx.Packet.ToWindow, ctx.Packet.ToPosition));
        }
    }
}
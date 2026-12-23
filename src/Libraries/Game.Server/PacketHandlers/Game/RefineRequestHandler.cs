using Pallasite.API;
using Pallasite.API.Packets.Refine;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

/// <summary>The answer to the refine window (CG REFINE): the rules live in <see cref="PlayerUtils.ItemRefinement"/></summary>
public class RefineRequestHandler : IGamePacketHandler<RefineRequest>
{
    public async Task ExecuteAsync(GamePacketContext<RefineRequest> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player is not PlayerEntity player)
        {
            ctx.Connection.Close();
            return;
        }

        if (player.IsPolymorphed)
        {
            player.SendText(Texts.Polymorph.NotNow);
            return;
        }

        await player.Refinement.ConfirmAsync(player, ctx.Packet.Position, ctx.Packet.Type);
    }
}

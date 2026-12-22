using Pallasite.API;
using Pallasite.API.Packets.Guild;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game.Guild;

/// <summary>CG 80 (sub 1): the guild window asks to expel a member. The rules are in <see cref="GuildMembership"/></summary>
public class GuildRemoveMemberHandler : IGamePacketHandler<GuildRemoveMemberRequest>
{
    public async Task ExecuteAsync(GamePacketContext<GuildRemoveMemberRequest> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player is PlayerEntity player) await GuildMembership.ExpelAsync(player, ctx.Packet.PlayerId, token);
    }
}

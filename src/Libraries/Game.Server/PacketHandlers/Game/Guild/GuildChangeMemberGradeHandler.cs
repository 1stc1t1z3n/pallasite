using Pallasite.API;
using Pallasite.API.Packets.Guild;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game.Guild;

/// <summary>CG 80 (sub 8): the guild window gives a member another rank. The rules are in <see cref="GuildMembership"/></summary>
public class GuildChangeMemberGradeHandler : IGamePacketHandler<GuildChangeMemberGrade>
{
    public async Task ExecuteAsync(GamePacketContext<GuildChangeMemberGrade> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player is PlayerEntity player) await GuildMembership.ChangeGradeAsync(player, ctx.Packet.PlayerId, ctx.Packet.Grade, token);
    }
}

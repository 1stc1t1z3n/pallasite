using Pallasite.API;
using Pallasite.API.Packets.Guild;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game.Guild;

/// <summary>The cast of a guild skill (docs/design/guilds/guilds.md): the target of the packet is not used, the effect falls on the guild's members</summary>
public class GuildUseSkillHandler : IGamePacketHandler<GuildUseSkill>
{
    public async Task ExecuteAsync(GamePacketContext<GuildUseSkill> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player is PlayerEntity player) await GuildSkillActions.CastAsync(player, ctx.Packet.SkillId, token);
    }
}

/// <summary>The refill of the guild's spirit with the member's own yang</summary>
public class GuildChargeGspHandler : IGamePacketHandler<GuildChargeGsp>
{
    public async Task ExecuteAsync(GamePacketContext<GuildChargeGsp> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player is PlayerEntity player) await GuildSkillActions.FillAsync(player, ctx.Packet.Points, token);
    }
}

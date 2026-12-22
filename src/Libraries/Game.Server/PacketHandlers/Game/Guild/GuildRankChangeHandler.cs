using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Packets.Guild;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.PacketHandlers.Game.Guild;

public class GuildRankChangeHandler : IGamePacketHandler<GuildRankChangePacket>
{
    private readonly IGuildManager _guildManager;

    public GuildRankChangeHandler(IGuildManager guildManager)
    {
        _guildManager = guildManager;
    }

    public async Task ExecuteAsync(GamePacketContext<GuildRankChangePacket> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player!.Player.GuildId is null)
        {
            ctx.Connection.Player.SendText(Texts.Guild.NotInGuild);
            return;
        }

        if (!await _guildManager.IsLeaderAsync(ctx.Connection.Player!.Player.Id, token))
        {
            ctx.Connection.Player.SendText(Texts.Guild.NoRankPermission);
            return;
        }
        else if (ctx.Packet.Position == GuildConstants.LEADER_RANK_POSITION)
        {
            ctx.Connection.Player.SendText(Texts.Guild.LeaderRankLocked);
            return;
        }

        var guildId = ctx.Connection.Player!.Player.GuildId.Value;
        await _guildManager.ChangePermissionAsync(guildId, ctx.Packet.Position, ctx.Packet.Permission, token);

        foreach (var member in ctx.Connection.Player!.Map!.World.GetGuildMembers(guildId))
            member.Connection.SendGuildRankPermissions(ctx.Packet.Position, ctx.Packet.Permission);
    }
}

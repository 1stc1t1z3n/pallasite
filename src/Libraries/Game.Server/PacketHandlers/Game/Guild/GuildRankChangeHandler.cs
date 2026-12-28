using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Guild;
using Pallasite.API.Packets.Guild;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.PacketHandlers.Game.Guild;

public class GuildRankChangeHandler : IGamePacketHandler<GuildRankChangePacket>
{
    private readonly IGuildManager _guildManager;
    private readonly IGuildSync _sync;

    public GuildRankChangeHandler(IGuildManager guildManager, IGuildSync sync)
    {
        _guildManager = guildManager;
        _sync = sync;
    }

    public async Task ExecuteAsync(GamePacketContext<GuildRankChangePacket> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player!.Player.GuildId is null)
        {
            ctx.Connection.Player.SendText(Texts.Guild.NotInGuild);
            return;
        }

        if (!await ctx.Connection.Player!.IsStillMemberAsync(_guildManager, token)) return;

        if (!await ctx.Connection.Player!.OwnsGuildAsync(_guildManager, token))
        {
            ctx.Connection.Player.SendText(Texts.Guild.NoRankPermission);
            return;
        }
        else if (ctx.Packet.Position == GuildConstants.LEADER_RANK_POSITION)
        {
            ctx.Connection.Player.SendText(Texts.Guild.LeaderRankLocked);
            return;
        }
        else if (ctx.Packet.Position is < GuildConstants.LEADER_RANK_POSITION or > GuildConstants.RANKS_LENGTH)
        {
            return; // no such rank: nothing to tell the others
        }

        var guildId = ctx.Connection.Player!.Player.GuildId.Value;
        var permission = ctx.Packet.Permission & GuildRankPermissions.ALL; // the client's byte: only the rights there are
        await _guildManager.ChangePermissionAsync(guildId, ctx.Packet.Position, permission, token);

        await _sync.AnnounceChangedAsync(guildId, 0);
        foreach (var member in ctx.Connection.Player!.Map!.World.GetGuildMembers(guildId))
            member.Connection.SendGuildRankPermissions(ctx.Packet.Position, permission);
    }
}

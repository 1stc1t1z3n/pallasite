using Pallasite.API;
using Pallasite.API.Game.Guild;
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
            ctx.Connection.Player.SendChatInfo("[Guild] Não pertences a nenhuma guild.");
            return;
        }

        if (!await ctx.Connection.Player!.IsStillMemberAsync(_guildManager, token)) return;

        if (!await _guildManager.IsLeaderAsync(ctx.Connection.Player!.Player.Id, token))
        {
            ctx.Connection.Player.SendChatInfo("[Guild] Não tens permissão para alterar um cargo.");
            return;
        }
        else if (ctx.Packet.Position == GuildConstants.LEADER_RANK_POSITION)
        {
            ctx.Connection.Player.SendChatInfo("[Guild] Não podes alterar as permissões do líder da guild.");
            return;
        }

        var guildId = ctx.Connection.Player!.Player.GuildId.Value;
        await _guildManager.ChangePermissionAsync(guildId, ctx.Packet.Position, ctx.Packet.Permission, token);

        await _sync.AnnounceChangedAsync(guildId, 0);
        foreach (var member in ctx.Connection.Player!.Map!.World.GetGuildMembers(guildId))
            member.Connection.SendGuildRankPermissions(ctx.Packet.Position, ctx.Packet.Permission);
    }
}

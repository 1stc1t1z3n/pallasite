using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Packets.Guild;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.PacketHandlers.Game.Guild;

public class GuildRenameRankHandler : IGamePacketHandler<GuildRenameRank>
{
    private readonly IGuildManager _guildManager;

    public GuildRenameRankHandler(IGuildManager guildManager)
    {
        _guildManager = guildManager;
    }

    public async Task ExecuteAsync(GamePacketContext<GuildRenameRank> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player!.Player.GuildId is null)
        {
            ctx.Connection.Player.SendChatInfo("[Guild] Não pertences a nenhuma guild.");
            return;
        }

        if (!await ctx.Connection.Player!.IsStillMemberAsync(_guildManager, token)) return;

        if (!await _guildManager.IsLeaderAsync(ctx.Connection.Player.Player.Id, token))
        {
            ctx.Connection.Player.SendChatInfo("[Guild] Não tens permissão para mudar o nome de um cargo.");
            return;
        }

        if (ctx.Packet.Position == GuildConstants.LEADER_RANK_POSITION)
        {
            ctx.Connection.Player.SendChatInfo("[Guild] Não podes mudar o nome do cargo de líder da guild.");
            return;
        }

        var name = PlayerText.Clean(ctx.Packet.Name);
        if (string.IsNullOrWhiteSpace(name)) return; // no rank without a name

        var guildId = ctx.Connection.Player.Player.GuildId.Value;
        await _guildManager.RenameRankAsync(guildId, ctx.Packet.Position, name, token);
        var ranks = await _guildManager.GetRanksAsync(guildId, token);
        ctx.Connection.SendGuildRanks(ranks);
    }
}

using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Packets.Guild;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.PacketHandlers.Game.Guild;

public class GuildNewsDeleteHandler : IGamePacketHandler<GuildNewsDelete>
{
    private readonly IGuildManager _guildManager;

    public GuildNewsDeleteHandler(IGuildManager guildManager)
    {
        _guildManager = guildManager;
    }

    public async Task ExecuteAsync(GamePacketContext<GuildNewsDelete> ctx, CancellationToken token = default)
    {
        var guildId = ctx.Connection.Player!.Player.GuildId;

        if (guildId is null)
        {
            ctx.Connection.Player.SendChatInfo("[Guild] Não pertences a nenhuma guild.");
            return;
        }

        if (!await ctx.Connection.Player!.IsStillMemberAsync(_guildManager, token)) return;

        // leaders delete any news of their guild, everyone else only their own (like the original)
        var playerId = ctx.Connection.Player.Player.Id;
        uint? authorId = await _guildManager.IsLeaderAsync(playerId, token) ? null : playerId;
        if (!await _guildManager.DeleteNewsAsync(guildId.Value, ctx.Packet.Id, authorId, token))
        {
            ctx.Connection.Player.SendChatInfo("[Guild] Esta mensagem não pode ser apagada.");
            return;
        }

        var news = await _guildManager.GetGuildNewsAsync(guildId.Value, token);
        ctx.Connection.SendGuildNews(news);
    }
}

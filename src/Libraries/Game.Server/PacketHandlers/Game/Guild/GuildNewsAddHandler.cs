using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Guild;
using Pallasite.API.Packets.Guild;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.PacketHandlers.Game.Guild;

public class GuildNewsAddHandler : IGamePacketHandler<GuildNewsAddPacket>
{
    private readonly ILogger<GuildNewsAddHandler> _logger;
    private readonly IGuildManager _guildManager;

    public GuildNewsAddHandler(ILogger<GuildNewsAddHandler> logger, IGuildManager guildManager)
    {
        _logger = logger;
        _guildManager = guildManager;
    }

    public async Task ExecuteAsync(GamePacketContext<GuildNewsAddPacket> ctx, CancellationToken token = default)
    {
        if (ctx.Packet.Message.Length > GuildConstants.NEWS_MESSAGE_MAX_LENGTH)
        {
            _logger.LogWarning("Received a guild message that is too long: {Message}", ctx.Packet.Message);
            ctx.Connection.Close(); // equal behaviour as original implementation
            return;
        }

        var player = ctx.Connection.Player!.Player;
        var guildId = player.GuildId;
        if (guildId is null)
        {
            _logger.LogWarning("Player tried to post a message when he has no guild: {Player}", player.Id);
            ctx.Connection.Close(); // equal behaviour as original implementation
            return;
        }

        if (!await ctx.Connection.Player!.IsStillMemberAsync(_guildManager, token)) return;

        if (!await _guildManager.HasPermissionAsync(player.Id, GuildRankPermissions.MODIFY_NEWS, token))
        {
            ctx.Connection.Player.SendText(Texts.Guild.NoNewsPermission);
            return;
        }

        _logger.LogDebug("Received new guild news: {Value}", ctx.Packet.Message);
        var message = PlayerText.Clean(ctx.Packet.Message);
        if (message.Length == 0) return; // as the original: no empty news
        if (message.Contains('|')) // a text tag, refused as on a shop sign
        {
            ctx.Connection.Player.SendText(Texts.Guild.BadNews);
            return;
        }

        await _guildManager.CreateNewsAsync(guildId.Value, message, player.Id, token);
        var news = await _guildManager.GetGuildNewsAsync(guildId.Value, token);
        ctx.Connection.SendGuildNews(news);
    }
}
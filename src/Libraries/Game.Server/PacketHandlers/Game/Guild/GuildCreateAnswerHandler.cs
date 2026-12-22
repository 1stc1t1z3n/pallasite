using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Packets.Guild;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game.Guild;

/// <summary>The name the player typed in the client's window (CG 81): founds the guild if the guild manager asked for it</summary>
public class GuildCreateAnswerHandler : IGamePacketHandler<GuildCreateAnswer>
{
    private readonly GuildOptions _options;
    private readonly ILogger<GuildCreateAnswerHandler> _logger;

    public GuildCreateAnswerHandler(IOptions<GameOptions> options, ILogger<GuildCreateAnswerHandler> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value.Guild;
        _logger = logger;
    }

    public async Task ExecuteAsync(GamePacketContext<GuildCreateAnswer> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player is not PlayerEntity player) return;
        await GuildFounding.FoundAsync(player, ctx.Packet.Name, _options, _logger, token);
    }
}

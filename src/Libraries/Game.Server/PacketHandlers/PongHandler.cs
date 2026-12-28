using Microsoft.Extensions.Options;
using Pallasite.API.Game.Types;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Marks;
using Pallasite.Game.World.Entities;
using Pallasite.Networking;

namespace Pallasite.Game.PacketHandlers;

[PacketPhase(EPhase.HANDSHAKE, EPhase.LOGIN, EPhase.SELECT, EPhase.LOADING, EPhase.GAME)]
public class PongHandler : IGamePacketHandler<Pong>
{
    private readonly ILogger<PongHandler> _logger;
    private readonly ICacheManager _cacheManager;
    private readonly IOptionsMonitor<HostingOptions>? _hosting;

    private readonly MarkService? _marks;

    public PongHandler(ILogger<PongHandler> logger, ICacheManager cacheManager, IOptionsMonitor<HostingOptions>? hosting = null,
        MarkService? marks = null)
    {
        _marks = marks;
        _logger = logger;
        _cacheManager = cacheManager;
        _hosting = hosting;
    }

    /// <summary>
    /// How long a pong keeps the session: what the server waits before it closes a silent connection (the idle and the pong timeouts), and half a
    /// minute more. A pong that comes a few seconds late no longer loses the key
    /// </summary>
    private TimeSpan SessionLifetime()
    {
        var limits = _hosting?.Get(HostingOptions.MODE_GAME);
        var wait = limits is null ? TimeSpan.FromSeconds(60) : limits.IdleTimeout > limits.PongTimeout ? limits.IdleTimeout : limits.PongTimeout;
        return wait + TimeSpan.FromSeconds(30);
    }

    public async Task ExecuteAsync(GamePacketContext<Pong> ctx, CancellationToken token = default)
    {
        // a player being saved on its way out holds the keys for longer than a pong does
        if (ctx.Connection.Player is PlayerEntity player &&
            (player.Leaving is { IsCompleted: false } || player.Warping is { IsCompleted: false }))
        {
            await _cacheManager.HoldSessionDuringSaveAsync(ctx.Connection); // renewed, while the key is this session's
            ctx.Connection.Send(new Ping());
            return;
        }

        var expiration = SessionLifetime();
        _logger.LogDebug("Received pong from {Username}", ctx.Connection.AccountId);
        var renewed = await _cacheManager.RenewSessionAsync(ctx.Connection, expiration);
        if (renewed == 2) _logger.LogInformation("The session key of {AccountId} was gone and is back", ctx.Connection.AccountId);
        if (renewed == 0)
        {
            // another session of the account has the key: this connection is the older one, closed as at a login (its end takes nothing of the newer one's)
            _logger.LogInformation("The session of {AccountId} was taken by another login: this connection closes", ctx.Connection.AccountId);
            ctx.Connection.Close();
            return;
        }

        if (renewed != 3)
        {
            await _cacheManager.Server.ExpireAsync($"account:{ctx.Connection.AccountId}:game:select:selected-player",
                expiration);
            if (_marks is not null && ctx.Connection is GameConnection { AccountId: { } account, MarkPair.Handle: not 0 } listed)
            {
                await _marks.KeepAsync(listed.MarkPair, account, listed.SessionKey);
            }
        }

        // Send a Ping packet to acknowledge the Pong. This won't be responded to with a Pong by the client
        ctx.Connection.Send(new Ping());
    }
}
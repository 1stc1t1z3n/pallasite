using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;

namespace Pallasite.Game.PacketHandlers.Game;

public class TargetChangeHandler : IGamePacketHandler<TargetChange>
{
    private readonly ILogger<TargetChangeHandler> _logger;

    public TargetChangeHandler(ILogger<TargetChangeHandler> logger)
    {
        _logger = logger;
    }

    public Task ExecuteAsync(GamePacketContext<TargetChange> ctx, CancellationToken token = default)
    {
        Apply(ctx.Connection, ctx.Packet, _logger);
        return Task.CompletedTask;
    }

    /// <summary>On the tick once it runs (S1-60, see <see cref="TickPacketHandlers"/>), here otherwise</summary>
    internal static void Apply(IGameConnection connection, TargetChange packet, ILogger logger)
    {
        var player = connection.Player;
        if (player is null)
        {
            logger.LogWarning("Target Change without having a player instance");
            TickPacketHandlers.Close(connection);
            return;
        }

        if (packet.TargetVid == 0) // the player let go of his target: the bar closes and stays closed
        {
            if (player.Target is not { } left) return; // nothing to close
            left.TargetedBy.Remove(player);
            player.Target = null;
            player.SendTarget();
            return;
        }

        var entity = Pallasite.Game.World.Entities.PlayerEntity.Known(player.Map?.GetEntity(packet.TargetVid), player);
        if (entity is null)
        {
            return;
        }

        player.Target?.TargetedBy.Remove(player);
        player.Target = entity;
        entity.TargetedBy.Add(player);
        player.SendTarget();
    }
}

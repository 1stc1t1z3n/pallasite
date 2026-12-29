using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Loading;

[PacketPhase(EPhase.LOADING)]
public class EnterGameHandler : IGamePacketHandler<EnterGame>
{
    private readonly ILogger<EnterGameHandler> _logger;
    private readonly IWorld _world;
    private readonly Channels.ChannelInfo _channel;

    public EnterGameHandler(ILogger<EnterGameHandler> logger, IWorld world, Channels.ChannelInfo? channel = null)
    {
        _logger = logger;
        _world = world;
        _channel = channel ?? Channels.ChannelInfo.Default;
    }

    public Task ExecuteAsync(GamePacketContext<EnterGame> ctx, CancellationToken token = default)
    {
        var player = ctx.Connection.Player;
        if (player is null)
        {
            _logger.LogWarning("Trying to enter game without a player!");
            ctx.Connection.Close();
            return Task.CompletedTask;
        }

        // the marks of the big map come before the game phase; who has a place on a copy gets none,
        // and nor does who may not enter this map (SpawnEntity refuses him below)
        if (player is PlayerEntity { PutAtEntry: null } arriving &&
            _world.GetMapAt((uint)player.PositionX, (uint)player.PositionY) is World.Map map && arriving.MayEnter(map.Name) &&
            map.Marks(player.Language) is { } marks)
        {
            ctx.Connection.Send(marks);
        }

        // Enable game phase
        ctx.Connection.SetPhase(EPhase.GAME);

        // the client's clock for what has a date, as the end of a timed item; movement has its own, of the handshake
        ctx.Connection.Send(new GameTime { Time = (uint)ctx.Connection.Server.Clock.TimeProvider.GetUtcNow().ToUnixTimeSeconds() });
        ctx.Connection.Send(new Channel { ChannelNo = (byte)_channel.Id });

        player.ShowEntity(ctx.Connection);
        _world.SpawnEntity(player);
        if (player is PlayerEntity { LeftTheGame: true }) return Task.CompletedTask; // logged out meanwhile, or the entry was refused
        if (player is PlayerEntity { SpawnedOn: null })
        {
            // no map of this core holds the saved position: the player is not in the world, so nothing of the entry
            // goes on (no affects, no play time) and the connection ends, which frees the entity
            _logger.LogWarning("Player {PlayerName} has no map in this core at its position: entry closed",
                player.Name);
            ctx.Connection.Send(new GameLoginFailed { Status = "NOMAP" });
            player.Disconnect();
            return Task.CompletedTask;
        }

        // only an accepted entry starts the session's play time, before anything can leave the tick
        if (player is PlayerEntity entity) entity.PlayTimeCountedTo = ctx.Connection.Server.Clock.Elapsed;

        player.SendInventory();
        if (player is PlayerEntity under) Commands.WorldSky.Tell(under);
        player.Skills.Send();
        (player as PlayerEntity)?.SendComboOff();
        (player as PlayerEntity)?.TakeWarpArrival(); // the quests have asked at the load (ArrivedByWarp); RestoreAffects mounts him
        (player as PlayerEntity)?.RestoreAffects();
        if (ctx.Connection is GameConnection { ReplacedSession: true } game)
        {
            game.ReplacedSession = false; // once: a warp to another map of this core enters again
            player.SendText(Texts.Session.PreviousClosed);
        }

        if (player is PlayerEntity back && _world is World.World places) places.DoWhatWaited(back);
        if (player is PlayerEntity login) _ = login.AnnounceMarketAsync(); // a read of the database: not on the tick
        return Task.CompletedTask;
    }
}
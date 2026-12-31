using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.Game.Extensions;
using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

public class ClickNpcHandler : IGamePacketHandler<ClickNpc>
{
    private readonly ILogger<ClickNpcHandler> _logger;
    private readonly IOptions<GameOptions> options;

    private readonly Dungeons.IDungeonGuards? _dungeons;
    private readonly GameEventManager _events;
    private readonly Mining.MiningService? _mining;

    public ClickNpcHandler(ILogger<ClickNpcHandler> logger, GameEventManager events, IOptions<GameOptions>? options = null,
        Dungeons.IDungeonGuards? dungeons = null, Mining.MiningService? mining = null)
    {
        _mining = mining;
        _logger = logger;
        _events = events;
        _dungeons = dungeons;
        this.options = options ?? Options.Create(new GameOptions());
    }

    public Task ExecuteAsync(GamePacketContext<ClickNpc> ctx, CancellationToken token = default)
    {
        var player = ctx.Connection.Player;
        if (player is null)
        {
            ctx.Connection.Close();
            return Task.CompletedTask;
        }

        var entity = PlayerEntity.Known(player.Map?.GetEntity(ctx.Packet.Vid), player);
        if (entity is null || player is PlayerEntity { Trade: not null } && entity is not PlayerEntity { OwnShop: not null }) // a player in a trade talks to nobody (a shop says why)
        {
            return Task.CompletedTask; // stale or unknown VID (e.g. the NPC just despawned): ignore, like the original
        }

        if (entity is HorseEntity called)
        {
            // a click on his own called horse mounts it (within 3 m); on another's, nothing
            if (player is not PlayerEntity owner || called.Owner != owner) return Task.CompletedTask;
            if (owner.NameItemInBag is not null)
            {
                // with Horse Sugar in the bag the click offers the name (the Stable Boy's quest holds the dialog)
                GameEventManager.RunWithoutWaiting(_events.OnNpcClickAsync(entity.EntityClass, player, entity.Vid), _logger);
            }
            else if (owner.GetOnHorse() is { } why) owner.SendText(why);

            return Task.CompletedTask;
        }

        if (entity is PlayerEntity { OwnShop: { } shop } seller && player is PlayerEntity visitor)
        {
            // a click on a player who sells: his shop window (S2-62); asked at most so often, and never in a trade
            if (ReferenceEquals(visitor, seller))
            {
                // the owner on his own shop: the window with what is left (no visit, no pace: it asks nothing of anyone)
                if (visitor.CanKeepTrade && visitor.CurrentQuest is null) shop.ShowToOwner();
            }
            else if (visitor.VisitPace.Allow(visitor.Time, options.Value.PrivateShops.VisitsPerMinute))
            {
                visitor.EndQuestions(); // first: ending a dialog runs the rest of its script, which may change what is checked next
                if (visitor.WhyNot(Activity.Visit) is { } why) visitor.SayWhy(why.Text);
                else shop.Visit(visitor);
            }

            _ = seller;
            return Task.CompletedTask;
        }

        // a player is nobody's keeper: the number of his entity is his class, not the vnum of a person
        if (entity is PlayerEntity) return Task.CompletedTask;

        // a vein: the dig (docs/design/items/mining.md)
        if (entity is MonsterEntity { Vein: not null } vein && player is PlayerEntity digger && _mining is { } mining)
        {
            mining.Click(digger, vein);
            return Task.CompletedTask;
        }

        // the guard of a dungeon (a file of the data folder): the way in, or out, and no quest
        if (_dungeons is not null && _dungeons.Talks(entity, player)) return Task.CompletedTask;

        // Not awaited: a dialog waits for answers this connection still has to read
        GameEventManager.RunWithoutWaiting(_events.OnNpcClickAsync(entity.EntityClass, player, entity.Vid),
            _logger);
        return Task.CompletedTask;
    }
}

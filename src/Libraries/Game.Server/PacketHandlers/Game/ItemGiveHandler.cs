using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

public class ItemGiveHandler : IGamePacketHandler<ItemGive>
{
    /// <summary>Same as the original (the check of who can receive an item)</summary>
    internal const int GIVE_MAX_DISTANCE = 2000;

    private readonly ILogger<ItemGiveHandler> _logger;
    private readonly GameEventManager _events;
    private readonly Fishing.FishingService? _fishing;
    private readonly Mining.MiningService? _mining;
    private readonly Dungeons.IDungeonGuards? _dungeons;

    public ItemGiveHandler(ILogger<ItemGiveHandler> logger, GameEventManager events, Fishing.FishingService? fishing = null, Mining.MiningService? mining = null,
        Dungeons.IDungeonGuards? dungeons = null)
    {
        _dungeons = dungeons;
        _mining = mining;
        _fishing = fishing;
        _logger = logger;
        _events = events;
    }

    public Task ExecuteAsync(GamePacketContext<ItemGive> ctx, CancellationToken token = default)
    {
        var player = ctx.Connection.Player;
        if (player is null)
        {
            ctx.Connection.Close();
            return Task.CompletedTask;
        }

        if (player is PlayerEntity { OwnShop: not null }) return Task.CompletedTask; // a shop is open: nothing in the bag or on the body moves
        if (player is PlayerEntity { InMatch: true }) return Task.CompletedTask; // nothing changes hands in an arena match
        if (player is PlayerEntity quizzed && quizzed.RefuseInQuiz()) return Task.CompletedTask;
        if (player.Dead)
        {
            _logger.LogDebug("Ignore item give from dead player {Name}", player.Name);
            return Task.CompletedTask;
        }

        // Only an NPC or monster of the player's own map (GetEntity looks there) and near him, like the original
        var entity = PlayerEntity.Known(player.Map?.GetEntity(ctx.Packet.TargetVid), player);
        if (entity is null || entity.Type == EEntityType.PLAYER || entity.Map != player.Map ||
            player.DistanceTo(entity) > GIVE_MAX_DISTANCE)
        {
            _logger.LogDebug("Ignore item give to {Vid}: no NPC there or too far", ctx.Packet.TargetVid);
            return Task.CompletedTask;
        }

        // GetItem only looks in the player's own windows, at that slot; the count must be one he has
        var item = player.GetItem(ctx.Packet.Window, ctx.Packet.Position);
        // GetItem sees the belt's bag too, and nobody is given what is in it: it goes to the bag first
        if (item is { Window: WindowType.INVENTORY } && player is PlayerEntity belted && belted.Bag.IsBeltCell(item.Position)) return Task.CompletedTask;

        // a key of a dungeon is held for everything but this: dragged onto an object of its copy
        if (item is not null && ctx.Packet.Count == item.Count && player is PlayerEntity holder && holder.KeyRunOf(item) is { } run)
        {
            if (entity is MonsterEntity target) run.GiveKey(holder, target, item);
            return Task.CompletedTask;
        }

        if (item is null || ctx.Packet.Count == 0 || ctx.Packet.Count > item.Count ||
            (player is PlayerEntity timed && timed.IsHeld(item))) // expired (F2-05) or in the sash window (F2-04)
        {
            _logger.LogDebug("Ignore item give from {Window}:{Position} x{Count}", ctx.Packet.Window,
                ctx.Packet.Position, ctx.Packet.Count);
            return Task.CompletedTask;
        }

        // the object of an open floor of a dungeon (docs/design/dungeons/catacomb-pieces.md, M8)
        if (_dungeons?.Takes(entity, player, item) == true) return Task.CompletedTask;

        // The smith of a rest floor comes before what his vnum is in town: there a try is not counted
        if (player is PlayerEntity { Map: World.Map { Rules: Dungeons.DungeonRun inside } } pupil && inside.SmithAt(entity) is { } here)
        {
            pupil.Refinement.OpenAtSmith(pupil, here, item);
            return Task.CompletedTask;
        }

        // A guild's smith on its plot (docs/design/guilds/guild-land.md), before what his vnum is in town
        if (player is PlayerEntity customer && customer.Services.GetService<Lands.LandService>()?.SmithAt(customer, entity) is { } guildSmith &&
            !GameEventManager.AQuestTakes(entity.EntityClass, player, item, ctx.Packet.Count))
        {
            customer.Refinement.OpenAtSmith(customer, guildSmith, item);
            return Task.CompletedTask;
        }

        // Raw ore given to a guild's alchemist: he asks first (Quest.GuildAlchemistQuest), before what his vnum is in town
        if (player is PlayerEntity smelting && smelting.Services.GetService<Lands.LandService>()?.IsAlchemist(entity) == true &&
            _mining?.File.OreOf(item.ItemId) is not null)
        {
            smelting.GivingTo = entity.Vid;
            GameEventManager.RunWithoutWaiting(_events.OnNpcGiveAsync(entity.EntityClass, player, item, ctx.Packet.Count), _logger);
            return Task.CompletedTask;
        }

        // A campfire grills the fish that are given to it (docs/design/items/fishing.md)
        if (player is PlayerEntity cook && _fishing is { } fire && entity is MonsterEntity { CampfireOf: not null })
        {
            return fire.GrillAsync(cook, entity, item);
        }

        // The Fisherman upgrades a rod that is given to him (docs/design/items/fishing.md)
        if (player is PlayerEntity angler && _fishing is { } fishing && fishing.IsFisherman(entity.EntityClass) && fishing.File.RodNumber(item.ItemId) > 0)
        {
            return fishing.UpgradeAsync(angler, item);
        }

        // The pickaxe NPC upgrades a pickaxe, a smelter smelts raw ore (docs/design/items/mining.md)
        if (player is PlayerEntity miner && _mining is { } mining && mining.Takes(entity.EntityClass, item)) return mining.GivenAsync(miner, entity.EntityClass, item);

        // The blacksmith refines what is given to it (F2-03): its own window, not a dialog, unless a quest asks for the item
        if (player is PlayerEntity smith && smith.Refinement.IsBlacksmith(entity.EntityClass) &&
            !GameEventManager.AQuestTakes(entity.EntityClass, player, item, ctx.Packet.Count)) // a quest that asks for this item comes first
        {
            smith.Refinement.OpenAtNpc(smith, entity, item);
            return Task.CompletedTask;
        }

        _logger.LogInformation("Item give to {Entity}", entity);
        if (player is PlayerEntity giver) giver.GivingTo = entity.Vid;
        // Not awaited, like ClickNpcHandler: the quest may answer with a dialog
        GameEventManager.RunWithoutWaiting(
            _events.OnNpcGiveAsync(entity.EntityClass, player, item, ctx.Packet.Count), _logger);
        return Task.CompletedTask;
    }
}

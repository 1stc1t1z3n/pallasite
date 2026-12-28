using Pallasite.Game.World.Entities;
using CommandLine;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.API.Game;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Commands;

[Command("give", "Puts the given item in the inventory")]
public class GiveItemCommand : ICommandHandler<GiveCommandOptions>
{
    private readonly IItemManager _itemManager;
    private readonly IItemRepository _itemRepository;
    private readonly IWorld _world;

    public GiveItemCommand(IItemManager itemManager, IItemRepository itemRepository, IWorld world)
    {
        _itemManager = itemManager;
        _itemRepository = itemRepository;
        _world = world;
    }

    public async Task ExecuteAsync(CommandContext<GiveCommandOptions> context)
    {
        var target = string.Equals(context.Arguments.Target, "$self", StringComparison.InvariantCultureIgnoreCase)
            ? context.Player
            : _world.GetPlayer(context.Arguments.Target);

        if (target is null)
        {
            context.Player.SendText(Texts.Gm.TargetNotFound);
        }
        else
        {
            var item = _itemManager.GetItem(context.Arguments.ItemId);
            if (item is null)
            {
                context.Player.SendText(Texts.Gm.ItemNotFound);
                return;
            }

            var instance = new ItemInstance
            {
                ItemId = item.Id, Count = context.Arguments.Count, PlayerId = context.Player.Player.Id,
            };
            // Add item to players inventory
            if (!await PlayerEntity.GiveAsync(target, instance))
            {
                // No space left in inventory, drop item with player name
                context.Player.SendText(Texts.Gm.NoRoom);
                return;
            }

            GmCommandChange.Note($"{target.Name}: given item {item.Id} x{context.Arguments.Count}");
        }
    }
}

public class GiveCommandOptions
{
    [Value(0)] public string Target { get; set; } = "$self";

    [Value(1)] public uint ItemId { get; set; }

    [Value(2)] public byte Count { get; set; } = 1;
}
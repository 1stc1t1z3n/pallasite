using Pallasite.Game.World.Entities;
using CommandLine;
using Pallasite.Game.PlayerUtils;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Commands;

[Command("give", "Puts the given item in the inventory")]
internal class GiveItemCommand : ICommandHandler<GiveCommandOptions>
{
    private readonly IItemManager _itemManager;
    private readonly IItemRepository _itemRepository;
    private readonly IWorld _world;

    private readonly CreationBonuses _creation;

    public GiveItemCommand(IItemManager itemManager, IItemRepository itemRepository, IWorld world, CreationBonuses creation)
    {
        _creation = creation;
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

            var instance = _itemManager.CreateItem(item, context.Arguments.Count);
            instance.PlayerId = context.Player.Player.Id;
            _creation.Draw(item, instance);
            // Add item to players inventory
            if (!await PlayerEntity.GiveAsync(target, instance))
            {
                // No space left in inventory, drop item with player name
                context.Player.SendText(Texts.Gm.NoRoom);
                return;
            }

            GmCommandChange.Note($"{target.Name}: given item {item.Id} x{context.Arguments.Count}{CreationBonuses.ForTheLog(instance)}");
        }
    }
}

public class GiveCommandOptions
{
    [Value(0)] public string Target { get; set; } = "$self";

    [Value(1)] public uint ItemId { get; set; }

    [Value(2)] public byte Count { get; set; } = 1;
}
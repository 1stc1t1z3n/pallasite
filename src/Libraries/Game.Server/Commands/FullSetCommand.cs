using System.Globalization;
using CommandLine;
using Pallasite.Game.PlayerUtils;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Commands;

[Command("full_set", "Gives a full set of equipment for the target's class +9")]
public class FullSetCommand : ICommandHandler<FullSetCommandOptions>
{
    private readonly IItemRepository _itemRepository;
    private readonly IWorld _world;

    private const uint HAIR_BASE_ID = 73001;

    private static readonly uint[] SharedItems = [13069, 17209, 14209, 15229, 16209];
    private static readonly uint[] WarriorItems = [12249, 189, 3169, 11299, HAIR_BASE_ID];
    private static readonly uint[] NinjaItems = [12389, 189, 1139, 2189, 11499, HAIR_BASE_ID + 250];
    private static readonly uint[] SuraItems = [12529, 189, 11699, HAIR_BASE_ID + 500];
    private static readonly uint[] ShamanItems = [12669, 5129, 11899, HAIR_BASE_ID + 750];

    private readonly IItemManager _items;

    public FullSetCommand(IItemRepository itemRepository, IWorld world, IItemManager items)
    {
        _items = items;
        _itemRepository = itemRepository;
        _world = world;
    }

    public async Task ExecuteAsync(CommandContext<FullSetCommandOptions> context)
    {
        var target = string.Equals(context.Arguments.Target, "$self", StringComparison.OrdinalIgnoreCase)
            ? context.Player
            : _world.GetPlayer(context.Arguments.Target);

        if (target is null)
        {
            context.Player.SendText(Texts.Gm.TargetNotFound);
            return;
        }

        var given = new List<uint>();
        try
        {
            await GiveSetAsync(context, target, given);
        }
        finally
        {
            // in the line of the command also when it stops half way
            GmCommandChange.Note($"{target.Name}: given items {GmCommandChange.Listed(given.ConvertAll(x => x.ToString(CultureInfo.InvariantCulture)))}");
        }
    }

    private ItemInstance New(uint id, IPlayerEntity target)
    {
        var instance = ItemBonuses.New(_items, id);
        instance.PlayerId = target.Player.Id;
        return instance;
    }

    private async Task GiveSetAsync(CommandContext<FullSetCommandOptions> context, IPlayerEntity target, List<uint> given)
    {
        foreach (var item in SharedItems)
        {
            var instance = New(item, target);
            if (!await target.Inventory.PlaceItemAsync(instance))
            {
                context.Player.SendText(Texts.Gm.NoRoom);
                return;
            }

            await instance.PersistAsync(_itemRepository);
            target.SendItem(instance);
            given.Add(item);
        }

        var jobItems = target.Player.PlayerClass.GetClass() switch
        {
            EPlayerClass.WARRIOR => WarriorItems,
            EPlayerClass.NINJA => NinjaItems,
            EPlayerClass.SURA => SuraItems,
            EPlayerClass.SHAMAN => ShamanItems,
            EPlayerClass.LYCAN => [], // no claws nor armour of his in the item table: the shared pieces only
            _ => throw new ArgumentOutOfRangeException(nameof(context),
                $"No default items for player job {target.Player.PlayerClass}")
        };
        foreach (var item in jobItems)
        {
            var instance = New(item, target);
            if (!await target.Inventory.PlaceItemAsync(instance))
            {
                context.Player.SendText(Texts.Gm.NoRoom);
                return;
            }

            await instance.PersistAsync(_itemRepository);
            target.SendItem(instance);
            given.Add(item);
        }
    }
}

public class FullSetCommandOptions
{
    [Value(0)] public string Target { get; set; } = "$self";
}

using System.Globalization;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game;

namespace Pallasite.Game.Commands;

/// <summary>The worn costumes, as the original's /costume (taking them off is done in the client)</summary>
[Command("costume", "Shows the costumes you wear")]
[CommandNoPermission]
public class CostumeCommand : ICommandHandler
{
    private readonly IItemManager _itemManager;

    public CostumeCommand(IItemManager itemManager)
    {
        _itemManager = itemManager;
    }

    public Task ExecuteAsync(CommandContext ctx)
    {
        var equipment = ctx.Player.Inventory.EquipmentWindow;
        ctx.Player.SendText(Texts.Commands.CostumeHeader);
        Show(ctx, Texts.Commands.CostumeBody, equipment.Costume);
        Show(ctx, Texts.Commands.CostumeHair, equipment.Hair);
        Show(ctx, Texts.Commands.CostumeWeapon, equipment.CostumeWeapon);
        return Task.CompletedTask;
    }

    private void Show(CommandContext ctx, Text slot, ItemInstance? item)
    {
        if (item is null) return;
        var proto = _itemManager.GetItem(item.ItemId);
        var name = proto is null ? item.ItemId.ToString(CultureInfo.InvariantCulture) :
            proto.TranslatedName.Length > 0 ? proto.TranslatedName : proto.Name;
        ctx.Player.SendText(slot, name);
    }
}

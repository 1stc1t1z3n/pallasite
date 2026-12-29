using CommandLine;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

/// <summary>For staff: the client opens a window with what a player of this process wears. The player is not told (S2-134)</summary>
[Command("view_equip", "Shows what a player wears (a name or a vid)")]
public class ViewEquipCommand(IWorld world) : ICommandHandler<ViewEquipOptions>
{
    public Task ExecuteAsync(CommandContext<ViewEquipOptions> context)
    {
        var target = world.GetPlayer(context.Arguments.Target) ?? (uint.TryParse(context.Arguments.Target, out var vid) ? world.GetPlayerById(vid) : null);
        // one who watches and is above him is nobody, with the same answer
        if (target is null || (target is PlayerEntity { StaffWatching: true } && target.IsHiddenFrom(context.Player)))
        {
            context.Player.SendText(Texts.Gm.TargetNotFound);
            return Task.CompletedTask;
        }

        var packet = new ViewEquip { Vid = target.Vid };
        foreach (var slot in Enum.GetValues<EquipmentSlot>())
        {
            if (target.Inventory.EquipmentWindow.GetItem(slot) is not { } item) continue;
            var place = packet.Items[(int)slot];
            (place.ItemId, place.Count) = (item.ItemId, item.Count);
            item.Sockets.AsSpan(0, ItemInstance.SOCKET_COUNT).CopyTo(place.Sockets);
            for (var i = 0; i < ItemInstance.ATTRIBUTE_COUNT; i++)
            {
                (place.Bonuses[i].BonusId, place.Bonuses[i].Value) = (item.Attributes[i].Type, item.Attributes[i].Value);
            }
        }

        context.Player.Connection.Send(packet);
        GmCommandChange.Note($"{target.Name}: looked at what he wears");
        return Task.CompletedTask;
    }
}

public class ViewEquipOptions
{
    [Value(0, Required = true)] public string Target { get; set; } = "";
}

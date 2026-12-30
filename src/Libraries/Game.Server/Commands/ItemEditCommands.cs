using System.Globalization;
using CommandLine;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Commands;

// Staff: change the sockets and bonuses of an item in the staff member's own bag, by its cell (0 is the first). The bonuses are drawn by the
// server's own tables, as the items that add and change them do. Only a cell of the bag is edited, never an equipped item
internal static class ItemEditHelper
{
    /// <summary>The item of the cell, when it may be changed now; the refusal is said here</summary>
    public static (PlayerEntity Player, ItemInstance Item, ItemData Proto)? Find(IPlayerEntity holder, IItemManager items, int cell)
    {
        if (holder is not PlayerEntity player) return null;
        if (player.OwnShop is not null || player.Trade is not null)
        {
            player.SendText(Texts.Gm.ItemBusy);
            return null;
        }

        var item = cell >= 0 && cell < player.Inventory.Size ? player.GetItem(WindowType.INVENTORY, (ushort)cell) : null;
        if (item is null || items.GetItem(item.ItemId) is not { } proto)
        {
            player.SendText(Texts.Gm.ItemCellEmpty, cell);
            return null;
        }

        if (player.IsHeld(item)) // a write of it in flight, the sash window, a key, an ended item
        {
            player.SendText(Texts.Gm.ItemBusy);
            return null;
        }

        return (player, item, proto);
    }

    public static string List(ItemAttribute[] bonuses) =>
        GmCommandChange.Listed([.. bonuses.Where(a => a.Type != 0).Select(a => string.Create(CultureInfo.InvariantCulture, $"{(EApplyType)a.Type} {a.Value}"))]);

    public static async Task SaveAsync(PlayerEntity player, ItemInstance item, int[] sockets, ItemAttribute[] bonuses, string what)
    {
        await player.RefineAsync([], item, 0, false, 0, (sockets, bonuses), reason: MoveReason.GmCommand);
        GmCommandChange.Note($"{player.Name}: item {item.ItemId} {what}");
        player.SendText(Texts.Gm.ItemChanged);
    }
}

[Command("set_socket", "Sets a socket of an item in your bag: /set_socket <cell> <socket 0-2> <value>")]
internal sealed class SetSocketCommand(IItemManager items) : ICommandHandler<SetSocketOptions>
{
    public async Task ExecuteAsync(CommandContext<SetSocketOptions> context)
    {
        var args = context.Arguments;
        if (args.Socket is < 0 or >= ItemInstance.SOCKET_COUNT || args.Value < 0)
        {
            context.Player.SendText(Texts.Gm.ValueInvalid);
            return;
        }

        if (ItemEditHelper.Find(context.Player, items, args.Cell) is not var (player, item, _)) return;
        if (item.Count > 1) // a stack would give every one of it the socket
        {
            player.SendText(Texts.Gm.ItemNotChangeable);
            return;
        }

        var sockets = (int[])item.Sockets.Clone();
        sockets[args.Socket] = args.Value;
        await ItemEditHelper.SaveAsync(player, item, sockets, item.Attributes, $"socket {args.Socket}: {item.Sockets[args.Socket]} -> {args.Value}");
    }
}

[Command("socketitem", "Gives an item with open sockets: /socketitem <item vnum> [1 or 2; anything else: 3]")]
internal sealed class SocketItemCommand(IItemManager items) : ICommandHandler<SocketItemOptions>
{
    public async Task ExecuteAsync(CommandContext<SocketItemOptions> context)
    {
        if (items.GetItem(context.Arguments.Vnum) is not { } proto)
        {
            context.Player.SendText(Texts.Gm.ItemNotFound);
            return;
        }

        if (!MetinStones.TakesStones(proto))
        {
            context.Player.SendText(Texts.Gm.ItemNotChangeable);
            return;
        }

        var open = context.Arguments.Sockets is 1 or 2 ? context.Arguments.Sockets : ItemInstance.SOCKET_COUNT;
        var instance = items.CreateItem(proto, 1);
        for (var i = 0; i < open; i++) instance.Sockets[i] = 1;
        instance.PlayerId = context.Player.Player.Id;
        if (!await PlayerEntity.GiveAsync(context.Player, instance))
        {
            context.Player.SendText(Texts.Gm.NoRoom);
            return;
        }

        GmCommandChange.Note($"{context.Player.Name}: given item {proto.Id} with {open} open socket(s)");
    }
}

[Command("add_socket", "Opens a socket of a weapon or armour in your bag: /add_socket <cell>")]
internal sealed class AddSocketCommand(IItemManager items) : ICommandHandler<ItemCellOptions>
{
    public async Task ExecuteAsync(CommandContext<ItemCellOptions> context)
    {
        if (ItemEditHelper.Find(context.Player, items, context.Arguments.Cell) is not var (player, item, proto)) return;
        var free = Array.IndexOf(item.Sockets, 0);
        if (!MetinStones.TakesStones(proto) || free < 0)
        {
            player.SendText(Texts.Gm.ItemNotChangeable);
            return;
        }

        var sockets = (int[])item.Sockets.Clone();
        sockets[free] = 1; // an open place
        await ItemEditHelper.SaveAsync(player, item, sockets, item.Attributes, $"socket {free} opened");
    }
}

[Command("add_attr", "Adds a random bonus to an item in your bag: /add_attr <cell>")]
internal sealed class AddAttributeCommand(IItemManager items, ItemAttributeTables tables) : ICommandHandler<ItemCellOptions>
{
    public async Task ExecuteAsync(CommandContext<ItemCellOptions> context)
    {
        if (ItemEditHelper.Find(context.Player, items, context.Arguments.Cell) is not var (player, item, proto)) return;
        var bonuses = (ItemAttribute[])item.Attributes.Clone();
        var before = ItemBonuses.Count(bonuses);
        if (ItemBonuses.AttributeSet(proto) >= 0) ItemBonuses.Add(tables.Normal, proto, bonuses, player.RollInclusive);
        if (ItemBonuses.Count(bonuses) == before)
        {
            player.SendText(Texts.Gm.ItemNotChangeable);
            return;
        }

        await ItemEditHelper.SaveAsync(player, item, item.Sockets, bonuses, $"bonus added: {(EApplyType)bonuses[before].Type} {bonuses[before].Value}");
    }
}

[Command("change_attr", "Draws the bonuses of an item in your bag anew: /change_attr <cell>")]
internal sealed class ChangeAttributeCommand(IItemManager items, ItemAttributeTables tables) : ICommandHandler<ItemCellOptions>
{
    public async Task ExecuteAsync(CommandContext<ItemCellOptions> context)
    {
        if (ItemEditHelper.Find(context.Player, items, context.Arguments.Cell) is not var (player, item, proto)) return;
        if (ItemBonuses.AttributeSet(proto) < 0 || ItemBonuses.Count(item.Attributes) == 0 || tables.Normal.Count == 0)
        {
            player.SendText(Texts.Gm.ItemNotChangeable);
            return;
        }

        var bonuses = (ItemAttribute[])item.Attributes.Clone();
        ItemBonuses.Change(tables.Normal, proto, bonuses, ItemBonuses.ChangeLevels, player.RollInclusive);
        await ItemEditHelper.SaveAsync(player, item, item.Sockets, bonuses, $"bonuses drawn anew: {ItemEditHelper.List(item.Attributes)} -> {ItemEditHelper.List(bonuses)}");
    }
}

[Command("polyitem", "Gives the polymorph item of a monster: /polyitem <monster vnum>")]
internal sealed class PolymorphItemCommand(IItemManager items, IMonsterManager monsters) : ICommandHandler<PolymorphItemOptions>
{
    private const uint PlainMarble = 70104; // for a monster with no polymorph item of its own

    public async Task ExecuteAsync(CommandContext<PolymorphItemOptions> context)
    {
        if (monsters.GetMonster(context.Arguments.Vnum) is not { } monster)
        {
            context.Player.SendText(Texts.Gm.MonsterUnknown);
            return;
        }

        var vnum = monster.PolymorphItemId != 0 ? monster.PolymorphItemId : PlainMarble;
        if (items.GetItem(vnum) is not { } proto)
        {
            context.Player.SendText(Texts.Gm.ItemNotFound);
            return;
        }

        var instance = items.CreateItem(proto, 1);
        instance.Sockets[0] = (int)monster.Id;
        instance.PlayerId = context.Player.Player.Id;
        if (!await PlayerEntity.GiveAsync(context.Player, instance))
        {
            context.Player.SendText(Texts.Gm.NoRoom);
            return;
        }

        GmCommandChange.Note($"{context.Player.Name}: given item {vnum} of monster {monster.Id}");
    }
}

internal sealed class SetSocketOptions
{
    [Value(0, Required = true)] public int Cell { get; set; }
    [Value(1, Required = true)] public int Socket { get; set; }
    [Value(2, Required = true)] public int Value { get; set; }
}

internal sealed class SocketItemOptions
{
    [Value(0, Required = true)] public uint Vnum { get; set; }
    [Value(1)] public int Sockets { get; set; }
}

internal sealed class ItemCellOptions
{
    [Value(0, Required = true)] public int Cell { get; set; }
}

internal sealed class PolymorphItemOptions
{
    [Value(0, Required = true)] public uint Vnum { get; set; }
}

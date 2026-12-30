using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

// The scroll of return (a scroll of the item table, first value 2): the first use marks where the player stands and the scroll stays in the bag; the second
// brings him back to the mark and is used up. The mark lives in the item, in its sockets, so it goes with the item to storage, a trade or the market
public partial class PlayerEntity
{
    /// <summary>The first socket of a marked scroll: a number no table has in a socket, so a scroll that comes with its own sockets is not marked by them</summary>
    internal const int ScrollMarkSign = 0x4D41524B;

    /// <summary>A scroll with a mark: socket 0 is <see cref="ScrollMarkSign"/>, sockets 1 and 2 the x and y of the place as the world has them</summary>
    internal static bool IsMarked(ItemInstance scroll)
    {
        ArgumentNullException.ThrowIfNull(scroll);
        return scroll.Sockets is { Length: ItemInstance.SOCKET_COUNT } s && s[0] == ScrollMarkSign && s[1] >= 0 && s[2] >= 0;
    }

    /// <summary>He stands on a map of the world where anybody may arrive: not in a copy, a match, or on a map that is closed or only copied</summary>
    private bool OnOpenGround => CopyPlace is null && Map is not (null or Pallasite.Game.World.Map { IsCopy: true }) && !InMatch && MayEnter(Map.Name) &&
        _onlyCopied?.IsOnlyCopied(Map.Name) != true;

    internal async Task ReadReturnScrollAsync(ItemInstance scroll)
    {
        ArgumentNullException.ThrowIfNull(scroll);
        _simulation?.AssertTick();
        if (!OnOpenGround)
        {
            this.SendText(Texts.Items.ScrollNotHere);
            return;
        }

        // a scroll with a time limit keeps its end or its duration in sockets 0 and 1, and a scroll with sockets of another kind keeps them: neither is written over
        if (HasTimeLimit(scroll) || (scroll.Sockets.Any(s => s != 0) && !IsMarked(scroll)))
        {
            this.SendText(Texts.Items.ScrollCannotMark);
            return;
        }

        if (!IsMarked(scroll))
        {
            await MarkScrollAsync(scroll);
            return;
        }

        var (x, y) = (scroll.Sockets[1], scroll.Sockets[2]);
        var destination = _world.GetMapAt((uint)x, (uint)y);
        if (destination is null)
        {
            // a map that is gone: told, and the scroll is unmarked, so the next use marks again
            await RefineAsync([], scroll, 0, false, 0, (new int[ItemInstance.SOCKET_COUNT], scroll.Attributes), reason: MoveReason.ReturnScrollMarked);
            this.SendText(Texts.Items.ScrollMarkGone);
            return;
        }

        // the questions about the place come before the scroll is used up: nothing goes without a journey
        if (WhyNotEnter(destination.Name) is { } closed)
        {
            this.SendText(closed.Text, closed.Argument);
            return;
        }

        if (WhyNotArrive(destination) is { } nobody)
        {
            this.SendText(nobody);
            return;
        }

        if (WhyNotTravel(afterFight: true) is { } why)
        {
            if (why.Text is { } text) this.SendText(text, why.Argument);
            return;
        }

        using (BeginPaying()) // no portal or NPC takes him while the scroll is written; TryTravel is called after it
        {
            await UseOneAsync(scroll);
        }

        TryTravel(x, y, afterFight: true);
    }

    private bool HasTimeLimit(ItemInstance scroll) =>
        _itemManager.GetItem(scroll.ItemId) is { } proto &&
        proto.Limits.Any(l => (ELimitType)l.Type is ELimitType.REAL_TIME or ELimitType.REAL_TIME_START_FIRST_USE or ELimitType.TIMER_BASED_ON_WEAR);

    /// <summary>One of a pile, split off into the first free place of the bag; null with no room</summary>
    private async Task<ItemInstance?> SplitOneOffAsync(ItemInstance stack)
    {
        var part = new ItemInstance { ItemId = stack.ItemId, Count = 1 };
        var place = -1;
        for (var position = 0; position < Inventory.Size && place < 0; position++)
        {
            if (Inventory.IsSpaceAvailable(part, (ushort)position)) place = position;
        }

        return place < 0 || !await SplitStackAsync(stack, (ushort)place, 1)
            ? null
            : Inventory.Items.FirstOrDefault(i => !ReferenceEquals(i, stack) && i.Window == WindowType.INVENTORY && i.Position == place &&
                                                  i.ItemId == stack.ItemId);
    }

    private async Task MarkScrollAsync(ItemInstance scroll)
    {
        if (Dead || !CanReceiveReward) return;
        var target = scroll;
        if (scroll.Count > 1)
        {
            // a mark goes on one scroll: one is split off the stack, and that one is marked
            if (await SplitOneOffAsync(scroll) is not { } split)
            {
                this.SendText(Texts.Items.ScrollNoRoom);
                return;
            }

            target = split;
        }

        await RefineAsync([], target, 0, false, 0, ([ScrollMarkSign, PositionX, PositionY], target.Attributes), reason: MoveReason.ReturnScrollMarked);
        this.SendText(Texts.Items.ScrollMarked);
    }
}

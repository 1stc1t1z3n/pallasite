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

    internal async Task ReadReturnScrollAsync(ItemInstance scroll)
    {
        ArgumentNullException.ThrowIfNull(scroll);
        _simulation?.AssertTick();
        if (CopyPlace is not null || InRound || Map is not { } here || !MayEnter(here.Name) || _onlyCopied?.IsOnlyCopied(here.Name) == true)
        {
            this.SendText(Texts.Items.ScrollNotHere);
            return;
        }

        if (!IsMarked(scroll))
        {
            await MarkScrollAsync(scroll);
            return;
        }

        var (x, y) = (scroll.Sockets[1], scroll.Sockets[2]);
        if (_world.GetMapAt((uint)x, (uint)y) is null)
        {
            // a map that is gone: told, and the scroll is unmarked, so the next use marks again
            await RefineAsync([], scroll, 0, false, 0, (new int[ItemInstance.SOCKET_COUNT], scroll.Attributes));
            this.SendText(Texts.Items.ScrollMarkGone);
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

    private async Task MarkScrollAsync(ItemInstance scroll)
    {
        if (Dead || !CanReceiveReward) return;
        var target = scroll;
        if (scroll.Count > 1)
        {
            // a mark goes on one scroll: one is split off the stack to the first free place, and that one is marked
            var part = new ItemInstance { ItemId = scroll.ItemId, Count = 1 };
            var place = -1;
            for (var position = 0; position < Inventory.Size && place < 0; position++)
            {
                if (Inventory.IsSpaceAvailable(part, (ushort)position)) place = position;
            }

            if (place < 0 || !await SplitStackAsync(scroll, (ushort)place, 1) ||
                Inventory.Items.FirstOrDefault(i => !ReferenceEquals(i, scroll) && i.Window == WindowType.INVENTORY && i.Position == place &&
                                                    i.ItemId == scroll.ItemId) is not { } split)
            {
                this.SendText(Texts.Items.ScrollNoRoom);
                return;
            }

            target = split;
        }

        await RefineAsync([], target, 0, false, 0, ([ScrollMarkSign, PositionX, PositionY], target.Attributes));
        this.SendText(Texts.Items.ScrollMarked);
    }
}

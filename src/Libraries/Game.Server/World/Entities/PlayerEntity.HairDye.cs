using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quest;

namespace Pallasite.Game.World.Entities;

/// <summary>The hair dyes and the bleach (docs/design/items/hair-dye.md)</summary>
public partial class PlayerEntity
{
    private const string ColorFlag = "color", NextDyeFlag = "next";
    private const int DyeWaitLevels = 3;
    private bool _dyeing;

    private QuestState? DyeFlags => GetQuestInstance<HairDyeQuest>()?.Flags;

    /// <summary>The colour of the hair with no hair style on: 0 is the one he was born with</summary>
    private uint HairColor => (uint)(DyeFlags?.GetFlag(ColorFlag) ?? 0);

    /// <summary>
    /// A hair style put on ends the dye: the colour goes in the same unit as the item's row, the wait for the next dye stays. Nothing is
    /// written when there is no colour, as in a swap of two styles (no dye is taken with one on).
    /// </summary>
    private async Task PutOnHairStyleAsync(ItemInstance style, ushort position)
    {
        var flags = HairColor == 0 ? null : DyeFlags;
        var before = (int)HairColor;
        using var unit = flags is null ? default : BeginCommitUnit();
        flags?.SetFlag(ColorFlag, 0);
        try
        {
            Inventory.SetEquipment(style, position);
            await style.SetAsync(_cacheManager, Player.Id, WindowType.INVENTORY, position, _itemRepository);
            await unit.CommitAsync();
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
        {
            flags?.SetFlag(ColorFlag, before);
            throw;
        }
    }

    /// <summary>
    /// One dye or bleach of the stack and the colour, in one unit. A dye waits three levels from the last one; the bleach goes at any time and
    /// takes the wait with it. Refused with a hair style on, and then nothing is spent.
    /// </summary>
    internal async Task DyeHairAsync(ItemInstance item, int color)
    {
        if (Dead || DyeFlags is not { } flags || _dyeing) return;
        var next = flags.GetFlag(NextDyeFlag);
        if (Inventory.EquipmentWindow.Hair is not null)
        {
            this.SendText(Texts.Items.DyeHairStyleOn);
            return;
        }

        if (color != 0 && GetPoint(EPoint.LEVEL) < next)
        {
            this.SendText(Texts.Items.DyeTooSoon, next);
            return;
        }

        var (before, beforeNext) = (0, 0);
        _dyeing = true;
        try
        {
            await UseOneAsync(item,
                effect: () =>
                {
                    (before, beforeNext) = (flags.GetFlag(ColorFlag), flags.GetFlag(NextDyeFlag)); // as they are when the unit takes them
                    flags.SetFlag(ColorFlag, color);
                    flags.SetFlag(NextDyeFlag, color == 0 ? 0 : (int)GetPoint(EPoint.LEVEL) + DyeWaitLevels);
                    Player.HairPart = (uint)color; // the player row of the unit has it too
                },
                undo: () =>
                {
                    flags.SetFlag(ColorFlag, before);
                    flags.SetFlag(NextDyeFlag, beforeNext);
                    Player.HairPart = (uint)before;
                });
        }
        finally
        {
            _dyeing = false;
        }

        this.SendCharacterUpdate();
    }
}

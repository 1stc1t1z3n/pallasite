using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Extensions;
using Pallasite.Game.Quest;

namespace Pallasite.Game.World.Entities;

/// <summary>The hair dyes and the bleach (docs/design/hair-dye.md)</summary>
public partial class PlayerEntity
{
    private const string ColorFlag = "color", NextDyeFlag = "next";
    private const int DyeWaitLevels = 3;
    private bool _dyeing;

    private QuestState? DyeFlags => GetQuestInstance<HairDyeQuest>()?.Flags;

    /// <summary>The colour of the hair with no hair style on: 0 is the one he was born with</summary>
    private uint HairColor => (uint)(DyeFlags?.GetFlag(ColorFlag) ?? 0);

    /// <summary>
    /// One dye or bleach of the stack and the colour, in one unit. A dye waits three levels from the last one; the bleach goes at any time and
    /// takes the wait with it. Refused with a hair style on, and then nothing is spent.
    /// </summary>
    internal async Task DyeHairAsync(ItemInstance item, int color)
    {
        if (Dead || DyeFlags is not { } flags || _dyeing) return;
        var level = (int)GetPoint(EPoint.LEVEL);
        var next = flags.GetFlag(NextDyeFlag);
        if (Inventory.EquipmentWindow.Hair is not null)
        {
            this.SendText(Texts.Items.DyeHairStyleOn);
            return;
        }

        if (color != 0 && level < next)
        {
            this.SendText(Texts.Items.DyeTooSoon, next);
            return;
        }

        var before = flags.GetFlag(ColorFlag);
        _dyeing = true;
        try
        {
            await UseOneAsync(item,
                effect: () =>
                {
                    flags.SetFlag(ColorFlag, color);
                    flags.SetFlag(NextDyeFlag, color == 0 ? 0 : level + DyeWaitLevels);
                    Player.HairPart = (uint)color; // the player row of the unit has it too
                },
                undo: () =>
                {
                    flags.SetFlag(ColorFlag, before);
                    flags.SetFlag(NextDyeFlag, next);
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

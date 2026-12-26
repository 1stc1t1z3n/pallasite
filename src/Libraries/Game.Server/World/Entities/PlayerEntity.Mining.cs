using Pallasite.API.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Persistence;
using Pallasite.Game.Skills;

namespace Pallasite.Game.World.Entities;

// Mining (docs/design/mining.md): what the player carries for it. The rules are in Mining.MiningService.
public partial class PlayerEntity
{
    private Mining.MiningService? _mining;
    private ItemInstance? _pickChecked;
    private int _pickGrade = -1;

    /// <summary>The dig he has going, null when none; the tick only</summary>
    internal Mining.DigSession? Digging { get; set; }

    /// <summary>The pace of his clicks on veins</summary>
    internal Mining.DigPace DigPace { get; } = new();

    /// <summary>
    /// The grade (0 to 9) of the pickaxe in his hand, -1 when there is none: worked out when the weapon changes (another item in the place), not at every
    /// click and tick
    /// </summary>
    internal int PickaxeGrade
    {
        get
        {
            var weapon = Inventory.EquipmentWindow.Weapon;
            if (!ReferenceEquals(weapon, _pickChecked))
            {
                _pickChecked = weapon;
                _pickGrade = weapon is null ? -1 : (_mining ??= Services.GetRequiredService<Mining.MiningService>()).GradeOf(weapon.ItemId);
            }

            return _pickGrade;
        }
    }

    /// <summary>The level of a skill, 0 when he has none (or no skill is asked for)</summary>
    internal int SkillLevelOf(int skill) => skill > 0 && Skills is PlayerSkills skills ? (int)skills.GetSkillLevel((ESkill)skill) : 0;

    /// <summary>
    /// A smelting in one write unit: the ore (<paramref name="pieces"/> of its stack), the spirit stone (one piece, when there is one) and the yang leave, and
    /// <paramref name="refined"/> (null: the smelting failed) comes, all or nothing. What happens to the count of the stone and to the yang is put back when the
    /// database refuses; any other failure (it may come after the commit) gives nothing back and ends the session, as everywhere.
    /// </summary>
    internal async Task<Granted> SmeltAsync(ItemInstance ore, byte pieces, ItemInstance? stone, uint price, ItemInstance? refined)
    {
        var (stoneCount, stoneGone, charged) = (stone?.Count ?? 0, false, 0u);
        if (stone is not null) Bag.Mark(stone);
        try
        {
            Granted granted;
            try
            {
                granted = await GrantAsync(new Grant(refined is null ? [] : [refined], Spend: ore, SpendCount: pieces, InUnit: () =>
                {
                    try
                    {
                        if (stone is not null)
                        {
                            if (stone.Count > 1)
                            {
                                stone.Count--;
                                QueueItem(stone);
                            }
                            else
                            {
                                QueueItemDelete(stone);
                                stoneGone = true;
                            }
                        }

                        if (price > 0)
                        {
                            var before = Player.Gold;
                            AddPoint(EPoint.GOLD, -(int)price);
                            charged = before - Player.Gold;
                        }
                    }
                    catch
                    {
                        // a step of the unit itself failed, before any await: put back here and nowhere else
                        if (stone is not null) stone.Count = stoneCount;
                        Player.Gold += charged;
                        throw;
                    }
                }));
            }
            catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
            {
                if (stone is not null) stone.Count = stoneCount; // the unit was refused: the stone and the yang are as they were. Any other failure may come after the commit: nothing is given back and the session ends
                Player.Gold += charged;
                throw;
            }

            if (granted.Done && stone is not null)
            {
                if (stoneGone) await RemoveAndForgetAsync(stone);
                else this.SendItem(stone);
            }

            return granted;
        }
        finally
        {
            if (stone is not null) Bag.Unmark(stone);
        }
    }
}

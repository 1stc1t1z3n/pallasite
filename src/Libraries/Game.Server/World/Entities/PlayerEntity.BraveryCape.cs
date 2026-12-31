using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Core.Utils;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.AI;

namespace Pallasite.Game.World.Entities;

/// <summary>The Bravery Cape and its kin (docs/design/items/bravery-cape.md)</summary>
public partial class PlayerEntity
{
    private const int CapeReach = 5000; // 50 m
    private const int CapeChance = 80; // in percent, drawn for each monster

    /// <summary>One cape of the stack and the idle monsters around come for him; not in a safe zone, where nothing is spent</summary>
    internal async Task UseBraveryCapeAsync(ItemInstance cape)
    {
        if (Dead) return;
        if (this.PositionIsAttr(EMapAttributes.NON_PVP))
        {
            this.SendText(Texts.Items.CapeNotHere);
            return;
        }

        await UseOneAsync(cape);
        LureMonsters(); // only after the unit has held: a refused write calls nobody
    }

    private void LureMonsters()
    {
        if (Dead) return;
        foreach (var near in NearbyEntities)
        {
            if (near is MonsterEntity { Dead: false, Proto.Type: EEntityType.MONSTER, Behaviour: SimpleBehaviour ai } monster &&
                MathUtils.Distance(PositionX, PositionY, monster.PositionX, monster.PositionY) <= CapeReach &&
                RollInclusive(1, 100) <= CapeChance)
            {
                ai.Lure(this);
            }
        }
    }
}

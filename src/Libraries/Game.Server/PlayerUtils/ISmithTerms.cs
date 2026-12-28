using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.Game.Persistence;

namespace Pallasite.Game.PlayerUtils;

/// <summary>A smith with terms of his own (a dungeon's, a guild's): the refine itself is the ordinary one (<see cref="ItemRefinement"/>)</summary>
internal interface ISmithTerms
{
    IEntity Npc { get; }

    /// <summary>Why he is not there any more (null: he is, or the distance says it)</summary>
    Text? Left => null;

    /// <summary>Why he does not take this piece from this character (null: he does)</summary>
    Text? Refuses(uint character, ItemData proto);

    /// <summary>The row of the refine table as he offers it</summary>
    RefineRow Terms(RefineRow row);

    /// <summary>What he says with the window: the chance ({0}) and, if it wants it, the fee ({1})</summary>
    Text Asks { get; }

    void Spend(uint character)
    {
    }

    /// <summary>The write was refused: nothing happened</summary>
    void GiveBack(uint character)
    {
    }

    /// <summary>What a guild gets out of this fee, written with the refine; null: nothing</summary>
    GuildMoney? Share(uint fee) => null;

    /// <summary>The pieces a kind of smith works: "weapon", "armor" (body armour, shield, helmet) or anything else worn</summary>
    static bool Takes(string kind, ItemData proto)
    {
        const EWearFlags armorFlags = EWearFlags.BODY | EWearFlags.HEAD | EWearFlags.SHIELD;
        var weapon = proto.Type == (byte)EItemType.WEAPON;
        var armor = proto.Type == (byte)EItemType.ARMOR && (proto.WearFlags & (uint)armorFlags) != 0;
        return kind switch { "weapon" => weapon, "armor" => armor, _ => !weapon && !armor && proto.WearFlags != 0 };
    }
}

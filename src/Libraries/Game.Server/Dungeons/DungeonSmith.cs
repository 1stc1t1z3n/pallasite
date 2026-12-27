using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// The smith of a rest floor, while the rest lasts (docs/design/dungeon-pieces.md, P10): who he takes and on what terms. The raise itself is the
/// ordinary one (<see cref="ItemRefinement"/>); the tries are the run's, by character, so a lost connection gives no second one
/// </summary>
internal sealed class DungeonSmith(PhaseSmiths rules, string takes, IEntity npc, Dictionary<uint, int> tries)
{
    public IEntity Npc => npc;

    /// <summary>The rest is over: an offer of his that waits is refused</summary>
    public bool Gone { get; set; }

    /// <summary>Why he does not take this piece from this character (null: he does)</summary>
    public Text? Refuses(uint character, ItemData proto) =>
        Gone ? Texts.Dungeons.SmithGone
        : tries.GetValueOrDefault(character) >= rules.TriesEach ? Texts.Dungeons.SmithNoTry
        : Takes(proto) ? null : Texts.Dungeons.SmithNotHisKind;

    /// <summary>The row of the refine table as he offers it</summary>
    public RefineRow Terms(RefineRow row) =>
        new(rules.Yang ? row.Cost : 0, Math.Min(100, row.Probability + rules.ChancePlus), rules.Materials ? row.Materials : []);

    public void Spend(uint character) => tries[character] = tries.GetValueOrDefault(character) + 1;

    /// <summary>The write was refused: nothing happened, so the try is his again</summary>
    public void GiveBack(uint character) => tries[character]--;

    private bool Takes(ItemData proto)
    {
        const EWearFlags armorFlags = EWearFlags.BODY | EWearFlags.HEAD | EWearFlags.SHIELD;
        var weapon = proto.Type == (byte)EItemType.WEAPON;
        var armor = proto.Type == (byte)EItemType.ARMOR && (proto.WearFlags & (uint)armorFlags) != 0;
        return takes switch { "weapon" => weapon, "armor" => armor, _ => !weapon && !armor && proto.WearFlags != 0 };
    }
}

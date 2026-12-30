using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Items;

namespace Pallasite.Game.PlayerUtils;

/// <summary>
/// What a class is, for the rules that need more than its number. A class that is not here throws when it is asked about:
/// no rule gives it another class's answer. The look of a character gives its class (<c>GetClass</c>).
/// </summary>
/// <param name="Name">As in <c>Game:NewCharacter:Items</c> and in the logs</param>
/// <param name="AntiFlag">The flag of an item this class cannot use; none for the Lycan, which has no flag of its own (<see cref="CanUse"/>)</param>
/// <param name="StrongAgainst">The attacker's bonus against a player of this class; null when no item gives one</param>
/// <param name="ResistanceAgainst">The victim's resistance to a player of this class; null when no item gives one</param>
/// <param name="FirstSkill">The number of the first skill of the first path, the second path starting 15 above; null without skills</param>
internal readonly record struct ClassRules(
    string Name, EAntiFlags AntiFlag, EPoint? StrongAgainst, EPoint? ResistanceAgainst, int? FirstSkill)
{
    private const EAntiFlags Classic = EAntiFlags.WARRIOR | EAntiFlags.ASSASSIN | EAntiFlags.SURA | EAntiFlags.SHAMAN;

    /// <summary>
    /// A class the server holds. A byte from a client never goes in unchecked: the caller asks first whether it is a class
    /// (and, for the Lycan, whether it is on), since another number throws.
    /// </summary>
    public static ClassRules Of(EPlayerClass @class) => @class switch
    {
        EPlayerClass.WARRIOR => new("Warrior", EAntiFlags.WARRIOR, EPoint.ATTACK_BONUS_WARRIOR, EPoint.RESIST_WARRIOR, 1),
        EPlayerClass.NINJA => new("Assassin", EAntiFlags.ASSASSIN, EPoint.ATTACK_BONUS_ASSASSIN, EPoint.RESIST_ASSASSIN, 31),
        EPlayerClass.SURA => new("Sura", EAntiFlags.SURA, EPoint.ATTACK_BONUS_SURA, EPoint.RESIST_SURA, 61),
        EPlayerClass.SHAMAN => new("Shaman", EAntiFlags.SHAMAN, EPoint.ATTACK_BONUS_SHAMAN, EPoint.RESIST_SHAMAN, 91),
        EPlayerClass.LYCAN => new("Lycan", 0, null, null, null),
        _ => throw new ArgumentOutOfRangeException(nameof(@class), @class, "a class without rules"),
    };

    /// <summary>
    /// Whether the class may wear an item (the sex is another question). A classic class: the item does not have its flag. The
    /// Lycan (our choice): an item closed to one, two or three of the four classes is closed to him, one closed to all four
    /// is his, one closed to none is everybody's; costumes are closed to him until they have a look for him.
    /// </summary>
    public bool CanUse(uint antiFlags, byte itemType)
    {
        if (AntiFlag != 0) return (antiFlags & (uint)AntiFlag) == 0;
        var closed = (EAntiFlags)antiFlags & Classic;
        return itemType != (byte)EItemType.COSTUME && (closed == 0 || closed == Classic);
    }

    /// <summary>The motions the server times a character by: the Lycan has none, and stands in with the male ninja's (our choice)</summary>
    public static EPlayerClassGendered MotionLook(EPlayerClassGendered look) =>
        look == EPlayerClassGendered.LYCAN_MALE ? EPlayerClassGendered.NINJA_MALE : look;
}

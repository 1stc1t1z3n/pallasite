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
        EPlayerClass.LYCAN => new("Lycan", 0, EPoint.ATTACK_BONUS_LYCAN, EPoint.RESIST_LYCAN, 170),
        _ => throw new ArgumentOutOfRangeException(nameof(@class), @class, "a class without rules"),
    };

    /// <summary>
    /// Whether the class may wear an item (the sex is another question). A classic class: the item does not have its flag. The Lycan
    /// (our choice): of the items only what is closed to none of the four classes, since one closed to all four may mean that nobody
    /// wears it, and no weapon of theirs (but the wedding's) nor a costume, which have no look for him. A claw is his. With the class
    /// on (<paramref name="lycan"/>) no classic class wears a claw, and an armour or helmet with his mark is his alone.
    /// </summary>
    public bool CanUse(uint antiFlags, byte itemType, byte subtype, bool lycan)
    {
        var flags = (EAntiFlags)antiFlags;
        var weapon = itemType == (byte)EItemType.WEAPON;
        var claw = weapon && subtype == (byte)EWeaponType.CLAW;
        var his = lycan && (flags & EAntiFlags.LYCAN) != 0 && IsArmourOrHelmet(itemType, subtype);
        if (AntiFlag != 0) return !(lycan && claw) && !his && (flags & AntiFlag) == 0;
        if (claw || his) return true;
        return itemType != (byte)EItemType.COSTUME && (!weapon || subtype == (byte)EWeaponType.WEDDING) && (flags & Classic) == 0;
    }

    /// <summary>The kinds of item his mark counts on: body armour (subtype 0) and helmets (1)</summary>
    public static bool IsArmourOrHelmet(byte itemType, byte subtype) => itemType == (byte)EItemType.ARMOR && subtype <= 1;

    /// <summary>The motions the server times a character by: the Lycan has none, and stands in with the male ninja's (our choice)</summary>
    public static EPlayerClassGendered MotionLook(EPlayerClassGendered look) =>
        look == EPlayerClassGendered.LYCAN_MALE ? EPlayerClassGendered.NINJA_MALE : look;

    /// <summary>The weapon whose motions time a blow: claws stand in with the daggers' (our choice)</summary>
    public static EWeaponType MotionWeapon(EWeaponType weapon) => weapon == EWeaponType.CLAW ? EWeaponType.DAGGER : weapon;
}

using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;

namespace Pallasite.Game.PlayerUtils;

/// <summary>
/// What a class is, for the rules that need more than its number. A class that is not here throws when it is asked about:
/// no rule gives it another class's answer. The look of a character gives its class (<c>GetClass</c>).
/// </summary>
/// <param name="Name">As in <c>Game:NewCharacter:Items</c> and in the logs</param>
/// <param name="AntiFlag">The flag of an item this class cannot use</param>
/// <param name="StrongAgainst">The attacker's bonus against a player of this class</param>
/// <param name="ResistanceAgainst">The victim's resistance to a player of this class</param>
/// <param name="FirstSkill">The number of the first skill of the first path; the second path starts 15 above</param>
internal readonly record struct ClassRules(
    string Name, EAntiFlags AntiFlag, EPoint StrongAgainst, EPoint ResistanceAgainst, int FirstSkill)
{
    public static ClassRules Of(EPlayerClass @class) => @class switch
    {
        EPlayerClass.WARRIOR => new("Warrior", EAntiFlags.WARRIOR, EPoint.ATTACK_BONUS_WARRIOR, EPoint.RESIST_WARRIOR, 1),
        EPlayerClass.NINJA => new("Assassin", EAntiFlags.ASSASSIN, EPoint.ATTACK_BONUS_ASSASSIN, EPoint.RESIST_ASSASSIN, 31),
        EPlayerClass.SURA => new("Sura", EAntiFlags.SURA, EPoint.ATTACK_BONUS_SURA, EPoint.RESIST_SURA, 61),
        EPlayerClass.SHAMAN => new("Shaman", EAntiFlags.SHAMAN, EPoint.ATTACK_BONUS_SHAMAN, EPoint.RESIST_SHAMAN, 91),
        _ => throw new ArgumentOutOfRangeException(nameof(@class), @class, "a class without rules"),
    };
}

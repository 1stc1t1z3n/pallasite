namespace Pallasite.API.Game.Types.Items;

public enum EItemType
{
    NONE = 0,
    WEAPON = 1,
    ARMOR = 2,
    USE = 3,
    METIN = 10,
    /// <summary>The special items (rings, gloves, coins...): the only type the two special slots take, with the wear flag <see cref="EWearFlags.UNIQUE"/></summary>
    UNIQUE = 16,
    ROD = 13,
    SKILLBOOK = 17,
    QUEST = 18,
    POLYMORPH = 19,
    PICK = 24,
    COSTUME = 28,
}

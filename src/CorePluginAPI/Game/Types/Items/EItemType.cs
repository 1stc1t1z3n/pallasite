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
    /// <summary>A chest that opens only with its key, dragged onto it; the two have the same first value</summary>
    TREASURE_BOX = 20,
    TREASURE_KEY = 21,
    /// <summary>The Book of Forgetfulness: its first socket names the skill it takes one point from</summary>
    SKILLFORGET = 22,
    PICK = 24,
    /// <summary>What carries its effect in its three fields: the energy crystal (docs/design/items/alchemist.md)</summary>
    BLEND = 27,
    COSTUME = 28,
    BELT = 34,
}

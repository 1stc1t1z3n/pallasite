namespace Pallasite.API.Game.Types.Monsters;

[Flags]
public enum EAntiFlags
{
    FEMALE = (1 << 0),
    MALE = (1 << 1),
    WARRIOR = (1 << 2),
    ASSASSIN = (1 << 3),
    SURA = (1 << 4),
    SHAMAN = (1 << 5),

    /// <summary>
    /// The Lycan's own item (our choice: the bit after the Shaman's, which the item table does not use): no classic class wears it, he does,
    /// also when it is closed to all four of them
    /// </summary>
    LYCAN = (1 << 6),
    DROP = (1 << 7),
    SELL = (1 << 8),
    GIVE = (1 << 13), // not tradable between players
    PK_DROP = (1 << 14), // does not fall at a player's death
    MYSHOP = (1 << 16), // not sold in a private shop
    SAFEBOX = (1 << 17),
}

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
    /// Unlike the class flags above, which close an item to a class, this one opens it: the Lycan's own armour or helmet (our choice). No
    /// classic class wears it and he does, also when it is closed to all four of them. Only with <c>Game:Lycan:Enabled</c>
    /// </summary>
    LYCAN = (1 << 6),
    DROP = (1 << 7),
    SELL = (1 << 8),
    GIVE = (1 << 13), // not tradable between players
    PK_DROP = (1 << 14), // does not fall at a player's death
    MYSHOP = (1 << 16), // not sold in a private shop
    SAFEBOX = (1 << 17),
}

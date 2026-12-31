namespace Pallasite.API.Game.Types.Players;

public enum EPlayerClass : byte
{
    WARRIOR = 0,
    NINJA = 1,
    SURA = 2,
    SHAMAN = 3,

    /// <summary>Not a class of the classic game: a new one only with <c>Game:Lycan:Enabled</c></summary>
    LYCAN = 4,
}

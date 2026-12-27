namespace Pallasite.API.Game.Types.Combat;

/// <summary>The effects of <see cref="Packets.SpecialEffect"/>, by the client's numbers (only those the server sends)</summary>
public enum ESpecialEffect : byte
{
    NONE = 0,
    CRITICAL = 5,
    PENETRATE = 6,

    /// <summary>The amulet of the lovers' items was just put on</summary>
    LOVERS_AMULET = 24,
}

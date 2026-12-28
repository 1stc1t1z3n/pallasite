namespace Pallasite.API.Game.Types.Combat;

/// <summary>The effects of <see cref="Packets.SpecialEffect"/>, by the client's numbers (only those the server sends)</summary>
public enum ESpecialEffect : byte
{
    NONE = 0,

    /// <summary>The red glow: life given back at once, or a horse fed</summary>
    HP_RESTORED = 1,

    /// <summary>The blue glow: spirit given back at once</summary>
    SP_RESTORED = 2,
    CRITICAL = 5,
    PENETRATE = 6,

    /// <summary>The amulet of the lovers' items was just put on</summary>
    LOVERS_AMULET = 24,
}

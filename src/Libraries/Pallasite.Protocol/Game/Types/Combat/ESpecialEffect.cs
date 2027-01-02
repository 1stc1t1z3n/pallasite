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

    /// <summary>An automatic elixir has just given back life</summary>
    AUTO_HP_RESTORED = 19,

    /// <summary>An automatic elixir has just given back spirit</summary>
    AUTO_SP_RESTORED = 20,

    /// <summary>The amulet of the lovers' items was just put on</summary>
    LOVERS_AMULET = 24,

    /// <summary>Two sashes were just combined into a better one</summary>
    SASH_COMBINED = 25,

    /// <summary>A sash was just put on</summary>
    SASH_PUT_ON = 26,
}

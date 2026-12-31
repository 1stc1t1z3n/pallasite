namespace Pallasite.Cache;

public class Token
{
    public Guid AccountId { get; set; }
    public string Username { get; set; } = "";

    /// <summary>Client IP that logged in at auth (normalized, see Connection.RemoteIpAddress); only it may use the token.</summary>
    public string Ip { get; set; } = "";

    /// <summary>The account's language ("pt" or "en"); null when it never chose one (the game's default then)</summary>
    public string? Language { get; set; }

    /// <summary>The login closed the session that was in the game: the game tells the player once it entered</summary>
    public bool ReplacedSession { get; set; }

    /// <summary>The key was issued by a core that hands the player over to another: it does not wait at the door of a full channel</summary>
    public bool Warp { get; set; }

    /// <summary>With <see cref="Warp"/>: the only channel the key opens (0: any)</summary>
    public int WarpChannel { get; set; }

    /// <summary>With <see cref="Warp"/>: the character that warps, and whether he was on a horse (he gets on again where he arrives)</summary>
    public uint WarpCharacter { get; set; }

    public bool WarpRiding { get; set; }

    /// <summary>The character of a warp was watching (<c>/invisible</c>): he arrives the same</summary>
    public bool WarpInvisible { get; set; }

    /// <summary>A death settled as he warped, told where he arrives: the experience it took, 0 for none, -1 for a loss the affect spared</summary>
    public long? WarpLoss { get; set; }
}

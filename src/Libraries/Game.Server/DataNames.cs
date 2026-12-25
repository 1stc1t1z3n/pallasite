using System.Text;
using Microsoft.Extensions.Logging;

namespace Pallasite.Game;

/// <summary>
/// The names in <c>item_proto</c> and <c>mob_proto</c> are bytes in a code page the data was made in. The models read them one byte to one char
/// (ISO-8859-1, nothing is lost) and the managers decode them here with <c>Game:Data:NameEncoding</c>: <c>windows-1252</c> (the default: Portuguese
/// and the rest of Western Europe) or <c>EUC-KR</c> (data of the original Korean files). A strict decode cannot tell the two surely (the bytes of
/// "çã" are a valid Korean character), so the realm says it.
/// </summary>
internal static class DataNames
{
    public const string Default = "windows-1252";

    static DataNames() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>The encoding that is named, or the default (with a warning) when this system does not know it</summary>
    public static Encoding Of(string? name, ILogger? logger = null)
    {
        try
        {
            return Encoding.GetEncoding(string.IsNullOrWhiteSpace(name) ? Default : name);
        }
        catch (ArgumentException)
        {
            logger?.LogWarning("Game:Data:NameEncoding {Name} is not an encoding this system knows: {Default} is used", name, Default);
            return Encoding.GetEncoding(Default);
        }
    }

    /// <summary>The name from the one-byte-one-char text the model read</summary>
    public static string Decode(string bytesAsChars, Encoding encoding)
    {
        ArgumentNullException.ThrowIfNull(bytesAsChars);
        ArgumentNullException.ThrowIfNull(encoding);
        return bytesAsChars.Length == 0 || IsAscii(bytesAsChars) ? bytesAsChars : encoding.GetString(Encoding.Latin1.GetBytes(bytesAsChars));
    }

    private static bool IsAscii(string text)
    {
        foreach (var c in text)
        {
            if (c > 0x7F) return false;
        }

        return true;
    }
}

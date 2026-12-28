using System.Globalization;
using System.Text;

namespace Pallasite.Management;

/// <summary>A text somebody typed, on its way to the server's log (who of the staff asks, and why)</summary>
public static class LogText
{
    /// <summary>
    /// One line, without control or direction characters nor the letters that draw nothing, cut to <paramref name="max"/> without splitting a
    /// character; null when there is no letter or digit left
    /// </summary>
    public static string? Clean(string? text, int max)
    {
        var line = new StringBuilder();
        foreach (var rune in (text ?? "").EnumerateRunes())
        {
            // the Hangul fillers are letters to Unicode and show as nothing
            if (rune.Value is 0x115F or 0x1160 or 0x3164 or 0xFFA0 || Rune.GetUnicodeCategory(rune) is UnicodeCategory.Control or
                UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator) continue;
            line.Append(rune);
        }

        var clean = line.ToString().Trim();
        if (clean.Length > max) clean = clean[..StringInfo.ParseCombiningCharacters(clean).LastOrDefault(start => start <= max)];
        // after the cut: what is kept is what has to say something
        return clean.EnumerateRunes().Any(Rune.IsLetterOrDigit) ? clean : null;
    }
}

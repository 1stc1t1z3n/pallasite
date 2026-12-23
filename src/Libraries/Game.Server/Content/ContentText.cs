using System.Text;

namespace Pallasite.Game.Content;

/// <summary>What may reach a log line or a report from a file: no control characters, no characters that change the direction of the text, no lone surrogate, cut short</summary>
internal static class ContentText
{
    /// <summary>True for a character a log line must not carry: a control, a lone surrogate or a mark that changes the direction of the text</summary>
    public static bool IsBad(string text, int at) =>
        char.IsControl(text[at]) || text[at] is (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') or '\u200E' or '\u200F' or '\u061C' or '\u2028' or '\u2029'
        || (char.IsHighSurrogate(text[at]) && (at + 1 >= text.Length || !char.IsLowSurrogate(text[at + 1])))
        || (char.IsLowSurrogate(text[at]) && (at == 0 || !char.IsHighSurrogate(text[at - 1])));

    public static bool HasBad(string text)
    {
        for (var i = 0; i < text.Length; i++)
            if (IsBad(text, i)) return true;
        return false;
    }

    /// <summary>The text with each bad character replaced by "?" and cut at <paramref name="max"/></summary>
    public static string Clean(string text, int max)
    {
        var sb = new StringBuilder(Math.Min(text.Length, max));
        for (var i = 0; i < text.Length; i++)
        {
            // a pair of surrogates goes whole or not at all: a cut between its halves would leave a lone one
            var pair = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
            if (sb.Length + (pair ? 2 : 1) > max) break;
            sb.Append(IsBad(text, i) ? '?' : text[i]);
            if (pair) sb.Append(text[++i]);
        }
        return sb.ToString();
    }
}

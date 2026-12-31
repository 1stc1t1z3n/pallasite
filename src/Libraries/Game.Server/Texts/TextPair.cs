using System.Text.RegularExpressions;
using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.Networking;

namespace Pallasite.Game;

/// <summary>
/// A line the players read, in both languages of the game (both are required): what a content file (a dungeon, a quest) holds for a key.
/// One check for all of them: both present, no control character, only what the client's chat can write (Windows-1252), within a limit that
/// the caller passes in. The rules that belong to one kind of file (the limit of a title, the marks of the quest script) stay in its loader.
/// </summary>
internal sealed partial record TextPair(string Pt, string En)
{
    /// <summary>A chat packet of the client takes this many characters whole</summary>
    public const int MaxLength = ChatOutcoming.MaxMessageLength;

    public string For(Language language) => language == Language.En ? En : Pt;

    [GeneratedRegex(@"\{\d+(:[^}]*)?\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    /// <summary>
    /// What is wrong with the pair, or null. <paramref name="template"/>: the text is a template, so <c>{0}</c> is allowed and counts as 3
    /// characters of the limit; otherwise a brace is refused (the text is sent as it is)
    /// </summary>
    public string? Why(int maxLength = MaxLength, bool template = false)
    {
        foreach (var (name, text) in new[] { ("pt", Pt), ("en", En) })
        {
            if (string.IsNullOrWhiteSpace(text)) return $"{name} is missing: every line is in both languages";
            var length = template ? Placeholder().Replace(text, "000").Length : text.Length;
            if (length > maxLength) return $"{name} has {length} characters, at most {maxLength}";
            if (text.Any(c => char.IsControl(c) || (!template && c is '{' or '}'))) return $"{name} has a control character{(template ? "" : " or a brace")}";
            if (SerializerExtensions.FirstUnwritable(text) is var bad and >= 0)
                return $"{name} has '{text[bad]}' at {bad}, which the chat of the client (Windows-1252) cannot write";
        }

        return null;
    }
}

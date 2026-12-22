using Pallasite.API;

namespace Game.Tests;

/// <summary>Compares what a player read with a <see cref="Text"/>, not with a copy of its words</summary>
internal static class Said
{
    /// <summary>
    /// The line is <paramref name="text"/> in <paramref name="language"/> (Portuguese: the connections of the tests
    /// have no locale): the whole of it, or for a text with arguments everything before the first one
    /// </summary>
    public static bool Is(this string line, Text text, Language language = Language.Pt)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(text);
        var template = text.Template(language);
        var argument = template.IndexOf('{', StringComparison.Ordinal);
        return argument < 0 ? line == text.Format(language) : line.StartsWith(template[..argument], StringComparison.Ordinal);
    }
}

using System.Text.RegularExpressions;

namespace Pallasite.HeadlessClient;

/// <summary>
/// One page of a quest dialogue as the client shows it, read from the script the server sends: the lines of text, the choices
/// (a button each, in the order they are answered by index), and whether it waits for a Next, a typed text, or only closes
/// </summary>
public sealed partial record QuestPage(byte Skin, IReadOnlyList<string> Lines, IReadOnlyList<string> Choices, bool HasNext, bool HasInput, bool IsDone)
{
    /// <summary>The whole text of the page, lines joined</summary>
    public string Text => string.Join('\n', Lines);

    /// <summary>The answer a client sends to go on past a Next, or to close the window (above 250 the server resumes)</summary>
    public const byte Continue = 254;

    public static QuestPage Parse(byte skin, string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var choices = new List<string>();
        foreach (Match question in Question().Matches(source))
        {
            foreach (var option in question.Groups[1].Value.Split('|'))
            {
                var at = option.IndexOf(';', StringComparison.Ordinal);
                choices.Add(at < 0 ? option : option[(at + 1)..]);
            }
        }

        var text = Tag().Replace(source.Replace("[ENTER]", "\n", StringComparison.Ordinal), "");
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return new QuestPage(skin, lines, choices, source.Contains("[NEXT]", StringComparison.Ordinal),
            source.Contains("[INPUT]", StringComparison.Ordinal), source.Contains("[DONE]", StringComparison.Ordinal));
    }

    [GeneratedRegex(@"\[QUESTION ([^\]]*)\]")]
    private static partial Regex Question();

    [GeneratedRegex(@"\[(NEXT|INPUT|DONE|QUESTION [^\]]*)\]")]
    private static partial Regex Tag();
}

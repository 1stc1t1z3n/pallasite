using Pallasite.API.Game.World;

namespace Pallasite.Game.Commands;

public record struct CommandContext<T>(IPlayerEntity Player, T Arguments);

public record struct CommandContext(IPlayerEntity Player);

/// <summary>
/// What the command that is running changed, a short text for its line in the log of staff commands. The command manager starts one for each
/// command; the command, or what it calls, adds what it did after doing it. It must be added inside the command's awaited flow: a note made
/// after the command ended (a timer, a callback, work it did not await) is lost, and so is one of a command that is not logged.
/// Never put a password, a key, an e-mail, a whole address or a free text somebody typed in it.
/// </summary>
public sealed class GmCommandChange
{
    private static readonly AsyncLocal<GmCommandChange?> Current = new();
    private string? _text;

    public string? Text => _text;

    /// <summary>For the rest of the calling asynchronous method and what it calls</summary>
    public static GmCommandChange Start() => Current.Value = new GmCommandChange();

    public static void Note(string change)
    {
        if (Current.Value is { } open) open._text = open._text is null ? change : $"{open._text}; {change}";
    }

    /// <summary>A list short enough for the line: what does not fit is counted, not cut in the middle</summary>
    public static string Listed(IReadOnlyList<string> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var (shown, length) = (0, 0);
        while (shown < entries.Count && (length += entries[shown].Length + 2) <= 160) shown++;
        var list = string.Join(", ", entries.Take(shown));
        return shown == entries.Count ? list : $"{list} and {entries.Count - shown} more";
    }
}

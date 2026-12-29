using System.Text.Json;

namespace Pallasite.Game.Content;

/// <summary>
/// One fault of a file of the realm's content (quests, dungeons): where it is, a stable code a tool can switch on, how bad it is, a sentence in
/// English. docs/design/quests/quests-from-files.md, section 3
/// </summary>
/// <param name="File">The file, as the caller names it (a name inside the folder, never a full path)</param>
/// <param name="Pointer">A JSON pointer into that file ("/steps/0/count"); empty for the whole file</param>
/// <param name="Code">Stable: <see cref="ContentCodes"/> and the codes of each kind of file</param>
/// <param name="Severity"><see cref="ContentFault.Error"/> or <see cref="ContentFault.Warning"/></param>
/// <param name="Message">English, short: never a piece of the file</param>
internal sealed record ContentFault(string File, string Pointer, string Code, string Severity, string Message)
{
    public const string Error = "error";
    public const string Warning = "warning";
}

/// <summary>The codes that quests and dungeons share</summary>
internal static class ContentCodes
{
    public const string InvalidJson = "invalid_json";
    public const string InvalidUtf8 = "invalid_utf8";
    public const string ControlCharacter = "control_character";
    public const string DuplicateName = "duplicate_name";
    public const string TooDeep = "too_deep";
    public const string TooBig = "too_big";
    public const string FileUnreadable = "file_unreadable";
    public const string PathOutsideFolder = "path_outside_folder";
    public const string TooManyFiles = "too_many_files";
    public const string TooManyFaults = "too_many_faults";
    public const string UnknownField = "unknown_field";
    public const string MissingField = "missing_field";
    public const string BadValue = "bad_value";
    public const string OverLimit = "over_limit";
    public const string DuplicateId = "duplicate_id";
    public const string UnknownItem = "unknown_item";
    public const string UnknownMonster = "unknown_monster";
}

/// <summary>
/// The faults of a check: at most <see cref="MaxFaults"/> errors and as many warnings are kept, each with its own closing line when some were left out, so that
/// warnings never crowd out or become an error. A message is cut at <see cref="MaxMessage"/> characters, and the output is a JSON array. The exit code is 1
/// when there is an error, whatever else was found.
/// </summary>
internal sealed class ContentReport
{
    public const int MaxFaults = 100;
    public const int MaxMessage = 200;
    public const int MaxPointer = 200;
    public const int MaxFile = 100;

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    private readonly List<ContentFault> _faults = [];

    private int _warnings;

    public IReadOnlyList<ContentFault> Faults => _faults;

    /// <summary>Every error added, those that are not listed too</summary>
    public int ErrorCount { get; private set; }

    public bool HasErrors => ErrorCount > 0;

    public int ExitCode => HasErrors ? 1 : 0;

    public void Add(string file, string pointer, string code, string severity, string message)
    {
        var error = severity == ContentFault.Error;
        var count = error ? ++ErrorCount : ++_warnings;
        if (count > MaxFaults + 1) return; // one past the limit is the "too many" line itself
        if (count == MaxFaults + 1)
        {
            _faults.Add(new ContentFault(ContentText.Clean(file, MaxFile), "", ContentCodes.TooManyFaults, severity, $"more than {MaxFaults} {(error ? "errors" : "warnings")}: the rest are not listed"));
            return;
        }

        _faults.Add(new ContentFault(ContentText.Clean(file, MaxFile), ContentText.Clean(pointer, MaxPointer), code, severity, ContentText.Clean(message, MaxMessage)));
    }

    public void Error(string file, string pointer, string code, string message) => Add(file, pointer, code, ContentFault.Error, message);

    public void Warn(string file, string pointer, string code, string message) => Add(file, pointer, code, ContentFault.Warning, message);

    /// <summary>The faults of one file</summary>
    public IEnumerable<ContentFault> Of(string file) => _faults.Where(f => f.File == file);

    /// <summary>One line for each fault, for a person: <c>mill.quest, line 41, column 12: there is no ...</c></summary>
    public string ToText() => string.Join('\n', _faults.Select(f => $"{f.File}{f.Pointer}: {(f.Severity == ContentFault.Warning ? "(warning) " : "")}{f.Message}"));

    public string ToJson() => JsonSerializer.Serialize(_faults, Json);
}

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.Quest;

/// <summary>
/// QM-10: what the NPCs of the quests say, out of the code. One file per quest in the data folder, <c>quests/&lt;quest id&gt;.json</c>: a JSON
/// object of key to <c>{ "pt": "...", "en": "..." }</c> (the shape of the dungeons' lines, <see cref="TextPair"/>). A text may take <c>{0}</c>,
/// <c>{1}</c>... like every text of the game. Read once at the start: swapping a file needs a restart, not a build. The limits of
/// docs/design/quests/writing-guide.md are checked at the start: with <see cref="QuestOptions.RefuseBadTexts"/> (development) a text that breaks
/// them stops the start, otherwise it is logged and used.
/// </summary>
/// <remarks>
/// The limit of a text comes from the last part of its key: <c>title</c> 28, <c>counter</c> 16, <c>option</c> 30, <c>target</c> 32, <c>step</c> 32,
/// anything else is a line of a page: 50. A <c>{n}</c> counts as 3 characters in the check; the line that is made is measured again with
/// the real arguments (<see cref="Say"/>). None of <c>[ ] ; |</c> in a text, and the same arguments in both languages.
/// </remarks>
internal sealed partial class QuestTexts(ILogger<QuestTexts> logger, IFileProvider files, IOptions<GameOptions> options) : ILoadable
{
    public const int LineMax = 50, TitleMax = 28, CounterMax = 16, OptionMax = 30, TargetMax = 32, StepMax = 32, KeyMax = 48;

    /// <summary>In a script: a text of a talk, which wraps itself over lines and pages, and the letter of a step, which is one page</summary>
    public const int TalkMax = 600, LetterMax = 200, NoticeMax = 100;

    /// <summary>The quests whose file is a script: their texts have the room of a script. Set before the texts are read</summary>
    internal HashSet<string> ScriptIds { get; set; } = [];

    [GeneratedRegex(@"^(?<id>[a-z0-9_.]{1,32})\.json$", RegexOptions.CultureInvariant)]
    private static partial Regex FileName();

    [GeneratedRegex(@"^[a-z0-9_.]{1,48}$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private Dictionary<(string Quest, string Key), Text> _texts = [];

    /// <summary>The texts that hold marks (<see cref="QuestMarks"/>), read once into pieces, Portuguese then English; the <see cref="Text"/> of the same key is a placeholder</summary>
    private Dictionary<(string Quest, string Key), (List<MarkPiece> Pt, List<MarkPiece> En)> _rich = [];

    /// <summary>The names of items and monsters for the marks, set once the services exist; a quest adds the ones that are its own (<see cref="IMarkNames"/>)</summary>
    internal IMarkNames? Names { get; set; }

    private sealed class NoNames : IMarkNames
    {
        public string? NameOf(MarkKind kind, string arg) => null;

        public uint IdOf(MarkKind kind, string arg) => 0;
    }

    private static readonly NoNames Nobody = new();
    private HashSet<string> _quests = [];

    /// <summary><c>quests/realm.json</c>: the realm's own <c>full</c> and <c>busy</c>, for every script that has none. No quest may have this id</summary>
    internal const string Realm = "realm";

    private int _missingLogged, _longLogged;

    /// <summary>
    /// For tests: the files as (name, content), instead of the folders. <paramref name="realm"/> is the realm's layer (<c>quests/</c>);
    /// <paramref name="shipped"/> the one the server ships (<c>quests/shipped/</c>), under it
    /// </summary>
    internal void Load(IEnumerable<(string Name, string Content)> realm, IEnumerable<(string Name, string Content)>? shipped = null) =>
        Build(shipped ?? [], realm, options.Value.Quests.RefuseBadTexts);

    /// <summary>
    /// The folders: <c>quests/shipped/</c> is what the server ships (a build or a release writes it anew every time), <c>quests/</c> is the realm's,
    /// and holds only what it changes: a key of the realm's file replaces the shipped one, key by key
    /// </summary>
    public async Task LoadAsync(CancellationToken token = default)
    {
        ScriptIds = [.. files.GetDirectoryContents("quests/shipped").Concat(files.GetDirectoryContents("quests")).Where(f => !f.IsDirectory && f.Name.EndsWith(Scripts.ScriptCompiler.Suffix, StringComparison.Ordinal)).Select(f => f.Name[..^Scripts.ScriptCompiler.Suffix.Length])];
        Build(await ReadAsync("quests/shipped", token), await ReadAsync("quests", token), options.Value.Quests.RefuseBadTexts);
    }

    private async Task<List<(string, string)>> ReadAsync(string path, CancellationToken token)
    {
        var read = new List<(string, string)>();
        var folder = files.GetDirectoryContents(path);
        if (!folder.Exists) return read;
        foreach (var info in folder.Where(f => !f.IsDirectory && f.Name.EndsWith(".json", StringComparison.Ordinal) && !f.Name.EndsWith(Files.QuestDefinition.OldSuffix, StringComparison.Ordinal)).OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            try
            {
                await using var stream = info.CreateReadStream();
                using var reader = new StreamReader(stream, Encoding.UTF8);
                read.Add((info.Name, await reader.ReadToEndAsync(token)));
            }
            catch (IOException e)
            {
                throw new FatalLoadException($"{path}/{info.Name}: the file cannot be read: {e.Message}");
            }
        }

        return read;
    }

    private void Build(IEnumerable<(string Name, string Content)> shipped, IEnumerable<(string Name, string Content)> realm, bool strict)
    {
        var problems = new List<string>();
        var texts = new Dictionary<(string, string), Text>();
        var rich = new Dictionary<(string, string), (List<MarkPiece>, List<MarkPiece>)>();
        var quests = new HashSet<string>(StringComparer.Ordinal);
        var changed = new Dictionary<string, (int Replaced, int Added)>(StringComparer.Ordinal);
        foreach (var (folder, source) in new[] { ("quests/shipped", shipped), ("quests", realm) })
        {
            foreach (var (name, content) in source)
            {
                if (FileName().Match(name) is not { Success: true } match)
                {
                    problems.Add($"{folder}/{name}: the name is <quest id>.json");
                    continue;
                }

                Dictionary<string, TextPair?>? entries;
                try
                {
                    entries = JsonSerializer.Deserialize<Dictionary<string, TextPair?>>(content, Json);
                }
                catch (JsonException e)
                {
                    var line = e.LineNumber is { } n ? $" line {n + 1}" : "";
                    throw new FatalLoadException($"{folder}/{name}{line}: {e.Message}"); // not a text: no start, strict or not
                }

                var quest = match.Groups["id"].Value;
                quests.Add(quest);
                foreach (var (key, pair) in entries ?? [])
                {
                    if (pair is not null && (QuestMarks.HasMarks(pair.Pt) || QuestMarks.HasMarks(pair.En)))
                    {
                        var reasons = new List<string>();
                        if (WhyRich(key, pair, reasons, RoomOf(quest, key)) is { } both)
                        {
                            rich[(quest, key)] = both;
                            if (folder == "quests")
                            {
                                var (replaced, added) = changed.GetValueOrDefault(quest);
                                changed[quest] = texts.ContainsKey((quest, key)) ? (replaced + 1, added) : (replaced, added + 1);
                            }

                            var place = $"quest.{quest}.{key}";
                            texts[(quest, key)] = new Text(place, ".", "."); // only holds the key: the text itself is in rich
                        }
                        else
                        {
                            foreach (var reason in reasons) problems.Add($"{folder}/{name}: {key}: {reason}");
                        }

                        continue;
                    }

                    if (rich.Remove((quest, key))) texts.Remove((quest, key)); // the realm's plain text replaces a shipped one with marks
                    if (Why(key, pair, RoomOf(quest, key)) is { } why)
                    {
                        problems.Add($"{folder}/{name}: {key}: {why}");
                        if (pair is null || string.IsNullOrWhiteSpace(pair.Pt) || string.IsNullOrWhiteSpace(pair.En)) continue;
                    }

                    var id = $"quest.{quest}.{key}";
                    var text = new Text(id, pair!.Pt, pair.En);
                    if (text.Problem is { } problem) problems.Add($"{folder}/{name}: {key}: {problem}");
                    if (folder == "quests")
                    {
                        var (replaced, added) = changed.GetValueOrDefault(quest);
                        changed[quest] = texts.ContainsKey((quest, key)) ? (replaced + 1, added) : (replaced, added + 1);
                    }

                    texts[(quest, key)] = text;
                }
            }
        }

        if (problems.Count > 0)
        {
            if (strict) throw new FatalLoadException("quest texts: " + string.Join("; ", problems));
            foreach (var problem in problems) logger.LogWarning("Quest texts: {Problem}", problem);
        }

        _texts = texts;
        _rich = rich;
        _quests = quests;
        if (texts.Count > 0) logger.LogInformation("{Count} quest texts", texts.Count);
        foreach (var (quest, (replaced, added)) in changed.OrderBy(x => x.Key, StringComparer.Ordinal))
            logger.LogInformation("Quest {Quest}: the realm replaces {Replaced} shipped texts and adds {Added}", quest, replaced, added);
    }

    /// <summary>The most characters the text of this key may have: what the key says it is</summary>
    internal static int LimitOf(string key)
    {
        var last = key[(key.LastIndexOf('.') + 1)..];
        return last switch
        {
            "title" => TitleMax,
            "counter" => CounterMax,
            "target" => TargetMax,
            "step" => StepMax,
            _ when last.StartsWith("option", StringComparison.Ordinal) => OptionMax,
            _ => LineMax,
        };
    }

    private int RoomOf(string quest, string key) =>
        LimitOf(key) is var max && (max != LineMax || !ScriptIds.Contains(quest)) ? max : key.StartsWith("letter.", StringComparison.Ordinal) ? LetterMax : TalkMax;

    /// <summary>What is wrong with a text of a file, or null: the rules of quests, then the one check every pair of languages has</summary>
    private static string? Why(string key, TextPair? pair, int max)
    {
        if (!KeyPattern().IsMatch(key)) return $"the key is lower case letters, digits, _ or ., up to {KeyMax} characters";
        if (pair is null) return "the text is missing";
        if (pair.Why(max, template: true) is { } why) return why;
        if (pair.Pt.IndexOfAny(ScriptMarks) >= 0 || pair.En.IndexOfAny(ScriptMarks) >= 0) return "has one of [ ] ; |, which are the marks of the script";
        if (Command().IsMatch(pair.Pt) || Command().IsMatch(pair.En)) return "names a command (a word that begins with / and a letter): a player does everything through the interface";
        return null;
    }

    /// <summary>
    /// A text with marks: the table of <see cref="QuestMarks"/>, the same marks and arguments in both languages, what is shown within the limit of the key, and
    /// what is shown free of the marks of the script, of a command and of what the client's chat cannot write. Null with the reasons when it fails
    /// </summary>
    private static (List<MarkPiece>, List<MarkPiece>)? WhyRich(string key, TextPair pair, List<string> reasons, int max)
    {
        if (!KeyPattern().IsMatch(key)) reasons.Add($"the key is lower case letters, digits, _ or ., up to {KeyMax} characters");
        var pt = QuestMarks.Parse(pair.Pt, reasons);
        var en = QuestMarks.Parse(pair.En, reasons);
        if (pt is null || en is null || reasons.Count > 0) return null;
        static string Signature(List<MarkPiece> pieces) => string.Join(",", pieces.Where(p => p.Kind is PieceKind.Mark or PieceKind.Arg).Select(p => $"{p.Kind}{p.Mark}:{p.Arg}"));
        if (Signature(pt) != Signature(en)) reasons.Add("the languages do not have the same marks and arguments");
        var longest = new Dictionary<MarkKind, int>();
        foreach (var (name, pieces) in new[] { ("pt", pt), ("en", en) })
        {
            var length = QuestMarks.ShownLength(pieces, longest);
            if (length > max) reasons.Add($"{name} shows {length} characters at the most, at most {max}");
            var shown = QuestMarks.RenderPlain(pieces, Nobody, []);
            if (new TextPair(name == "pt" ? shown : ".", name == "en" ? shown : ".").Why(int.MaxValue, template: false) is { } why && !why.Contains("brace", StringComparison.Ordinal)) reasons.Add($"{name}: {why}");
            if (shown.IndexOfAny(ScriptMarks) >= 0) reasons.Add($"{name} shows one of [ ] ; |, which are the marks of the script");
            if (Command().IsMatch(shown)) reasons.Add($"{name} names a command (a word that begins with / and a letter): a player does everything through the interface");
        }

        return reasons.Count > 0 ? null : (pt, en);
    }

    /// <summary>The pieces of a text with marks in a language, or null for a plain text or a missing key</summary>
    internal List<MarkPiece>? Pieces(string quest, string key, Language language) =>
        _rich.TryGetValue((quest, key), out var both) ? (language == Language.En ? both.En : both.Pt) : null;

    /// <summary>A word that begins with <c>/</c> and a letter: a chat command, which a quest text never asks a player to type</summary>
    [GeneratedRegex(@"(^|[\s(\{""'\u201C\u2018\u00AB])/[A-Za-z]", RegexOptions.CultureInvariant)]
    private static partial Regex Command();

    private static readonly char[] ScriptMarks = ['[', ']', ';', '|'];

    /// <summary>
    /// The marks of the script and the control characters out of what is put into a line: a name, and one day something a player typed,
    /// must not be able to end a line, open a tag or add an option. The text itself is not touched
    /// </summary>
    internal static string Clean(string argument)
    {
        if (argument.AsSpan().IndexOfAny(ScriptMarks) < 0 && !argument.Any(char.IsControl)) return argument;
        return string.Concat(argument.Where(c => !char.IsControl(c) && Array.IndexOf(ScriptMarks, c) < 0));
    }

    /// <summary>
    /// One argument as it may go into a line: a <see cref="Text"/> in the player's language (not its id), a number, a date or a flag as it is
    /// (they keep their format and cannot hold a mark), anything else (a string, a <c>char</c>, an object with free text) as a string without
    /// the marks of the script
    /// </summary>
    internal static object? Arg(object? argument, Language language) => argument switch
    {
        null => "",
        Text text => Clean(text.Format(language)),
        string s => Clean(s),
        char c => Clean(c.ToString()),
        sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal or bool or DateTime or DateTimeOffset => argument,
        Enum e => e.ToString(),
        _ => Clean(Convert.ToString(argument, System.Globalization.CultureInfo.InvariantCulture) ?? ""),
    };

    /// <summary>There is a file <c>quests/&lt;quest id&gt;.json</c>, read at the start</summary>
    internal bool HasFile(string quest) => _quests.Contains(quest);

    /// <summary>
    /// The texts written inside a script, under their keys: the texts file of the quest, when it has one, replaces them key by key. They were checked when the
    /// script was compiled. At the start only, when the files are read
    /// </summary>
    /// <returns>The keys of the texts file that are places in the script and not names: they replace nothing</returns>
    internal string[] AddScript(string quest, IReadOnlyDictionary<string, TextPair> texts)
    {
        ArgumentNullException.ThrowIfNull(texts);
        string[] places = [.. _texts.Keys.Where(k => k.Item1 == quest && Scripts.ScriptCompiler.IsPositionKey(k.Item2)).Select(k => k.Item2).Order(StringComparer.Ordinal)];
        foreach (var key in places)
        {
            _texts.Remove((quest, key));
            _rich.Remove((quest, key));
        }

        _quests.Add(quest);
        foreach (var (key, pair) in texts)
        {
            if (_texts.ContainsKey((quest, key))) continue;
            var marked = QuestMarks.HasMarks(pair.Pt) || QuestMarks.HasMarks(pair.En);
            if (marked && QuestMarks.Parse(pair.Pt, []) is { } pt && QuestMarks.Parse(pair.En, []) is { } en) _rich[(quest, key)] = (pt, en);
            var id = $"quest.{quest}.{key}";
            _texts[(quest, key)] = new Text(id, marked ? "." : pair.Pt, marked ? "." : pair.En);
        }

        return places;
    }

    internal static bool NamesACommand(string text) => Command().IsMatch(text);

    /// <summary>The text of a quest in a language; null when the quest has no such key</summary>
    internal Text? Find(string quest, string key) => _texts.GetValueOrDefault((quest, key));

    /// <summary>
    /// The text in the player's language, or a visible mark when the quest has no such key (logged a few times, never an exception). The
    /// arguments lose the marks of the script. A line that the real arguments make longer than its limit (a long name) is logged a few times
    /// </summary>
    internal string Say(string quest, string key, Language language, object?[] args, IMarkNames? names = null, int? most = null)
    {
        var max = most ?? LimitOf(key);
        if (Pieces(quest, key, language) is { } pieces)
        {
            var cleaned = new object?[args.Length];
            for (var i = 0; i < args.Length; i++) cleaned[i] = Arg(args[i], language);
            var shown = QuestMarks.RenderPlain(pieces, names ?? Names ?? Nobody, cleaned);
            if (shown.Length > max && Interlocked.Increment(ref _longLogged) <= 20)
                logger.LogWarning("Quest {Quest}: the text {Key} is {Length} characters when shown, at most {Max}", quest, key, shown.Length, max);
            return shown;
        }

        if (Find(quest, key) is not { } text)
        {
            if (Interlocked.Increment(ref _missingLogged) <= 20) logger.LogWarning("Quest {Quest} has no text {Key}", quest, key);
            return $"<{quest}.{key}>";
        }

        if (args.Length == 0) return text.Format(language);
        var clean = new object?[args.Length];
        for (var i = 0; i < args.Length; i++) clean[i] = Arg(args[i], language);
        var line = text.Format(language, clean);
        if (line.Length > max && Interlocked.Increment(ref _longLogged) <= 20)
            logger.LogWarning("Quest {Quest}: the text {Key} is {Length} characters with its arguments, at most {Max}: write it so that a 23-character name fits", quest, key, line.Length, max);
        return line;
    }

    /// <summary>A text of a script as the lines it takes in a talk, in the player's language: what stands in its <c>{0}</c> is plain text here, never a mark</summary>
    internal List<WrappedLine> Lines(string quest, string key, Language language, object?[] args, IMarkNames names)
    {
        if (Pieces(quest, key, language) is not { } rich) return QuestMarks.Wrap([new MarkPiece(PieceKind.Text, Say(quest, key, language, args, names, int.MaxValue))], names, LineMax);
        var words = new object?[args.Length];
        for (var i = 0; i < args.Length; i++) words[i] = Arg(args[i], language);
        return QuestMarks.Wrap(rich.Select(p => p.Kind == PieceKind.Arg ? new MarkPiece(PieceKind.Text, QuestMarks.RenderPlain([p], names, words)) : p), names, LineMax);
    }
}

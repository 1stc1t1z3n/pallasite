using System.Globalization;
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
/// QM-10: what the NPCs of the quests say, out of the code. One file per quest and per language in the data folder:
/// <c>quests/&lt;quest id&gt;.pt.json</c> and <c>quests/&lt;quest id&gt;.en.json</c>, each a flat JSON object of key to text (the same
/// strict reading as <c>dungeons/*.json</c>). A text may take <c>{0}</c>, <c>{1}</c>... like every text of the game. Read once at the start:
/// swapping a file needs a restart, not a build. The limits of docs/design/quests/writing-guide.md are checked at the start: with
/// <see cref="QuestOptions.StrictTexts"/> (development) a text that breaks them stops the start, otherwise it is logged and used.
/// </summary>
/// <remarks>
/// The limit of a text comes from the last part of its key: <c>title</c> 28, <c>counter</c> 16, <c>option</c> 30, <c>target</c> 32,
/// anything else is a line of a page: 50. A <c>{n}</c> counts as 3 characters. Only code page 1252, and none of <c>[ ] ; |</c>.
/// </remarks>
internal sealed partial class QuestTexts(ILogger<QuestTexts> logger, IFileProvider files, IOptions<GameOptions> options) : ILoadable
{
    public const int LineMax = 50, TitleMax = 28, CounterMax = 16, OptionMax = 30, TargetMax = 32, KeyMax = 48;

    [GeneratedRegex(@"^(?<id>[a-z0-9_.]{1,32})\.(?<lang>pt|en)\.json$", RegexOptions.CultureInvariant)]
    private static partial Regex FileName();

    [GeneratedRegex(@"^[a-z0-9_.]{1,48}$", RegexOptions.CultureInvariant)]
    private static partial Regex KeyPattern();

    [GeneratedRegex(@"\{\d+(:[^}]*)?\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    private static readonly JsonSerializerOptions Json = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private static readonly Encoding Windows1252 = CodePagesEncodingProvider.Instance.GetEncoding(1252) ?? Encoding.Latin1;

    private Dictionary<(string Quest, string Key), Text> _texts = [];
    private int _missingLogged;

    /// <summary>For tests: the files as (name, content), instead of the folder</summary>
    internal void Load(IEnumerable<(string Name, string Content)> source) => Build(source, options.Value.Quests.StrictTexts);

    public async Task LoadAsync(CancellationToken token = default)
    {
        var read = new List<(string, string)>();
        var folder = files.GetDirectoryContents("quests");
        if (folder.Exists)
        {
            foreach (var info in folder.Where(f => !f.IsDirectory).OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                try
                {
                    await using var stream = info.CreateReadStream();
                    using var reader = new StreamReader(stream, Encoding.UTF8);
                    read.Add((info.Name, await reader.ReadToEndAsync(token)));
                }
                catch (IOException e)
                {
                    throw new FatalLoadException($"quests/{info.Name}: the file cannot be read: {e.Message}");
                }
            }
        }

        Build(read, options.Value.Quests.StrictTexts);
    }

    private void Build(IEnumerable<(string Name, string Content)> source, bool strict)
    {
        var problems = new List<string>();
        var byLanguage = new Dictionary<(string Quest, string Key), string?[]>();
        foreach (var (name, content) in source)
        {
            if (FileName().Match(name) is not { Success: true } match)
            {
                problems.Add($"quests/{name}: the name is <quest id>.pt.json or <quest id>.en.json");
                continue;
            }

            Dictionary<string, string>? entries;
            try
            {
                entries = JsonSerializer.Deserialize<Dictionary<string, string>>(content, Json);
            }
            catch (JsonException e)
            {
                var line = e.LineNumber is { } n ? $" line {n + 1}" : "";
                throw new FatalLoadException($"quests/{name}{line}: {e.Message}"); // not a text: no start, strict or not
            }

            var quest = match.Groups["id"].Value;
            var language = match.Groups["lang"].Value == "en" ? (int)Language.En : (int)Language.Pt;
            foreach (var (key, text) in entries ?? [])
            {
                if (Why(key, text) is { } why) problems.Add($"quests/{name}: {key}: {why}");
                if (!byLanguage.TryGetValue((quest, key), out var pair)) byLanguage[(quest, key)] = pair = new string?[Languages.Count];
                pair[language] = text;
            }
        }

        var texts = new Dictionary<(string, string), Text>(byLanguage.Count);
        foreach (var ((quest, key), pair) in byLanguage)
        {
            if (pair[(int)Language.Pt] is not { } pt || pair[(int)Language.En] is not { } en)
            {
                problems.Add($"quests/{quest}: {key}: it is in {(pair[(int)Language.Pt] is null ? "en" : "pt")} only: every text is in both languages");
                texts[(quest, key)] = new Text($"quest.{quest}.{key}", pair[(int)Language.Pt] ?? pair[(int)Language.En]!, pair[(int)Language.En] ?? pair[(int)Language.Pt]!);
                continue;
            }

            var text = new Text($"quest.{quest}.{key}", pt, en);
            if (text.Problem is { } problem) problems.Add($"quests/{quest}: {key}: {problem}");
            texts[(quest, key)] = text;
        }

        if (problems.Count > 0)
        {
            if (strict) throw new FatalLoadException("quest texts: " + string.Join("; ", problems));
            foreach (var problem in problems) logger.LogWarning("Quest texts: {Problem}", problem);
        }

        _texts = texts;
        if (texts.Count > 0) logger.LogInformation("{Count} quest texts", texts.Count);
    }

    /// <summary>What is wrong with a text of a file, or null</summary>
    private static string? Why(string key, string? text)
    {
        if (!KeyPattern().IsMatch(key)) return $"the key is lower case letters, digits, _ or ., up to {KeyMax} characters";
        if (string.IsNullOrWhiteSpace(text)) return "the text is empty";
        var last = key[(key.LastIndexOf('.') + 1)..];
        var (kind, max) = last switch
        {
            "title" => ("a title", TitleMax),
            "counter" => ("a counter", CounterMax),
            "target" => ("a target", TargetMax),
            _ when last.StartsWith("option", StringComparison.Ordinal) => ("an option", OptionMax),
            _ => ("a line", LineMax),
        };
        var length = Placeholder().Replace(text, "000").Length;
        if (length > max) return $"{kind} of {length} characters, at most {max}";
        if (text.IndexOfAny(['[', ']', ';', '|']) >= 0) return "has one of [ ] ; |, which are the marks of the script";
        if (text.Any(c => char.IsControl(c) || Windows1252.GetString(Windows1252.GetBytes(c.ToString())) != c.ToString()))
            return "has a character that the client does not show (code page 1252 only)";
        return null;
    }

    /// <summary>The text of a quest in a language; null when the quest has no such key</summary>
    internal Text? Find(string quest, string key) => _texts.GetValueOrDefault((quest, key));

    /// <summary>The text in the player's language, or a visible mark when the quest has no such key (logged a few times, never an exception)</summary>
    internal string Say(string quest, string key, Language language, object?[] args)
    {
        if (Find(quest, key) is { } text) return args.Length == 0 ? text.Format(language) : text.Format(language, args);
        if (Interlocked.Increment(ref _missingLogged) <= 20) logger.LogWarning("Quest {Quest} has no text {Key}", quest, key);
        return $"<{quest}.{key}>";
    }
}

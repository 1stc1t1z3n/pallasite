using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.Quest.Files;

/// <summary>
/// <c>Pallasite.Game --check-quests &lt;folder|file&gt; [--data &lt;folder&gt;]</c> (docs/design/quests/quests-from-files.md, section 3): the check of quest files without
/// starting the server, with no database and no keys, writing nothing. It reads every <c>*.quest.json</c> of the folder with the texts beside it, reports
/// <b>every fault at once</b> as a JSON array and exits 1 on an error. Given a file, it checks its whole folder and reports that file's faults.
/// With <c>--data</c> (the server's data folder, with <c>item_proto</c> and <c>mob_proto</c>) it also checks that the items and monsters exist
/// </summary>
public static class QuestCheck
{
    public const string Option = "--check-quests";

    private const string Usage = "usage: --check-quests <folder|file> [--data <folder>]";

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.Never };

    private sealed class Recorder : ILogger<QuestTexts>
    {
        public List<string> Problems { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning) Problems.Add(formatter(state, exception));
        }
    }

    /// <param name="args">What follows <c>--check-quests</c></param>
    /// <returns>The exit code: 0, or 1 when there is an error (2: the command line is not understood)</returns>
    public static async Task<int> RunAsync(string[] args, TextWriter output, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        string? target = null, data = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--data" && i + 1 < args.Length) data = args[++i];
            else if (target is null && !args[i].StartsWith("--", StringComparison.Ordinal)) target = args[i];
            else
            {
                await output.WriteLineAsync(Usage.AsMemory(), token);
                return 2;
            }
        }

        if (target is null)
        {
            await output.WriteLineAsync(Usage.AsMemory(), token);
            return 2;
        }

        var only = File.Exists(target) ? Path.GetFileName(target) : null;
        var folder = only is null ? target : Path.GetDirectoryName(Path.GetFullPath(target))!;
        var faults = await CheckAsync(folder, data, token);
        if (only is not null) faults = [.. faults.Where(f => f.File == only || f.File == only.Replace(".quest.json", ".json", StringComparison.Ordinal))];
        await output.WriteLineAsync(JsonSerializer.Serialize(faults, Json).AsMemory(), token);
        return faults.Any(f => f.IsError) ? 1 : 0;
    }

    internal static async Task<List<QuestFault>> CheckAsync(string folder, string? data, CancellationToken token = default)
    {
        var faults = new List<QuestFault>();
        if (!Directory.Exists(folder))
        {
            faults.Add(new QuestFault(folder, "", "file_unreadable", "error", "The folder does not exist."));
            return faults;
        }

        var definitions = new List<QuestDefinition>();
        var names = Directory.GetFiles(folder, "*.quest.json").Order(StringComparer.Ordinal).Take(200).ToArray();
        foreach (var path in names)
        {
            var name = Path.GetFileName(path);
            byte[] bytes;
            try
            {
                bytes = await File.ReadAllBytesAsync(path, token);
            }
            catch (IOException e)
            {
                faults.Add(new QuestFault(name, "", "file_unreadable", "error", e.Message));
                continue;
            }

            if (QuestDefinitionReader.Read(name, bytes, faults) is { } definition) definitions.Add(definition);
        }

        var texts = LoadTexts(folder, faults);
        var (monsters, items) = data is null ? (null, null) : await LoadDataAsync(data, faults, token);
        var limits = new QuestLimits();
        foreach (var d in definitions) faults.AddRange(QuestDefinitionChecks.Faults(d, texts, monsters, items, limits));
        FolderFaults(definitions, faults);
        return faults;
    }

    private static QuestTexts LoadTexts(string folder, List<QuestFault> faults)
    {
        var recorder = new Recorder();
        var valid = new List<(string, string)>();
        foreach (var path in Directory.GetFiles(folder, "*.json").Where(p => !p.EndsWith(QuestManager.DefinitionSuffix, StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            var file = (Path.GetFileName(path), File.ReadAllText(path, Encoding.UTF8));
            try
            {
                new QuestTexts(NullLogger<QuestTexts>.Instance, new NullFileProvider(), Options.Create(new GameOptions())).Load([file]); // alone: a file that is not JSON names itself
                valid.Add(file);
            }
            catch (FatalLoadException e)
            {
                faults.Add(new QuestFault(file.Item1, "", "invalid_json", "error", e.Message));
            }
        }

        var texts = new QuestTexts(recorder, new NullFileProvider(), Options.Create(new GameOptions()));
        texts.Load(valid);
        foreach (var problem in recorder.Problems)
        {
            var text = problem.Replace("Quest texts: ", "", StringComparison.Ordinal);
            var file = text.Split(':')[0].Replace("quests/shipped/", "", StringComparison.Ordinal).Replace("quests/", "", StringComparison.Ordinal);
            faults.Add(new QuestFault(file, "", "bad_text", "error", text));
        }

        return texts;
    }

    private static async Task<(IMonsterManager?, IItemManager?)> LoadDataAsync(string data, List<QuestFault> faults, CancellationToken token)
    {
        try
        {
            using var provider = new PhysicalFileProvider(Path.GetFullPath(data));
            var monsters = new MonsterManager(NullLogger<MonsterManager>.Instance, provider);
            await monsters.LoadAsync(token);
            var items = new ItemManager(NullLogger<ItemManager>.Instance, provider, Options.Create(new GameOptions()));
            await items.LoadAsync(token);
            return (monsters, items);
        }
        catch (Exception e) when (e is IOException or DirectoryNotFoundException or UnauthorizedAccessException)
        {
            faults.Add(new QuestFault(data, "", "file_unreadable", "error", $"The data folder cannot be read: {e.Message}"));
            return (null, null);
        }
    }

    /// <summary>What only the whole folder shows: an <c>after</c> that names a quest that is not there, a circle of <c>after</c>, two quests that begin on one person with the same levels</summary>
    private static void FolderFaults(List<QuestDefinition> definitions, List<QuestFault> faults)
    {
        var byId = definitions.ToDictionary(d => d.Id, StringComparer.Ordinal);
        foreach (var d in definitions)
        {
            foreach (var after in d.Start.After)
            {
                if (!byId.ContainsKey(after)) faults.Add(new QuestFault(d.Source, "/start/after", "unknown_quest", "warning", $"'after' names the quest '{after}', which is not a file in this folder (fine when it is a quest of the server's own)."));
            }

            if (Reaches(d, d, byId, [])) faults.Add(new QuestFault(d.Source, "/start/after", "circular_after", "error", "The quests that come after each other make a circle."));
        }

        for (var i = 0; i < definitions.Count; i++)
        {
            for (var j = i + 1; j < definitions.Count; j++)
            {
                var a = definitions[i];
                var b = definitions[j];
                if (!a.Start.Npcs.Any(n => b.Start.Npcs.Any(m => a.Npcs[n] == b.Npcs[m]))) continue;
                if (Reaches(a, b, byId, []) || Reaches(b, a, byId, [])) continue; // one comes after the other: the person answers the earlier one only until it is done
                if (Overlap(a.Start, b.Start)) faults.Add(new QuestFault(a.Source, "/start", "same_npc_overlap", "warning", $"'{a.Id}' and '{b.Id}' begin on the same person with overlapping levels; the person will list both."));
            }
        }
    }

    private static bool Overlap(StartDef a, StartDef b)
    {
        var aMax = a.MaxLevel == 0 ? int.MaxValue : a.MaxLevel;
        var bMax = b.MaxLevel == 0 ? int.MaxValue : b.MaxLevel;
        return a.MinLevel <= bMax && b.MinLevel <= aMax;
    }

    /// <summary>Whether <paramref name="from"/> comes (through any chain of <c>after</c>) after <paramref name="target"/> (or after itself, when they are the same quest)</summary>
    private static bool Reaches(QuestDefinition from, QuestDefinition target, Dictionary<string, QuestDefinition> byId, HashSet<string> seen)
    {
        foreach (var after in from.Start.After)
        {
            if (!byId.TryGetValue(after, out var next)) continue;
            if (ReferenceEquals(next, target)) return true;
            if (seen.Add(after) && Reaches(next, target, byId, seen)) return true;
        }

        return false;
    }
}

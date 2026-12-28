using System.Globalization;
using System.Text;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Configuration;
using Pallasite.API;
using Pallasite.Game.Content;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.Quest.Files;

/// <summary>
/// <c>Pallasite.Game --check-quests &lt;folder|file&gt; [--data &lt;folder&gt;]</c> (docs/design/quests/quests-from-files.md, section 3): the check of quest files without
/// starting the server, with no database and no keys, writing nothing. It reads every quest (<c>*.quest</c>) of the folder with the texts beside it, reports
/// <b>every fault at once</b> as a JSON array and exits 1 on an error. Given a file, it checks its whole folder and reports that file's faults.
/// With <c>--data</c> (the server's data folder, with <c>item_proto</c> and <c>mob_proto</c>) it also checks that the items and monsters exist
/// </summary>
public static class QuestCheck
{
    public const string Option = "--check-quests";

    /// <summary>Every option that <see cref="RunAsync"/> answers in the place of starting a server</summary>
    public static readonly string[] Commands = [Option, Scripts.ScriptTools.FormatOption, Scripts.ScriptTools.DescribeOption, Scripts.QuestPlayTool.Option];

    private const int MaxBytes = 64 * 1024;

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

    /// <param name="args">The command line: the exit code, or null when it does not hold <see cref="Option"/></param>
    public static async Task<int?> RunAsync(string[] args, TextWriter output, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        if (Array.IndexOf(args, "--help") >= 0 && args.Any(Commands.Contains))
        {
            await output.WriteLineAsync(Help.AsMemory(), token);
            return 0;
        }

        if (await Scripts.QuestPlayTool.RunAsync(args, Console.In, output, token) is { } played) return played;
        var data = ValueOf(args, "--data");
        var config = ValueOf(args, "--config");
        var shipped = ValueOf(args, "--shipped");
        var early = new ContentReport();
        var (monsters, items, ordinary, made, alchemist, chests) = data is null ? (null, null, null, null, null, null) : await LoadDataAsync(data, early, token);
        if (await Scripts.ScriptTools.RunAsync(args, output, new GameMarkNames(items, monsters), token) is { } done) return done;
        var (options, periods, dungeons) = OptionsOf(config, early);
        if (periods is not null && ordinary is not null) ordinary = ordinary.Union(periods.Drops.Select(d => d.Item)).ToHashSet();
        var maps = data is null ? null : await MapsAsync(data, token);
        // the second sources of an item that begins a quest: what of them the files name
        HashSet<uint> elsewhere = [.. chests ?? new HashSet<uint>(), .. data is null ? [] : DungeonPrizes(Path.Combine(data, "dungeons"), dungeons), .. periods?.Drops.Select(d => d.Item) ?? []];
        var only = args.SkipWhile(a => a != Option).Skip(1).FirstOrDefault(a => !a.StartsWith("--", StringComparison.Ordinal));
        only = only is not null && File.Exists(only) ? Path.GetFileName(only) : null;
        return ContentCommand.Run(args, Option, ".json", MaxBytes, (files, report) =>
        {
            foreach (var fault in early.Faults) report.Add(fault.File, fault.Pointer, fault.Code, fault.Severity, fault.Message);
            var all = new ContentReport();
            Check(files, monsters, items, options.Limits, all, shipped, ordinary, maps, config is null ? null : options.Places, alchemist, periods, made, elsewhere);
            foreach (var fault in all.Faults.Where(f => only is null || f.File == only || f.File == Path.ChangeExtension(only, ".json")))
            {
                report.Add(fault.File, fault.Pointer, fault.Code, fault.Severity, fault.Message);
            }
        }, output, Scripts.ScriptCompiler.Suffix);
    }

    private const string Help = """
        --check-quests <folder|file> [--data <folder>] [--config <file>]
          Checks the quest files (*.quest) and their texts (*.json) of a folder: every fault at once, as a JSON array; exit 1 on an error.
          --text    a line for each fault, for a person, in the place of the JSON.
          --data    the server's data folder (item_proto, mob_proto, the drop tables, the chests and what the crafts take): also checks that the items and monsters exist, the stacks, that no drop of a quest is an ordinary item, and whether
                    an item that begins a quest also comes from a chest or a dungeon's prize (a dungeon file with a fault is left out: --check-dungeons says it).
          --shipped the folder of the shipped quests: warns when a file drops a step id the shipped file of its id has.
          --config  a JSON file (the realm's appsettings) whose Game:Quests:Limits are the limits used, whose Game:Quests:Places the places of the scripts and
                    whose Game:Periods:Dates their periods; without it the limits are the built-in defaults and no place and no period is looked for.
          What the server checks at its start and this does not (it has no running server): the teleporters, the guards of the dungeons and what the shops sell.
        --format-quests <folder|file> [--verify]
          Writes the scripts (*.quest) in their one form; a script with a fault is not touched. --verify writes nothing: exit 1 when a file is not in form.
        --describe-quests <folder|file> [--texts] [--language pt|en] [--data <folder>]
          Tells each script in a few lines: who gives it, the levels, the steps and the prizes. --texts adds every number of each person and all that the player reads, in one language.
        --play-quest <file> [--level n] [--class warrior|ninja|sura|shaman] [--kingdom shinsoo|chunjo|jinno] [--language pt|en] [--data <folder>] [--config <file>]
          Plays a script in the terminal, with no server, client or database: the player exists only here. 'help' lists what he can do.
          --commands <file>  the commands come from a file, one on each line: exit 1 at the first that cannot be done, or when an 'expect' is not met.
          --all-ways         every answer, both ends of every draw and every step, told at once. With --commands, the file first makes the player what he has to be (his path, his horse).
                             Exit 1 when he never came to a step; 'skip <step>...' in that file names the ones that are for another player.
          --data             the realm's own items, monsters and experience; without it every number exists and has the name the script gives it.
        """;

    internal static string? ValueOf(string[] args, string name)
    {
        var at = Array.IndexOf(args, name);
        return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
    }

    /// <returns>The periods are null without a file that can be read: then none is looked for</returns>
    private static (QuestOptions Quests, Periods.PeriodsOptions? Periods, DungeonOptions Dungeons) OptionsOf(string? config, ContentReport report)
    {
        var options = new QuestOptions();
        var dungeons = new DungeonOptions();
        if (config is null) return (options, null, dungeons);
        try
        {
            var read = new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(config), optional: false).Build();
            read.GetSection("Game:Quests").Bind(options);
            var periods = new Periods.PeriodsOptions();
            read.GetSection("Game:Periods").Bind(periods);
            if (periods.Problem() is { } problem) report.Error(Path.GetFileName(config), "", ContentCodes.BadValue, problem);
            read.GetSection("Game:Dungeons").Bind(dungeons);
            return (options, periods, dungeons);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException)
        {
            report.Error(Path.GetFileName(config), "", ContentCodes.FileUnreadable, $"The config file cannot be read: {e.Message}");
        }

        return (options, null, dungeons);
    }

    /// <summary>What the dungeons of the data folder give as a prize. Their faults are for <c>--check-dungeons</c>, not for the quests</summary>
    private static IEnumerable<uint> DungeonPrizes(string folder, DungeonOptions options)
    {
        if (!Directory.Exists(folder)) return [];
        var faults = new ContentReport();
        options.Limits.MaxMonsters = options.MaxMonstersAtOnce;
        options.Limits.MaxOfCopies = options.MaxMonstersOfCopies;
        var files = ContentFiles.List(folder, ".json", faults).Select(p => (Name: Path.GetFileName(p), Bytes: ContentFiles.Read(folder, p, Dungeons.DungeonCheck.MaxBytes, faults)));
        return Dungeons.DungeonCheck.Run(files.Where(f => f.Bytes is not null).Select(f => (f.Name, f.Bytes!)), options.Limits, faults).SelectMany(d => d.File.Prize?.ItemList ?? []).Select(i => i.Item);
    }

    internal static void Check(IReadOnlyList<(string Name, byte[] Bytes)> files, IMonsterManager? monsters, IItemManager? items, QuestLimits limits, ContentReport report, string? shippedFolder = null, IReadOnlySet<uint>? ordinary = null, IReadOnlySet<string>? maps = null, IReadOnlyDictionary<string, QuestPlace>? places = null, Alchemist.AlchemistFile? alchemist = null, Periods.PeriodsOptions? periods = null, IReadOnlySet<uint>? made = null, IReadOnlySet<uint>? elsewhere = null)
    {
        var definitions = new List<QuestDefinition>();
        foreach (var (name, bytes) in files.Where(f => QuestDefinition.IsQuest(f.Name)))
        {
            if (QuestDefinition.Read(name, bytes, report) is not { } definition) continue;
            if (definitions.Exists(d => d.Id == definition.Id)) report.Error(name, "", ContentCodes.DuplicateId, $"The id '{definition.Id}' is in another file of the same folder.");
            else definitions.Add(definition);
        }

        var texts = LoadTexts([.. files.Where(f => !QuestDefinition.IsQuest(f.Name)).Select(f => (f.Name, Encoding.UTF8.GetString(f.Bytes)))], [.. definitions.Select(d => d.Id)], report);
        AddScripts(definitions, texts, report);
        foreach (var d in definitions) QuestDefinitionChecks.Check(d, texts, monsters, items, limits, new HashSet<uint>(), report, null, ordinary, places, null, alchemist, periods, made: made);
        foreach (var d in definitions) AlsoComesFrom(d, elsewhere ?? new HashSet<uint>(), report);
        if (maps is not null)
        {
            foreach (var d in definitions)
                foreach (var map in d.Script.Maps)
                    if (!maps.Contains(map)) report.Warn(d.Source, d.PlaceOf($"/maps/{map}"), "unknown_map", $"The realm has no map '{map}', so 'map is {map}' is never true.");
        }

        LastingBonuses(definitions, limits, report);
        UseClashes(definitions, report);
        GivenAgain(definitions, report);
        DropClashes(definitions, report);
        FolderFaults(definitions, report);
        if (shippedFolder is not null) DroppedSteps(definitions, shippedFolder, report);
        DataNames(definitions, new GameMarkNames(items, monsters), report);
    }

    /// <summary>The data has one name for every language: says which one an English text shows. Last and few, so that these can never be the fault too many, which is an error</summary>
    private static void DataNames(List<QuestDefinition> definitions, GameMarkNames names, ContentReport report)
    {
        foreach (var d in definitions)
        {
            foreach (var bare in d.Script.BareNames)
            {
                if (report.Faults.Count >= ContentReport.MaxFaults / 2) return;
                if (names.NameOf(bare.Kind, bare.Number.ToString(CultureInfo.InvariantCulture)) is not { } shows) continue;
                var write = bare.ByLevel ? "write words at the end of each line of its 'by level'" : $"write your own words: {{{bare.Mark}|...}}";
                report.Warn(d.Source, d.PlaceOf(bare.Pointer), "data_name", $"'{{{bare.Mark}}}' shows '{shows}' in the English text too. If that is not its English name, {write}.");
            }
        }
    }

    /// <summary>Puts the texts of the scripts beside the ones of the files, and says which keys of a texts file can replace nothing</summary>
    internal static void AddScripts(IEnumerable<QuestDefinition> definitions, QuestTexts texts, ContentReport report)
    {
        foreach (var d in definitions)
        {
            foreach (var key in texts.AddScript(d.Id, d.Script.Texts))
                report.Error(d.Source, "", "position_key", $"The texts file of the quest replaces '{key}', which is a place in the script: it moves with the next line written above it. Give the text a name in the script (@some.name before it) and use that name.");
        }
    }

    /// <summary>A realm's file replaces the shipped one of its id whole: a step id the shipped file has and this one drops leaves the players who saved it stuck, so it is a warning</summary>
    private static void DroppedSteps(List<QuestDefinition> definitions, string shippedFolder, ContentReport report)
    {
        var shipped = new ContentReport();
        foreach (var path in ContentFiles.List(shippedFolder, Scripts.ScriptCompiler.Suffix, shipped))
        {
            if (ContentFiles.Read(shippedFolder, path, Scripts.ScriptCompiler.MaxBytes, shipped) is not { } bytes) continue;
            if (QuestDefinition.Read(Path.GetFileName(path), bytes, shipped) is not { } ours) continue;
            if (definitions.FirstOrDefault(d => d.Id == ours.Id) is not { } own) continue;
            foreach (var step in ours.Script.Steps.Where(s => own.Script.StepNamed(s.Name) is null && !own.Script.StepWas.ContainsKey(s.Name)))
            {
                report.Warn(own.Source, own.PlaceOf("/steps"), "step_dropped", $"The shipped file has the step '{step.Name}' and this one does not: a player saved on it has no step to play on.");
            }

            foreach (var mark in ours.Script.Pays.Select(p => p.Mark).OfType<string>().Distinct())
            {
                if (own.Script.Pays.Any(p => p.Mark == mark) || own.Script.FlagWas.ContainsKey(mark)) continue;
                report.Warn(own.Source, own.PlaceOf("/pays/0"), "payment_dropped", $"The shipped file has the payment saved as '{mark}' and this one does not: under a new name it is paid again to whoever had it. If it was only renamed, write 'pay new_name was {(mark.StartsWith("paid_", StringComparison.Ordinal) ? mark[5..] : "saved as " + mark)} {{'.");
            }
        }

        foreach (var fault in shipped.Faults) report.Warn(fault.File, fault.Pointer, fault.Code, "the shipped file: " + fault.Message);
    }

    private static QuestTexts LoadTexts(List<(string, string)> all, HashSet<string> scripts, ContentReport report)
    {
        var recorder = new Recorder();
        var valid = new List<(string, string)>();
        foreach (var file in all.OrderBy(f => f.Item1, StringComparer.Ordinal))
        {
            try
            {
                new QuestTexts(NullLogger<QuestTexts>.Instance, new NullFileProvider(), Options.Create(new GameOptions())).Load([file]); // alone: a file that is not JSON names itself
                valid.Add(file);
            }
            catch (FatalLoadException e)
            {
                report.Error(file.Item1, "", ContentCodes.InvalidJson, e.Message);
            }
        }

        var texts = new QuestTexts(recorder, new NullFileProvider(), Options.Create(new GameOptions())) { ScriptIds = scripts };
        texts.Load(valid);
        foreach (var problem in recorder.Problems)
        {
            var text = problem.Replace("Quest texts: ", "", StringComparison.Ordinal);
            var file = text.Split(':')[0].Replace("quests/shipped/", "", StringComparison.Ordinal).Replace("quests/", "", StringComparison.Ordinal);
            report.Error(file, "", "bad_text", text);
        }

        return texts;
    }

    /// <summary>The names of the realm's maps, or null when the folder has no list of them</summary>
    private static async Task<IReadOnlySet<string>?> MapsAsync(string data, CancellationToken token)
    {
        var list = Path.Combine(data, "atlasinfo.txt");
        if (!File.Exists(list)) return null;
        return (await File.ReadAllLinesAsync(list, token)).Select(l => l.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries)).Where(l => l.Length > 0).Select(l => l[0]).ToHashSet(StringComparer.Ordinal);
    }

    private static async Task<(IMonsterManager?, IItemManager?, IReadOnlySet<uint>?, IReadOnlySet<uint>?, Alchemist.AlchemistFile?, IReadOnlySet<uint>?)> LoadDataAsync(string data, ContentReport report, CancellationToken token)
    {
        try
        {
            using var provider = new PhysicalFileProvider(Path.GetFullPath(data));
            var monsters = new MonsterManager(NullLogger<MonsterManager>.Instance, provider);
            await monsters.LoadAsync(token);
            var items = new ItemManager(NullLogger<ItemManager>.Instance, provider, Options.Create(new GameOptions()));
            await items.LoadAsync(token);
            var (ordinary, made, alchemist, chests) = await OrdinaryItems.LoadAsync(provider, items, token);
            return (monsters, items, ordinary, made, alchemist, chests);
        }
        catch (Exception e) when (e is IOException or DirectoryNotFoundException or UnauthorizedAccessException or FatalLoadException)
        {
            report.Error(data, "", ContentCodes.FileUnreadable, $"The data folder cannot be read: {e.Message}");
            return (null, null, null, null, null, null);
        }
    }

    /// <summary>One item does one thing: two scripts with an <c>on use</c> for it are a fault</summary>
    internal static void UseClashes(IEnumerable<QuestDefinition> definitions, ContentReport report)
    {
        var owner = new Dictionary<uint, string>();
        foreach (var d in definitions)
            foreach (var use in d.Script.Uses)
                if (!owner.TryAdd(use.Item, d.Id)) report.Error(d.Source, d.PlaceOf($"/takes/{use.Item}"), ContentCodes.BadValue, $"'{d.Id}' and '{owner[use.Item]}' both have an 'on use' for item {use.Item}. Only one quest can say what it does.");
    }

    /// <summary>An item that begins a quest with 'repeats' is what each prize costs, so no quest that can be done again gives one: it would pay itself for ever</summary>
    internal static void GivenAgain(IReadOnlyCollection<QuestDefinition> definitions, ContentReport report)
    {
        foreach (var d in definitions.Where(d => d.Script.Repeats && d.Script.BeginsByUse))
            foreach (var use in d.Script.Uses)
                if (definitions.FirstOrDefault(o => (o.Script.Repeats || o.Script.Rounds) && o.Script.Pays.Any(p => p.Reward.Items.Any(i => i.Item == use.Item))) is { } giver)
                    report.Error(giver.Source, giver.PlaceOf("/pays/0"), BookSourceCode, $"'{giver.Id}' can be done again and gives item {use.Item}, which begins '{d.Id}', a quest that 'repeats': a prize without an end. Only a quest that is done once may give it.");
    }

    /// <summary>The item that begins a quest with 'repeats' has a second source, <paramref name="elsewhere"/>: allowed, and said</summary>
    internal static void AlsoComesFrom(QuestDefinition d, IReadOnlySet<uint> elsewhere, ContentReport report)
    {
        if (d.Script is not { Repeats: true, BeginsByUse: true }) return;
        foreach (var use in d.Script.Uses.Where(u => elsewhere.Contains(u.Item)))
            report.Warn(d.Source, d.PlaceOf($"/takes/{use.Item}"), BookSourceCode, $"Item {use.Item}, which begins this quest, also comes from a chest, a dungeon's prize or a period's drop. Count those too: each item is one more prize.");
    }

    /// <summary>The item that begins a quest with 'repeats' can be had without an end</summary>
    internal const string BookSourceCode = "endless_start";

    /// <summary>An item is bound to its owner for every quest, or for none: two drops of it say the same</summary>
    internal static void DropClashes(IEnumerable<QuestDefinition> definitions, ContentReport report)
    {
        var first = new Dictionary<uint, (string Quest, bool Tradeable)>();
        foreach (var d in definitions)
            for (var s = 0; s < d.Script.Steps.Length; s++)
                for (var i = 0; i < d.Script.Steps[s].Drops.Count; i++)
                {
                    var drop = d.Script.Steps[s].Drops[i];
                    if (first.TryAdd(drop.Item, (d.Id, drop.Tradeable)) || first[drop.Item] is var other && other.Tradeable == drop.Tradeable) continue;
                    report.Error(d.Source, d.PlaceOf($"/steps/{s}/drops/{i}/item"), ContentCodes.BadValue, $"Item {drop.Item} is 'tradeable' in one drop and not in another ('{other.Quest}' and '{d.Id}'). It is bound to its owner for every quest or for none: write the word in both, or in neither.");
                }
    }

    /// <summary>What only the whole folder shows: an <c>after</c> that names a quest that is not there, a circle of <c>after</c>, two quests that begin on one person with the same levels</summary>
    private static void FolderFaults(List<QuestDefinition> definitions, ContentReport report)
    {
        ServerFlagClashes(definitions, report);
        var byId = definitions.ToDictionary(d => d.Id, StringComparer.Ordinal);
        foreach (var d in definitions)
        {
            foreach (var after in d.Start.After)
            {
                if (!byId.ContainsKey(after)) report.Warn(d.Source, d.PlaceOf("/start/after"), "unknown_quest", $"'after' names the quest '{after}', which is not a file in this folder (fine when it is a quest of the server's own).");
            }

            foreach (var asked in d.Script.Reads)
                if (byId.TryGetValue(asked, out var never) && (never.Script.Repeats || never.Script.Rounds)) report.Warn(d.Source, d.PlaceOf("/start/after"), "never_reached", $"the quest '{asked}' {(never.Script.Repeats ? "'repeats'" : never.Script.EachTime ? "is 'each time'" : "is 'daily'")}, so it is never done: whoever waits for that waits for ever.");

            if (Reaches(d, d, byId, [])) report.Error(d.Source, d.PlaceOf("/start/after"), "circular_after", "The quests that come after each other make a circle.");
        }

        for (var i = 0; i < definitions.Count; i++)
        {
            for (var j = i + 1; j < definitions.Count; j++)
            {
                var a = definitions[i];
                var b = definitions[j];
                if (!a.Start.Npcs.Any(n => b.Start.Npcs.Any(m => a.Npcs[n] == b.Npcs[m]))) continue;
                if (Reaches(a, b, byId, []) || Reaches(b, a, byId, [])) continue; // one comes after the other: the person answers the earlier one only until it is done
                if (Overlap(a.Start, b.Start)) report.Warn(a.Source, a.PlaceOf("/start"), "same_npc_overlap", $"'{a.Id}' and '{b.Id}' begin on the same person with overlapping levels; the person will list both.");
            }
        }
    }

    /// <summary>Two quests that set the same server flag (a name with <c>{kingdom}</c> is each of the three kingdoms') are one flag to everything that reads it: a fault, unless both say <c>shared</c></summary>
    internal static void ServerFlagClashes(IEnumerable<QuestDefinition> definitions, ContentReport report)
    {
        var owner = new Dictionary<string, (string Id, bool Shared)>(StringComparer.Ordinal);
        foreach (var d in definitions)
        {
            var set = d.Script.ServerNumbers.Select(n => (Name: n.Value.Number, n.Value.Shared, At: $"/server/{n.Key}"));
            foreach (var (written, shared, at) in set)
            {
                for (var empire = 1; empire <= 3; empire++)
                {
                    var number = empire.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    var name = written.Replace("{kingdom}", number, StringComparison.Ordinal);
                    if (!owner.TryGetValue(name, out var other)) owner[name] = (d.Id, shared);
                    else if (other.Id == d.Id || shared && other.Shared) continue;
                    else
                    {
                        report.Error(d.Source, d.PlaceOf(at), ContentCodes.BadValue, $"'{d.Id}' and '{other.Id}' add to the same number of the server, '{name}'. Give it another name or, when it is meant, write 'shared' at the end of the line in both scripts.");
                        break; // once, not for each kingdom
                    }
                }
            }
        }
    }

    /// <summary>What a character can have for good, by all the scripts together, is held to the realm's highest value of each bonus: none, unless the realm names it</summary>
    internal static void LastingBonuses(IEnumerable<QuestDefinition> definitions, QuestLimits limits, ContentReport report)
    {
        var sums = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var d in definitions)
        {
            for (var i = 0; i < d.Script.Pays.Count; i++)
            {
                foreach (var bonus in d.Script.Pays[i].Bonuses)
                {
                    var sum = sums[bonus.Name] = sums.GetValueOrDefault(bonus.Name) + bonus.Value;
                    if (!limits.LastingBonuses.TryGetValue(bonus.Name, out var most))
                        report.Error(d.Source, d.PlaceOf($"/pays/{i}"), "over_limit", $"This gives '{bonus.Name}' for good, and this realm allows no script to. Game:Quests:Limits:LastingBonuses:{bonus.Name} is the most a character may have of it.");
                    else if (sum > most)
                        report.Error(d.Source, d.PlaceOf($"/pays/{i}"), "over_limit", $"With this the quests give {sum} of '{bonus.Name}' for good; Game:Quests:Limits:LastingBonuses:{bonus.Name} is {most}.");
                }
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

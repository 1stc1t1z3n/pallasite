using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Extensions;
using Pallasite.Core.Utils;
using Pallasite.Game;
using Pallasite.Game.Alchemist;
using Pallasite.Game.Brewing;
using Pallasite.Game.Content;
using Pallasite.Game.Drops;
using Pallasite.Game.Fishing;
using Pallasite.Game.Lands;
using Pallasite.Game.Mining;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Quest.Files;
using Pallasite.Game.Services;
using Pallasite.Game.Shops;

namespace Pallasite.WikiExportTool;

public static class Program
{
    private const string IncludeUnobtainable = "--include-unobtainable", IncludeSpots = "--include-spots";

    private const string Usage = """
        pallasite-wiki-export <server-folder> <output-folder> [--include-unobtainable] [--include-spots]

          <server-folder>  has the appsettings.json of the game server and its data folder
          <output-folder>  is created; the files of an older export are replaced and nothing else is touched.
                           It cannot be the server's folder, inside it, or have it inside
          --include-unobtainable  also the items and skills no player can get by the data: not to be published
          --include-spots  also where monsters appear, in cells of a fiftieth of the map, for a wiki that draws them. Bosses are left out
        """;

    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        // read as a file and never placed inside a page: the accents stay as they are
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static async Task<int> Main(string[] args) => await RunAsync(args, Console.Out, Console.Error);

    /// <summary>Reads a server's data with the server's own loaders and writes it as players may read it; 0 is success.</summary>
    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        var includeUnobtainable = args.Contains(IncludeUnobtainable);
        var includeSpots = args.Contains(IncludeSpots);
        args = [.. args.Where(a => a is not (IncludeUnobtainable or IncludeSpots))];
        if (args.Length != 2 || !Directory.Exists(Path.Combine(args[0], "data")))
        {
            await error.WriteLineAsync(Usage);
            return 2;
        }

        try
        {
            // Who publishes the output folder would take the settings of the server with it.
            if (Overlap(args[0], args[1]) || Overlap(Path.Combine(args[0], "data"), args[1]))
            {
                await error.WriteLineAsync("The output folder cannot be the server's folder, inside it, or have it inside");
                return 2;
            }

            var (source, unnumbered) = await LoadAsync(Path.GetFullPath(args[0]), error);
            var (files, leftOutItems, leftOutSkills) = WikiExport.Build(source, includeUnobtainable, includeSpots);
            var folder = Directory.CreateDirectory(args[1]).FullName;
            // export.json says that the export is whole: it goes away first and comes back last. Of the folder, only our own names are touched.
            var last = Path.Combine(folder, "export.json");
            File.Delete(last);
            foreach (var (file, _) in files) File.Delete(Path.Combine(folder, file + ".json"));
            foreach (var file in (string[])[WikiExport.SpotsFile, WikiExport.WardsFile]) File.Delete(Path.Combine(folder, file + ".json")); // of an older run that had them
            foreach (var (file, rows) in files)
            {
                // one row per line: comparing two exports shows what changed
                await File.WriteAllTextAsync(Path.Combine(folder, file + ".json"),
                    rows.Count == 0 ? "[]\n" : "[\n" + string.Join(",\n", rows.Select(r => JsonSerializer.Serialize(r, r.GetType(), Json))) + "\n]\n");
                await output.WriteLineAsync($"{file}: {rows.Count}");
            }

            var zero = files.Single(f => f.File == "drops").Rows.Cast<DropRow>().Count(r => r.Chance == 0);
            if (zero > 0) await output.WriteLineAsync($"{zero} drops have a chance of 0 on a plain kill: they stay in, the server still draws them with a drop bonus or on a lucky kill");

            await output.WriteLineAsync(includeUnobtainable
                ? "It has what no player can get: do not publish it"
                : $"Left out, no player can get them by the data: {leftOutItems} items and {leftOutSkills} skills");
            foreach (var map in unnumbered) await error.WriteLineAsync($"Left out, without a number in maps/index: {map}");
            await File.WriteAllTextAsync(last, JsonSerializer.Serialize(new
            {
                WikiExport.Format, ServerVersion = typeof(ItemManager).Assembly.GetName().Version?.ToString(), AtUtc = DateTime.UtcNow, IncludesUnobtainable = includeUnobtainable, ZeroChanceDrops = zero,
                Files = files.ToDictionary(f => f.File, f => f.Rows.Count)
            }, Json) + "\n");
            return 0;
        }
        catch (Exception e) when (FatalLoadException.Find(e) is { } fatal)
        {
            await error.WriteLineAsync(fatal.Message);
            return FatalLoadException.ExitCode;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or OptionsValidationException or ParserException)
        {
            await error.WriteLineAsync(e.Message);
            return 1;
        }
    }

    /// <summary>One is the other or is inside it, once the links are followed</summary>
    internal static bool Overlap(string a, string b)
    {
        var (first, second) = (Inside(a), Inside(b));
        // Without regard to case on every system: a disk of Linux or macOS can be so too, and refusing one folder too many does no harm.
        return first.StartsWith(second, StringComparison.OrdinalIgnoreCase) || second.StartsWith(first, StringComparison.OrdinalIgnoreCase);

        static string Inside(string path)
        {
            path = Real(path);
            return Path.EndsInDirectorySeparator(path) ? path : path + Path.DirectorySeparatorChar;
        }
    }

    /// <summary>The full path with every link on the way followed; what does not exist yet stays as it is</summary>
    private static string Real(string path)
    {
        var full = Path.GetFullPath(path);
        var real = Path.GetPathRoot(full)!;
        foreach (var part in full[real.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            real = Path.Combine(real, part);
            if (Directory.Exists(real) && Directory.ResolveLinkTarget(real, returnFinalTarget: true) is { } target) real = Real(target.FullName);
        }

        return real;
    }

    private static async Task<(WikiSource Source, IReadOnlyList<string> Unnumbered)> LoadAsync(string server, TextWriter error)
    {
        var configuration = new ConfigurationBuilder().AddPallasiteDefaults()
            .AddJsonFile(Path.Combine(server, "appsettings.json"), optional: true)
            .AddJsonFile(Path.Combine(server, "appsettings.Production.json"), optional: true)
            .AddJsonFile(Path.Combine(server, LocalSettings.FileName), optional: true).AddEnvironmentVariables().Build();
        using var files = new PhysicalFileProvider(Path.Combine(server, "data"));
        // the loaders of the data and nothing else: no database, no cache, no network
        var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration).AddSingleton<IFileProvider>(files)
            .AddLogging(l => l.SetMinimumLevel(LogLevel.Warning).AddProvider(new ErrorLog(error)))
            .AddSingleton<Random>(SecureRandom.Instance).AddGameOptions()
            .AddSingleton<IParserService, ParserService>().AddSingleton<ISpawnGroupProvider, SpawnGroupProvider>()
            .AddSingleton<ISpawnPointProvider, SpawnPointProvider>();
        services.AddLoadable<IItemManager, ItemManager>();
        services.AddLoadable<IMonsterManager, MonsterManager>();
        services.AddSingleton<IStructuredFileProvider, StructuredFileProvider>();
        services.AddLoadable<IAnimationManager, AnimationManager>();
        services.AddLoadable<ISkillManager, SkillManager>();
        services.AddLoadable<IDropProvider, DropProvider>();
        services.AddLoadable<RefineTables, RefineTables>();
        services.AddLoadable<ItemAttributeTables, ItemAttributeTables>();
        services.AddLoadable<INpcShopProvider, TsvShopProvider>();
        services.AddLoadable<IExperienceManager, ExperienceManager>();
        services.AddLoadable<SpecialItemGroups, SpecialItemGroups>();
        services.AddLoadable<BrewingService, BrewingService>();
        await using var provider = services.BuildServiceProvider();
        foreach (var loadable in provider.GetServices<ILoadable>()) await loadable.LoadAsync();

        var game = provider.GetRequiredService<IOptions<GameOptions>>().Value;
        var numbers = MapNumbers(files);
        // a closed map is not one players can be in
        var hosted = (configuration.GetSection("maps").Get<string[]>() ?? []).Where(m => !game.Maps.IsClosed(m)).ToArray();
        var sizes = await AtlasProvider.ReadAsync(files, provider.GetRequiredService<ILogger<AtlasProvider>>());
        var maps = new List<WikiMap>();
        foreach (var name in hosted.Where(numbers.ContainsKey))
        {
            var size = sizes.FirstOrDefault(a => a.MapName == name) ?? throw new InvalidDataException($"{name} is in \"maps\" but not in atlasinfo.txt");
            try
            {
                maps.Add(new(numbers[name], size.Width, size.Height, await provider.GetRequiredService<ISpawnPointProvider>().GetSpawnPointsForMapAsync(name)));
            }
            catch (Exception e) when (e is FormatException or OverflowException or ArgumentException or IndexOutOfRangeException)
            {
                throw new InvalidDataException($"{name}: a spawn file has a line the game server cannot read either ({e.Message})", e);
            }
        }

        var fishing = game.Fishing.Enabled ? await ReadAsync<FishingFile>(files, "fishing.json", FishingFile.TryParse) : null;
        fishing?.Places.RemoveAll(p => !p.Maps.Exists(hosted.Contains));
        var mining = game.Mining.Enabled ? await ReadAsync<MiningFile>(files, "mining.json", MiningFile.TryParse) : null;
        mining?.Places.RemoveAll(p => !hosted.Contains(p.Map));
        var alchemist = await ReadAsync<AlchemistFile>(files, "alchemist.json", AlchemistFile.TryParse);
        // guild land is on with lands.json; what a guild builds counts when it has a plot on one of the maps
        var lands = await ReadAsync<LandFile>(files, "lands.json", LandFile.TryParse);
        var buildings = lands?.Lands!.Any(p => hosted.Contains(p!.Map)) == true ? await ReadAsync<BuildingFile>(files, "buildings.json", BuildingFile.TryParse) : null;
        var dungeons = await DungeonsAsync(files, game);
        var faults = new ContentReport();
        var quests = await QuestCheck.RunningAsync(Path.Combine(server, "data"), game, faults);
        foreach (var fault in faults.Faults.Where(f => f.Severity == ContentFault.Error)) await error.WriteLineAsync($"Error: quests/{fault.File} {fault.Pointer}: {fault.Message}");

        var groups = provider.GetRequiredService<ISpawnGroupProvider>();
        return (new WikiSource(
                provider.GetRequiredService<IItemManager>(), ((ItemManager)provider.GetRequiredService<IItemManager>()).Items,
                provider.GetRequiredService<IMonsterManager>().GetMonsters(), provider.GetRequiredService<IAnimationManager>(), ((SkillManager)provider.GetRequiredService<ISkillManager>()).Skills,
                provider.GetRequiredService<IDropProvider>(), provider.GetRequiredService<RefineTables>(), provider.GetRequiredService<ItemAttributeTables>(),
                provider.GetRequiredService<INpcShopProvider>(), provider.GetRequiredService<IExperienceManager>(), maps,
                // of a repeated number the last one counts, as in World
                (await groups.GetSpawnGroupsAsync()).GroupBy(g => g.Id).ToDictionary(g => g.Key, g => g.Last()),
                (await groups.GetSpawnGroupCollectionsAsync()).GroupBy(g => g.Id).ToDictionary(g => g.Key, g => g.Last()),
                game, dungeons, quests, provider.GetRequiredService<SpecialItemGroups>(), provider.GetRequiredService<BrewingService>().File, fishing, mining, alchemist, buildings),
            [.. hosted.Where(m => !numbers.ContainsKey(m))]);
    }

    private delegate bool Parse<T>(string text, out T file, out string error);

    /// <summary>A file of a craft, checked as the server's start does; null when the realm has none</summary>
    private static async Task<T?> ReadAsync<T>(PhysicalFileProvider files, string name, Parse<T> parse) where T : class
    {
        var info = files.GetFileInfo(name);
        if (!info.Exists) return null;
        using var reader = new StreamReader(info.CreateReadStream());
        return parse(await reader.ReadToEndAsync(), out var file, out var error) ? file : throw new FatalLoadException($"{name}: {error}");
    }

    /// <summary>The dungeons that are on, read and checked as the server's start does</summary>
    private static async Task<IReadOnlyList<DungeonFile>> DungeonsAsync(PhysicalFileProvider files, GameOptions game)
    {
        var report = new ContentReport();
        var limits = game.Dungeons.Limits;
        (limits.MaxMonsters, limits.MaxOfCopies) = (game.Dungeons.MaxMonstersAtOnce, game.Dungeons.MaxMonstersOfCopies);
        var good = DungeonCheck.Run(await DungeonManager.ReadFilesAsync(files, report, CancellationToken.None), limits, report);
        if (report.ExitCode != 0) throw new FatalLoadException(DungeonCheck.Describe(report));
        return [.. good.Select(g => g.File).Where(f => f.Enabled)];
    }

    /// <summary><c>maps/index</c>, one "number folder" per line: the server knows its maps by folder, and the wiki by number.</summary>
    private static Dictionary<string, uint> MapNumbers(PhysicalFileProvider files)
    {
        var numbers = new Dictionary<string, uint>();
        var file = files.GetFileInfo("maps/index");
        if (!file.Exists) return numbers;
        using var reader = new StreamReader(file.CreateReadStream());
        while (reader.ReadLine() is { } line)
        {
            var cells = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (cells.Length == 0 || cells[0].StartsWith('#')) continue;
            if (cells.Length < 2 || !uint.TryParse(cells[0], CultureInfo.InvariantCulture, out var number)) throw new InvalidDataException($"maps/index: \"{line}\" is not a number and a folder");
            if (!numbers.TryAdd(cells[1], number)) throw new InvalidDataException($"maps/index: {cells[1]} is there twice");
        }

        return numbers;
    }

    /// <summary>What the loaders complain about, on the error output: a line of a table that is skipped in the game is missing in the wiki too.</summary>
    private sealed class ErrorLog(TextWriter error) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) error.WriteLine($"{logLevel}: {formatter(state, exception)}");
        }

        public void Dispose()
        {
        }
    }
}

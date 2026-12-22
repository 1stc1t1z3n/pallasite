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
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Services;
using Pallasite.Game.Shops;

namespace Pallasite.WikiExportTool;

public static class Program
{
    private const string Usage = """
        pallasite-wiki-export <server-folder> <output-folder>

          <server-folder>  has the appsettings.json of the game server and its data folder
          <output-folder>  is created; its files are replaced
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
        if (args.Length != 2 || !Directory.Exists(Path.Combine(args[0], "data")))
        {
            await error.WriteLineAsync(Usage);
            return 2;
        }

        try
        {
            var (source, unnumbered) = await LoadAsync(Path.GetFullPath(args[0]), error);
            var files = WikiExport.Build(source);
            var folder = Directory.CreateDirectory(args[1]).FullName;
            // export.json says that the export is whole: it goes away first and comes back last
            var last = Path.Combine(folder, "export.json");
            File.Delete(last);
            foreach (var (file, rows) in files)
            {
                // one row per line: comparing two exports shows what changed
                await File.WriteAllTextAsync(Path.Combine(folder, file + ".json"),
                    rows.Count == 0 ? "[]\n" : "[\n" + string.Join(",\n", rows.Select(r => JsonSerializer.Serialize(r, r.GetType(), Json))) + "\n]\n");
                await output.WriteLineAsync($"{file}: {rows.Count}");
            }

            foreach (var map in unnumbered) await error.WriteLineAsync($"Left out, without a number in maps/index: {map}");
            await File.WriteAllTextAsync(last, JsonSerializer.Serialize(new
            {
                WikiExport.Format, ServerVersion = typeof(ItemManager).Assembly.GetName().Version?.ToString(), AtUtc = DateTime.UtcNow,
                Files = files.ToDictionary(f => f.File, f => f.Rows.Count)
            }, Json) + "\n");
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or OptionsValidationException or ParserException)
        {
            await error.WriteLineAsync(e.Message);
            return 1;
        }
    }

    private static async Task<(WikiSource Source, IReadOnlyList<string> Unnumbered)> LoadAsync(string server, TextWriter error)
    {
        var configuration = new ConfigurationBuilder().AddPallasiteDefaults()
            .AddJsonFile(Path.Combine(server, "appsettings.json"), optional: true)
            .AddJsonFile(Path.Combine(server, "appsettings.Production.json"), optional: true).AddEnvironmentVariables().Build();
        using var files = new PhysicalFileProvider(Path.Combine(server, "data"));
        // the loaders of the data and nothing else: no database, no cache, no network
        var services = new ServiceCollection().AddSingleton<IConfiguration>(configuration).AddSingleton<IFileProvider>(files)
            .AddLogging(l => l.SetMinimumLevel(LogLevel.Warning).AddProvider(new ErrorLog(error)))
            .AddSingleton<Random>(SecureRandom.Instance).AddGameOptions()
            .AddSingleton<IParserService, ParserService>().AddSingleton<ISpawnGroupProvider, SpawnGroupProvider>()
            .AddSingleton<ISpawnPointProvider, SpawnPointProvider>();
        services.AddLoadable<IItemManager, ItemManager>();
        services.AddLoadable<IMonsterManager, MonsterManager>();
        services.AddLoadable<ISkillManager, SkillManager>();
        services.AddLoadable<IDropProvider, DropProvider>();
        services.AddLoadable<RefineTables, RefineTables>();
        services.AddLoadable<ItemAttributeTables, ItemAttributeTables>();
        services.AddLoadable<INpcShopProvider, TsvShopProvider>();
        services.AddLoadable<IExperienceManager, ExperienceManager>();
        await using var provider = services.BuildServiceProvider();
        foreach (var loadable in provider.GetServices<ILoadable>()) await loadable.LoadAsync();

        var numbers = MapNumbers(files);
        var hosted = configuration.GetSection("maps").Get<string[]>() ?? [];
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

        var groups = provider.GetRequiredService<ISpawnGroupProvider>();
        return (new WikiSource(
                provider.GetRequiredService<IItemManager>(), ((ItemManager)provider.GetRequiredService<IItemManager>()).Items,
                provider.GetRequiredService<IMonsterManager>().GetMonsters(), ((SkillManager)provider.GetRequiredService<ISkillManager>()).Skills,
                provider.GetRequiredService<IDropProvider>(), provider.GetRequiredService<RefineTables>(), provider.GetRequiredService<ItemAttributeTables>(),
                provider.GetRequiredService<INpcShopProvider>(), provider.GetRequiredService<IExperienceManager>(), maps,
                // of a repeated number the last one counts, as in World
                (await groups.GetSpawnGroupsAsync()).GroupBy(g => g.Id).ToDictionary(g => g.Key, g => g.Last()),
                (await groups.GetSpawnGroupCollectionsAsync()).GroupBy(g => g.Id).ToDictionary(g => g.Key, g => g.Last()),
                provider.GetRequiredService<IOptions<GameOptions>>().Value),
            [.. hosted.Where(m => !numbers.ContainsKey(m))]);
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

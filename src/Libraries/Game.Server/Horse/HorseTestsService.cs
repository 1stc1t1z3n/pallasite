using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.Horse;

/// <summary>Reads <c>horse_tests.json</c> at the start (none by default), and checks what only the loaded server can say: maps and monsters exist</summary>
public sealed class HorseTestsService(ILogger<HorseTestsService> logger, IFileProvider files, IMonsterManager monsters) : ILoadable
{
    private HorseTestsFile _file = new();

    internal HorseTestsFile File => _file;

    /// <summary>For tests: the file that was read, instead of the data folder</summary>
    internal void Set(HorseTestsFile file) => _file = file;

    public async Task LoadAsync(CancellationToken token = default)
    {
        var info = files.GetFileInfo("horse_tests.json");
        if (!info.Exists) return;
        string text;
        try
        {
            await using var stream = info.CreateReadStream();
            using var reader = new StreamReader(stream);
            text = await reader.ReadToEndAsync(token);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new FatalLoadException($"horse_tests.json: the file cannot be read: {e.Message}");
        }

        if (!HorseTestsFile.TryParse(text, out var file, out var error)) throw new FatalLoadException($"horse_tests.json: {error}");
        Set(file);
        await monsters.LoadAsync(token); // all files of the start are read side by side: ensure the table is ready
        foreach (var monster in file.Hunts.Select(h => h.Monster).Concat(file.Tests.SelectMany(t => t.Monsters)).Distinct())
        {
            if (monsters.GetMonster(monster) is null) throw new FatalLoadException($"horse_tests.json: the monster {monster} is not in the table");
        }

        logger.LogInformation("Horse tests: {Rides} rides, {Hunts} hunts, {Tests} big tests", file.Rides.Count, file.Hunts.Count, file.Tests.Count);
    }

    /// <summary>The maps are known only when the world is loaded: a map that is not in this process is a warning (another core may hold it)</summary>
    internal void Validate(IWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        foreach (var map in _file.Rides.Select(r => r.Map).Distinct())
        {
            if (world.GetMapByName(map) is null) logger.LogWarning("horse_tests.json: the map {Map} is not a map of this process", map);
        }
    }
}

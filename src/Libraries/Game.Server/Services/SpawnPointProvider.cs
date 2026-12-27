using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.Game.World;

namespace Pallasite.Game.Services;

internal class SpawnPointProvider : ISpawnPointProvider
{
    private readonly ILogger<SpawnPointProvider> _logger;
    private readonly IParserService _parserService;
    private readonly IFileProvider _fileProvider;

    public SpawnPointProvider(ILogger<SpawnPointProvider> logger, IParserService parserService,
        IFileProvider fileProvider)
    {
        _logger = logger;
        _parserService = parserService;
        _fileProvider = fileProvider;
    }

    public async Task<SpawnPoint[]> GetSpawnPointsForMapAsync(string name)
    {
        var list = new List<SpawnPoint>();

        _logger.LogDebug("Loading spawn points for map {Map}", name);

        await AddSpawnPointsFromFileAsync($"maps/{name}/regen.txt", list);
        await AddSpawnPointsFromFileAsync($"maps/{name}/npc.txt", list);
        await AddSpawnPointsFromFileAsync($"maps/{name}/stone.txt", list);
        await AddSpawnPointsFromFileAsync($"maps/{name}/boss.txt", list);

        // a line with no time never appears on a map of the world (no public source); copies read no spawn file
        var timeless = list.RemoveAll(x => x.RespawnTime <= 0);
        if (timeless > 0)
        {
            _logger.LogWarning("Map {Map}: {Count} spawn lines have a time of 0 and were left out; a line appears once it has a time", name, timeless);
        }

        _logger.LogDebug("Found {Count:D} spawn points for map {Map}", list.Count, name);

        return list.ToArray();
    }

    private async Task AddSpawnPointsFromFileAsync(string filePath, List<SpawnPoint> list)
    {
        var file = _fileProvider.GetFileInfo(filePath);
        if (!file.Exists) return;

        await using var fs = file.CreateReadStream();
        using var sr = new StreamReader(fs);
        while (await sr.ReadLineAsync() is { } line)
        {
            var spawn = _parserService.GetSpawnFromLine(line);
            if (spawn is not null)
            {
                list.Add(spawn);
            }
        }

        ;
    }
}
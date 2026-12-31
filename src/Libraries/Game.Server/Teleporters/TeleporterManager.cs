using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.Game.World;

namespace Pallasite.Game.Teleporters;

/// <summary>
/// The teleporters of the data folder (<c>teleporters/*.json</c>, docs/design/world/teleporters.md). With no file nothing of this exists for a player.
/// The files are read once at the start; what the quest of each player asks is read only.
/// </summary>
internal sealed class TeleporterManager(ILogger<TeleporterManager> logger, IFileProvider files, IOnlyCopied? onlyCopied = null) : ILoadable
{
    private Dictionary<uint, TeleporterFile> _byNpc = new();

    internal int Count => _byNpc.Count;

    internal IEnumerable<TeleporterFile> All => _byNpc.Values;

    internal TeleporterFile? GetByNpc(uint npc) => _byNpc.GetValueOrDefault(npc);

    /// <summary>For tests: the teleporters that were read, instead of the folder</summary>
    internal void Set(IEnumerable<TeleporterFile> teleporters) => _byNpc = teleporters.ToDictionary(t => t.Npc);

    public async Task LoadAsync(CancellationToken token = default)
    {
        var loaded = new List<TeleporterFile>();
        var folder = files.GetDirectoryContents("teleporters");
        if (folder.Exists)
        {
            foreach (var info in folder.Where(f => !f.IsDirectory && f.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                         .OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                string text;
                try
                {
                    await using var stream = info.CreateReadStream();
                    using var reader = new StreamReader(stream);
                    text = await reader.ReadToEndAsync(token);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // any other error of a loadable is only logged, and then there is no teleporter: a file that cannot be read stops the start
                    throw new FatalLoadException($"teleporters/{info.Name}: the file cannot be read: {e.Message}");
                }

                var file = TeleporterFile.Parse(info.Name, text);
                if (loaded.Any(t => t.Id == file.Id)) throw new FatalLoadException($"teleporters/{info.Name}: the id {file.Id} is in another file");
                if (loaded.FirstOrDefault(t => t.Npc == file.Npc) is { } same)
                    throw new FatalLoadException($"teleporters/{info.Name}: the NPC {file.Npc} is the NPC of {same.Id} already");
                loaded.Add(file);
            }
        }

        Set(loaded);
        if (loaded.Count > 0) logger.LogInformation("{Count} teleporters: {Ids}", loaded.Count, string.Join(", ", loaded.Select(t => t.Id)));
    }

    /// <summary>The point of the world an arrival is, in world units</summary>
    internal static (int X, int Y) Point(IMap map, TeleporterPoint point) =>
        ((int)map.Position.X + point.X * 100, (int)map.Position.Y + point.Y * 100);

    /// <summary>
    /// What only the world can say, checked once it is loaded, so the start stops and not the first player: the map exists, the arrival is inside it
    /// and, on a map of this process, on ground that can be walked (a map of another process says nothing of its ground here).
    /// </summary>
    internal void Validate(IWorld loaded)
    {
        foreach (var teleporter in _byNpc.Values)
        {
            foreach (var destination in teleporter.Destinations)
            {
                foreach (var point in destination.Points)
                {
                    if (onlyCopied?.IsOnlyCopied(point.Map) == true)
                    {
                        logger.LogWarning("teleporters/{Teleporter}: {Destination} leads to {Map}, which only exists to be copied: it is left out", teleporter.Id, destination.Id, point.Map);
                        destination.Closed = true;
                        continue;
                    }

                    var map = loaded.GetMapByName(point.Map) ??
                              throw new FatalLoadException($"teleporters/{teleporter.Id}: the map {point.Map} of {destination.Id} is not a map of the world");
                    var (x, y) = Point(map, point);
                    if (!map.IsPositionInside(x, y))
                        throw new FatalLoadException($"teleporters/{teleporter.Id}: the arrival of {destination.Id} is outside the map {map.Name}");
                    if (map is Map local && local.IsAttr(new Coordinates((uint)x, (uint)y), EMapAttributes.BLOCK | EMapAttributes.OBJECT))
                        throw new FatalLoadException($"teleporters/{teleporter.Id}: the arrival of {destination.Id} is on ground that cannot be walked");
                }
            }
        }
    }
}

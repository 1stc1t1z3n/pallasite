using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.World;
using Pallasite.Game.World;

namespace Pallasite.Game.PartyFinding;

/// <summary>The kind of a target. A new category is a new kind (docs/design/party-finder.md, section 6): a dungeon joins the catalogue with its file</summary>
internal enum TargetKind : byte
{
    Dungeon = 1,
    Boss = 2,
}

/// <summary>
/// What a party may look for. A boss has no level range and 1 to 8 players: it is shown and never a filter. A dungeon filters by
/// <paramref name="MinLevel"/> to <paramref name="MaxLevel"/> (0 to 0: none) and by <paramref name="MaxPlayers"/>.
/// </summary>
internal sealed record FinderTarget(ushort Number, TargetKind Kind, string Id, string Map, uint Monster, string Name, byte Level, byte MinLevel,
    byte MaxLevel, byte MinPlayers, byte MaxPlayers, int RespawnMin, int RespawnMax)
{
    /// <summary>How many a party for this target takes: never more than a party does</summary>
    public int Room => Math.Min(Pallasite.API.Game.Party.PartyData.MaxMembers, (int)MaxPlayers);

    /// <summary>A dungeon filters by its own level range, a boss by nothing</summary>
    public bool Allows(byte level) => Kind != TargetKind.Dungeon || MaxLevel == 0 || level >= MinLevel && level <= MaxLevel;
}

internal static class FinderCatalogue
{
    /// <summary>The window's field for the name of a map has 32 characters: a longer name has no bosses in the catalogue</summary>
    public const int MaxMapName = 32;

    /// <summary>
    /// The bosses of the maps: each monster of rank boss or king (no metins) that a spawn file puts on a map, alone or in a group (opened by the
    /// group tables). On two maps, two entries; a boss no map has, none. In the order of the map, then of the monster.
    /// </summary>
    public static IReadOnlyList<FinderTarget> Bosses(IEnumerable<(string Map, IReadOnlyList<SpawnPoint> Spawns)> maps, Func<uint, SpawnGroup?> group,
        Func<uint, SpawnGroupCollection?> collection, Func<uint, MonsterData?> monster, Action<string>? warn = null)
    {
        ArgumentNullException.ThrowIfNull(maps);
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(collection);
        ArgumentNullException.ThrowIfNull(monster);
        var found = new List<(string Map, MonsterData Monster, int Min, int Max)>();
        foreach (var (map, spawns) in maps.OrderBy(m => m.Map, StringComparer.Ordinal))
        {
            if (map.Length > MaxMapName)
            {
                warn?.Invoke($"The name of the map {map} has more than {MaxMapName} characters: it has no bosses in the party finder");
                continue;
            }

            var here = new Dictionary<uint, (int Min, int Max)>();
            foreach (var spawn in spawns)
            foreach (var id in Spawned(spawn, group, collection))
            {
                if (monster(id) is not { Type: EEntityType.MONSTER } m || (EMonsterLevel)m.Rank < EMonsterLevel.BOSS) continue;
                here[id] = here.TryGetValue(id, out var times) ? (Math.Min(times.Min, spawn.RespawnTime), Math.Max(times.Max, spawn.RespawnTime)) : (spawn.RespawnTime, spawn.RespawnTime);
            }

            foreach (var (id, (min, max)) in here.OrderBy(h => h.Key)) found.Add((map, monster(id)!, min, max));
        }

        var targets = new List<FinderTarget>(found.Count);
        foreach (var (map, m, min, max) in found.Take(ushort.MaxValue + 1))
            targets.Add(new FinderTarget((ushort)targets.Count, TargetKind.Boss, map, map, m.Id, m.TranslatedName, m.Level, 0, 0, 1, Pallasite.API.Game.Party.PartyData.MaxMembers, min, max));
        return targets;
    }

    /// <summary>What a spawn point can put in the map, as the map does: a group is its leader and its members, a collection any of its groups</summary>
    private static IEnumerable<uint> Spawned(SpawnPoint spawn, Func<uint, SpawnGroup?> group, Func<uint, SpawnGroupCollection?> collection)
    {
        IEnumerable<uint> Members(uint id) => group(id) is { } g ? [g.Leader, .. g.Members.Select(m => m.Id)] : [];
        return spawn.Type switch
        {
            ESpawnPointType.MONSTER => [spawn.Monster],
            ESpawnPointType.GROUP => Members(spawn.Monster),
            ESpawnPointType.GROUP_COLLECTION when collection(spawn.Monster) is { } c => c.Groups.SelectMany(g => Members(g.Id)),
            _ => [],
        };
    }
}

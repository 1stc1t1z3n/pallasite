using Pallasite.API.Game.World;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Services;

namespace Pallasite.Game.PartyFinding;

/// <summary>The drops of a dungeon as a target (docs/design/social/party-finder.md, section 5): its prize, then what the monsters of its file leave</summary>
internal static class FinderDungeonDrops
{
    /// <summary>
    /// The prize items first (each one in <c>oneIn</c>, no level changes it), then the rows of every monster of the file: <c>spawn</c>, the waves that leave
    /// what they carry, and the calls of the thresholds, a group opened to its leader and members, without those in <c>noDrops</c>. Each monster once.
    /// </summary>
    public static IEnumerable<DropRow> Rows(DungeonFile file, Func<uint, SpawnGroup?> group, Func<uint, IEnumerable<DropRow>> monster)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(monster);
        if (file.Prize is { } prize)
        {
            foreach (var item in prize.ItemList) yield return new DropRow(null, null, item.Item, (uint)item.Count, 100.0 / item.OneIn, "each");
        }

        foreach (var id in Monsters(file, group))
        {
            foreach (var row in monster(id)) yield return row;
        }
    }

    /// <summary>The monsters that can leave something, each once, in the order the file puts them</summary>
    internal static IEnumerable<uint> Monsters(DungeonFile file, Func<uint, SpawnGroup?> group)
    {
        var seen = new HashSet<uint>(file.NoDrops ?? []);
        IEnumerable<uint> Open(uint monster, uint groupId) =>
            groupId == 0 ? [monster] : group(groupId) is { } g ? [g.Leader, .. g.Members.Select(m => m.Id)] : [];
        var all = new List<uint>();
        foreach (var phase in file.PhaseList)
        {
            foreach (var s in phase.AtStart()) all.AddRange(s.Group == 0 ? s.Kinds : Open(0, s.Group));
            if (phase.Waves is { Drops: true } waves)
            {
                foreach (var s in waves.Spawn ?? []) all.AddRange(Open(s.Monster, s.Group));
            }

            foreach (var t in phase.Thresholds ?? []) all.AddRange(Open(t.Monster, t.Group));
        }

        foreach (var id in all)
        {
            if (seen.Add(id)) yield return id;
        }
    }
}

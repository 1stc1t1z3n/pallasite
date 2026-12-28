using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.World;

/// <summary>The marks of the big map (GC 0x73): the single NPCs and portals of the spawn files that stand</summary>
public partial class Map
{
    // the most that the u16 size of the packet holds
    private const int MostMarks = (ushort.MaxValue - 5) / 34;

    private NpcPositionList?[]? _marks; // one for each language

    /// <summary>What is sent to who enters; null: a map without marks, or a copy</summary>
    internal NpcPositionList? Marks(Language language) => _marks?[(int)language];

    /// <summary>Once, after the first tick: what the spawn files put here is on the map and the portals are open</summary>
    private void BuildMarks()
    {
        var stands = _spawnPoints.Where(p => p.Type == ESpawnPointType.MONSTER)
            .SelectMany(p => p.Line ?? (p.CurrentGroup is { } one ? [one] : []))
            .SelectMany(g => g.Monsters).ToList();

        _marks = [.. Enumerable.Range(0, Languages.Count).Select(i => (Language)i).Select(language =>
        {
            var entries = stands.Select(m => Mark(m, language)).OfType<NpcPosition>().Take(MostMarks).ToArray();
            return entries.Length == 0 ? null : new NpcPositionList { Entries = entries };
        })];
    }

    private NpcPosition? Mark(MonsterEntity entity, Language language)
    {
        var name = "";
        if (entity.Proto.Type == EEntityType.NPC)
        {
            name = entity.Proto.TranslatedName; // never the data's internal name
        }
        else if (_portals.Find(p => p.Stands == entity) is { } portal) // a closed one leads nowhere and has no mark
        {
            var to = portal.Door ?? World.GetMapAt((uint)portal.X, (uint)portal.Y)?.Name ?? "";
            name = Texts.Places.Of(to).Format(language);
        }

        return name.Length == 0 ? null : new NpcPosition
        {
            Type = (byte)entity.Proto.Type,
            Name = name.Length > 24 ? name[..24] : name,
            X = entity.PositionX - (int)Position.X,
            Y = entity.PositionY - (int)Position.Y,
        };
    }
}

using System.Collections.Immutable;
using Pallasite.API.Game.Types.Monsters;

namespace Pallasite.Game.World;

public class SpawnPoint
{
    /// <summary>It is empty because no free ground was found for its leader or monster (counted by <c>SpawnPointsWithoutGround</c>)</summary>
    internal bool NoGround { get; set; }

    /// <summary>On the clock of the server: not before this is the empty point logged again (once an hour)</summary>
    internal TimeSpan NextNoGroundLog { get; set; }

    public ESpawnPointType Type { get; set; }
    public bool IsAggressive { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int RangeX { get; set; }
    public int RangeY { get; set; }
    public ESpawnPointDirection Direction { get; set; }
    public int RespawnTime { get; set; }
    public ImmutableArray<int> Groups { get; } = [];
    public uint Monster { get; set; }
    public MonsterGroup? CurrentGroup { get; set; }

    /// <summary>The groups of a place whose <see cref="MaxAmount"/> is above 1, one for each (null: the place has one, <see cref="CurrentGroup"/>)</summary>
    internal MonsterGroup[]? Line { get; set; }

    /// <summary>The classic respawn: groups of this place that lost their leader and still have monsters (null: none)</summary>
    internal List<MonsterGroup>? Leaderless { get; set; }
    /// <summary>The same line of a regen file for a copy of the map: nothing stands on it yet</summary>
    internal SpawnPoint Fresh()
    {
        var point = (SpawnPoint)MemberwiseClone();
        (point.CurrentGroup, point.Line, point.Leaderless, point.NoGround, point.NextNoGroundLog) = (null, null, null, false, default);
        return point;
    }

    public short Chance { get; set; }

    /// <summary>The count of the spawn line: how many of it (a monster, a group, a group of a collection) are alive at the same time</summary>
    public short MaxAmount { get; set; } = 1;

    /// <summary>The highest count a line of a file keeps; a higher one is cut to it at the load</summary>
    public const short MostAtOnce = 100;
}
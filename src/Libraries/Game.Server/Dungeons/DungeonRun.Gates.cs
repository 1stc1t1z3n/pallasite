using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// Gates (docs/design/dungeons/catacomb-pieces.md, M2): while the monster of a line with <c>closes</c> lives, no step of a player crosses that line. The
/// ground of the map is open there, so the server holds the gate itself: every way a player is moved asks <see cref="Closed"/>
/// </summary>
internal sealed partial class DungeonRun
{
    private readonly List<(MonsterEntity Monster, (int X, int Y) A, (int X, int Y) B)> _gates = [];

    private void PutGate(MonsterEntity monster, PhaseSpawn line)
    {
        if (line.Closes is [var a, var b]) _gates.Add((monster, DungeonManager.Corner(Copy, a.X, a.Y), DungeonManager.Corner(Copy, b.X, b.Y)));
    }

    public bool Closed(int fromX, int fromY, int toX, int toY)
    {
        foreach (var (monster, a, b) in _gates)
        {
            if (_alive.Contains(monster) && Crosses((fromX, fromY), (toX, toY), a, b)) return true;
        }

        return false;
    }

    /// <summary>
    /// The step from <paramref name="from"/> to <paramref name="to"/> goes from one side of the gate to the other through it, its two ends too. A point
    /// on the line itself belongs to one of the sides, so standing on it is no way through
    /// </summary>
    internal static bool Crosses((int X, int Y) from, (int X, int Y) to, (int X, int Y) a, (int X, int Y) b) =>
        Side(a, b, from) > 0 != Side(a, b, to) > 0 && Math.Sign(Side(from, to, a)) * Math.Sign(Side(from, to, b)) <= 0;

    private static long Side((int X, int Y) a, (int X, int Y) b, (int X, int Y) p) => (long)(b.X - a.X) * (p.Y - a.Y) - (long)(b.Y - a.Y) * (p.X - a.X);
}

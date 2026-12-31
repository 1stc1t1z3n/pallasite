using Pallasite.API.Game.Types;

namespace Pallasite.Game.KingdomWar;

/// <summary>The points of the kingdom war (docs/design/combat/kingdom-war.md)</summary>
public static class KingdomWarScore
{
    /// <summary>What a victim of <paramref name="level"/> counts: the table's number, and at least 1 whatever it says</summary>
    public static int Of(KingdomWarPoints table, int level)
    {
        ArgumentNullException.ThrowIfNull(table);
        return Math.Max(1, level >= 50 ? table.From50 : level >= 40 ? table.From40 : level >= 30 ? table.From30 : 0);
    }

    /// <summary>
    /// Whether <paramref name="a"/> is behind <paramref name="b"/> at the end of a round: fewer points; between equal points, the one that
    /// reached them later; then the one with fewer fighters present, then the later in the order of the kingdoms
    /// </summary>
    public static bool Behind((EEmpire Kingdom, int Points, long ReachedAt, int Standing) a, (EEmpire Kingdom, int Points, long ReachedAt, int Standing) b) =>
        a.Points != b.Points ? a.Points < b.Points
        : a.ReachedAt != b.ReachedAt ? a.ReachedAt > b.ReachedAt
        : a.Standing != b.Standing ? a.Standing < b.Standing
        : Order(a.Kingdom) > Order(b.Kingdom);

    private static int Order(EEmpire kingdom) => kingdom == EEmpire.SHINSOO ? 0 : kingdom == EEmpire.CHUNJO ? 1 : 2;
}

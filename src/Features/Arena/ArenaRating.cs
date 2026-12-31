namespace Pallasite.Features.Arena;

/// <summary>The points of a match (docs/design/combat/arenas.md, section 5): the formula of chess, at most <see cref="K"/> a match. Pure, so a table tests it</summary>
internal static class ArenaRating
{
    public const int K = 32;
    public const int Start = 1000;

    /// <summary>The share of a match that <paramref name="own"/> is expected to win against <paramref name="other"/>, 0 to 1</summary>
    public static double Expected(int own, int other) => 1.0 / (1.0 + Math.Pow(10, (other - own) / 400.0));

    /// <summary>
    /// What the first side gains (and the other loses, to the same number). <paramref name="score"/> is 1 for a win, 0.5 for a draw. Rounded to
    /// the nearest, and <paramref name="share"/> (1, 0.5 or 0) is the part of it that counts (the same opponent again on one day)
    /// </summary>
    public static int Change(int own, int other, double score, double share = 1)
        => (int)Math.Round(K * (score - Expected(own, other)) * share, MidpointRounding.AwayFromZero);

    /// <summary>The part of the points that counts for the n-th time that the same two meet in one day (0: the first)</summary>
    public static double Share(int earlier) => earlier switch { 0 => 1, 1 => 0.5, _ => 0 };
}

/// <summary>A rank (from the configuration, names in both languages) and the lowest points that have it</summary>
public sealed class ArenaRank
{
    public int From { get; set; }
    public string Pt { get; set; } = "";
    public string En { get; set; } = "";
}

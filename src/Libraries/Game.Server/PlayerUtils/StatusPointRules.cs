namespace Pallasite.Game;

/// <summary>The status points a level gives: 3 per level and one for every quarter of the level's experience, up to a level (BAL-04)</summary>
internal static class StatusPointRules
{
    /// <summary>The last level whose experience gives points; at 91 and above there is nothing new</summary>
    public const int LastLevel = 90;

    /// <summary>
    /// What a character of this level, with this many quarters of the level's experience filled, has been given in all.
    /// Above <see cref="LastLevel"/> it stays at what the last level ends with (3 quarters filled), whatever the level.
    /// </summary>
    public static uint Total(int level, int quarters)
    {
        if (level > LastLevel) return (uint)((LastLevel - 1) * 3 + 3);
        return (uint)((Math.Max(level, 1) - 1) * 3 + Math.Clamp(quarters, 0, 3));
    }
}

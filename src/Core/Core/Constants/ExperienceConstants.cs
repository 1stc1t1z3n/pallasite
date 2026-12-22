namespace Pallasite.Core.Constants;

/// <summary>
/// The experience of a kill in percent of the monster's, by the level of the monster against the killer's. Two tables, one
/// for the bosses and one for the rest (BAL-04). Both are the same today, the values this server always had: the normal
/// table of the original is not in yet, so the pace of the launch rates does not move by accident.
/// </summary>
public static class ExperienceConstants
{
    /// <summary>The most levels of difference the tables tell apart: beyond it the end value counts</summary>
    public const int MaxDifference = 15;

    // One value per level difference of the monster against the player, from -15 or less to +15 or more (31 values), in percent
    private static readonly int[] Normal =
    [
        1, 3, 5, 7, 15, 30, 60, 90, 91, 92, 93, 94, 95, 97, 99,
        100,
        105, 110, 115, 120, 125, 130, 135, 140, 145, 150, 155, 160, 165, 170, 180,
    ];

    private static readonly int[] Boss =
    [
        1, 3, 5, 7, 15, 30, 60, 90, 91, 92, 93, 94, 95, 97, 99,
        100,
        105, 110, 115, 120, 125, 130, 135, 140, 145, 150, 155, 160, 165, 170, 180,
    ];

    /// <summary>The percentage (100 = all) of a kill's experience for a monster of this level and a killer of that one</summary>
    public static int GetPercent(uint playerLevel, uint monsterLevel, bool boss)
    {
        var diff = Math.Clamp((long)monsterLevel - playerLevel, -MaxDifference, MaxDifference);
        return (boss ? Boss : Normal)[diff + MaxDifference];
    }

    /// <summary>As <see cref="GetPercent"/>, as a fraction, for a normal monster</summary>
    public static float GetExperiencePercentageByLevelDifference(uint playerLevel, uint entityLevel) =>
        GetPercent(playerLevel, entityLevel, boss: false) / 100f;
}

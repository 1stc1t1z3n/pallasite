namespace Pallasite.Core.Constants;

/// <summary>
/// The experience of a kill in percent of the monster's, by the level of the monster against the killer's (BAL-04): one table
/// for every monster, bosses included, and the same one the item drops use by level difference (<c>DeltaChances.OriginalNormal</c>
/// is this table). It is the table the approved leveling pace was studied with.
/// </summary>
public static class ExperienceConstants
{
    /// <summary>The most levels of difference the table tells apart: beyond it the end value counts</summary>
    public const int MaxDifference = 15;

    /// <summary>Percent by level difference of the monster against the player, from -15 or less to +15 or more (31 values)</summary>
    public static readonly IReadOnlyList<uint> Table =
    [
        1, 5, 10, 20, 30, 50, 70, 80, 85, 90, 92, 94, 96, 98, 100, // -15 .. -1
        100, // 0
        105, 110, 115, 120, 125, 130, 135, 140, 145, 150, 155, 160, 165, 170, 180, // +1 .. +15
    ];

    /// <summary>The percentage (100 = all) of a kill's experience for a monster of this level and a killer of that one</summary>
    public static int GetPercent(uint playerLevel, uint monsterLevel)
    {
        var diff = Math.Clamp((long)monsterLevel - playerLevel, -MaxDifference, MaxDifference);
        return (int)Table[(int)diff + MaxDifference];
    }

    /// <summary>As <see cref="GetPercent"/>, as a fraction</summary>
    public static float GetExperiencePercentageByLevelDifference(uint playerLevel, uint entityLevel) =>
        GetPercent(playerLevel, entityLevel) / 100f;
}

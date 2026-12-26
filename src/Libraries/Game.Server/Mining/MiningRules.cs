namespace Pallasite.Game.Mining;

/// <summary>What happens to a pickaxe whose upgrade fails</summary>
internal enum FailedUpgrade
{
    /// <summary>It loses a tenth of its points and stays (today's public rule, our default)</summary>
    TakeTenPercent,

    /// <summary>It goes one grade down with no points (the classic rule)</summary>
    OneGradeDown,
}

/// <summary>The numbers and the draws of mining (docs/design/mining.md): pure, so a table can test them</summary>
internal static class MiningRules
{
    /// <summary>How much each pickaxe, +0 to +9, adds to the chance of ore, in percent</summary>
    internal static readonly int[] AddsPercent = [3, 5, 8, 11, 15, 20, 26, 32, 40, 50];

    /// <summary>The points a pickaxe needs to be full, +0 to +8 (the +9 has none to reach)</summary>
    internal static readonly long[] PointsToFull = [6_000, 12_000, 24_000, 48_000, 96_000, 192_000, 384_000, 768_000, 1_536_000];

    /// <summary>The chance of the upgrade of a full pickaxe, +0 to +8, in percent</summary>
    internal static readonly int[] UpgradeChance = [100, 88, 77, 66, 55, 44, 33, 33, 33];

    internal const int BaseChance = 20, MinStrokes = 5, MaxStrokes = 15, SkillMaxLevel = 40;

    /// <summary>The seconds of one stroke of the dig</summary>
    internal const double StrokeSeconds = 2;

    /// <summary>The upper edges of the bands of pieces (10 each), in percent: 20, 30, 20, 15, 5, 4, 3, 2, 1</summary>
    private static readonly int[] AmountBands = [20, 50, 70, 85, 90, 94, 97, 99, 100];

    /// <summary>The skill gives 1 % for each 4 levels or part of it (1 to 4: 1, 37 to 39: 10), 11 % at level 40</summary>
    internal static int SkillPercent(int level) => level <= 0 ? 0 : level >= SkillMaxLevel ? 11 : (level + 3) / 4;

    /// <summary>The chance of ore of one dig, in percent: 20 + the pickaxe + the skill (the best is 81)</summary>
    internal static int DigChance(int grade, int skillLevel) => BaseChance + AddsPercent[Math.Clamp(grade, 0, 9)] + SkillPercent(skillLevel);

    /// <summary>The pieces of a stack: <paramref name="band"/> is a roll from 1 to 100 (which band), <paramref name="within"/> a roll from 1 to 10</summary>
    internal static int OreAmount(int band, int within)
    {
        for (var i = 0; i < AmountBands.Length; i++)
        {
            if (band <= AmountBands[i]) return i * 10 + Math.Clamp(within, 1, 10);
        }

        return 90;
    }

    /// <summary>The strokes of a dig: 5 to 15 for a roll of the same range</summary>
    internal static int Strokes(int roll) => Math.Clamp(roll, MinStrokes, MaxStrokes);

    /// <summary>What an upgrade of a full pickaxe does: the grade after it, and the points it keeps</summary>
    internal static (bool Succeeded, int Grade, long Points) Upgrade(int grade, long points, int roll, FailedUpgrade onFailure)
    {
        if (grade is < 0 or > 8) return (false, grade, points);
        if (roll <= UpgradeChance[grade]) return (true, grade + 1, 0);
        return onFailure == FailedUpgrade.OneGradeDown
            ? (false, Math.Max(0, grade - 1), 0)
            : (false, grade, points - points / 10);
    }

    /// <summary>Smelting: 60 % at the smelter of the ore, 30 % at another</summary>
    internal static int SmeltChance(bool smelterOfThisOre) => smelterOfThisOre ? 60 : 30;

    internal const int OrePerSmelt = 100;
}

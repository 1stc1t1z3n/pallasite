#pragma warning disable CA5394 // fishing draws are game draws from a seed, not secrets
namespace Pallasite.Game.Fishing;

/// <summary>
/// The numbers of fishing that are the same on every server (docs/design/items/fishing.md): the chance of a pull by its moment, the chance by the strength,
/// and the rods. Pure: every draw comes in as a number, so a test with a fixed clock and fixed draws is exact.
/// </summary>
internal static class FishingRules
{
    /// <summary>The time from the bite to the pull is counted in steps of this many milliseconds, rounded</summary>
    public const int StepMilliseconds = 200;

    /// <summary>
    /// The chance of the time roll by the steps away from the best moment: 80, 50, 30, 25, then sinking to 20 at 5 steps (1 s) and to 0 a
    /// little over 2 s away. The public page gives the first four and the two ends; the steps between are a straight fall, our choice.
    /// </summary>
    private static readonly int[] Falloff = [80, 50, 30, 25, 22, 20, 16, 12, 8, 4];

    /// <summary>The step of the best moment of a timing (3 s is step 15)</summary>
    public static int BestStep(Timing timing) => timing switch
    {
        Timing.Slow => 25,
        Timing.Quick => 5,
        _ => 15,
    };

    /// <summary>
    /// The percent chance of the time roll for a pull <paramref name="sinceBite"/> after the bite. <paramref name="shiftSteps"/> moves the best moment
    /// (the draw of the cast, see <see cref="FishingOptions.BestMomentJitterSteps"/>).
    /// </summary>
    public static int TimeChance(Timing timing, TimeSpan sinceBite, int shiftSteps = 0)
    {
        if (timing == Timing.Always) return 100;
        var steps = (int)Math.Round(sinceBite.TotalMilliseconds / StepMilliseconds, MidpointRounding.AwayFromZero);
        var away = Math.Abs(steps - (BestStep(timing) + shiftSteps));
        var normal = away < Falloff.Length ? Falloff[away] : 0;
        return timing == Timing.Easy ? Math.Min(100, normal + 20) : normal;
    }

    /// <summary>The percent chance of the strength roll: (rod + bait) / difficulty, at most 100</summary>
    public static int StrengthChance(int strength, int difficulty) =>
        difficulty <= 0 ? 0 : (int)Math.Min(100, Math.Max(0, strength) * 100L / difficulty);

    /// <summary>The strength of rod <paramref name="number"/> (1 to 20): 10 each</summary>
    public static int RodStrength(int number) => 10 * number;

    /// <summary>One catch tried in this many gives the rod a training point: 5, 10, 20, 40, 60, then 10 more for each rod</summary>
    public static int TrainOneIn(int number) => number switch { 1 => 5, 2 => 10, 3 => 20, 4 => 40, 5 => 60, _ => 60 + 10 * (number - 5) };

    /// <summary>The points that fill rod <paramref name="number"/>: 10, 20, 40, 80, 120, then 20 more for each rod</summary>
    public static int PointsNeeded(int number) => number switch { 1 => 10, 2 => 20, 3 => 40, 4 => 80, _ => 120 + 20 * (number - 5) };

    /// <summary>The percent chance that the Fisherman makes rod <paramref name="number"/> the next one: 100, 88, 77, 66, 55, 44, then 33</summary>
    public static int UpgradeChance(int number) => number switch { 1 => 100, 2 => 88, 3 => 77, 4 => 66, 5 => 55, 6 => 44, _ => 33 };

    /// <summary>The rod a failed upgrade leaves: the one below; rods 1 and 2 become rod 1</summary>
    public static int FailedUpgradeRod(int number) => Math.Max(1, number - 1);

    /// <summary>The place the draw falls on: a fish of the list by weight, null for the weight of nothing; <paramref name="roll"/> is 0 up to the total weight</summary>
    public static PlaceFish? Pick(FishingPlace place, int roll, bool book = false)
    {
        if (roll < place.Nothing) return null;
        roll -= place.Nothing;
        foreach (var fish in place.ListFor(book))
        {
            if (roll < fish.Weight) return fish;
            roll -= fish.Weight;
        }

        return null;
    }

    /// <summary>The weight of the whole list, nothing included</summary>
    public static int TotalWeight(FishingPlace place, bool book = false) => place.Nothing + place.ListFor(book).Sum(f => f.Weight);

    /// <summary>The length of a live fish: 99 in 100 between its usual smallest and largest (five numbers averaged), 1 in 100 above the largest, up to the record</summary>
    public static int DrawLength(FishLength length, Random random)
    {
        if (random.Next(100) == 0 && length.Record > length.Max) return random.Next(length.Max + 1, length.Record + 1);
        var sum = 0;
        for (var i = 0; i < 5; i++) sum += random.Next(length.Min, length.Max + 1);
        return sum / 5;
    }
}

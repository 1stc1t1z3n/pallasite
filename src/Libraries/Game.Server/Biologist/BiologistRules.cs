namespace Pallasite.Game.Biologist;

/// <summary>The numbers and flags of the Biologist (docs/design/biologist.md), with no state: tested by case tables</summary>
internal static class BiologistRules
{
    /// <summary>The quest's flag: the number of the step that is open (from 1); the steps before it are done</summary>
    public const string StepFlag = "step";

    /// <summary>Pieces accepted in the open step</summary>
    public const string GotFlag = "got";

    /// <summary>The time (seconds since <see cref="Epoch"/>) from which the next piece is taken; 0: now</summary>
    public const string WaitFlag = "wait";

    /// <summary>1: the pieces are all in, the second part (the stone) is next</summary>
    public const string PartFlag = "part";

    /// <summary>1: an elixir was given and counts for the next piece</summary>
    public const string BoostFlag = "boost";

    /// <summary>The quest's state names: none, <see cref="Open"/> (a step is open), <see cref="Done"/> (all of them are)</summary>
    public const string Open = "open", Done = "done";

    public static readonly DateTimeOffset Epoch = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static int Seconds(DateTimeOffset now) => (int)(now - Epoch).TotalSeconds;

    /// <summary>The flag that keeps the option picked in step <paramref name="step"/> (from 1)</summary>
    public static string ChoiceFlag(int step) => "c" + step;

    /// <summary>A piece is accepted when the roll (1 to 100) is not above the chance</summary>
    public static bool Accepted(int roll, int percent) => roll <= percent;

    public static int Percent(BiologistFile file, bool elixir) => elixir ? file.AcceptedWithElixirPercent : file.AcceptedPercent;

    public static int WaitSeconds(BiologistFile file, BiologistStep step) => (int)Math.Round(file.WaitOf(step) * 3600);

    /// <summary>How many steps are done, from the state name and the open step</summary>
    public static int DoneSteps(string state, int openStep, int total) => state switch
    {
        Done => total,
        Open => Math.Clamp(openStep - 1, 0, total),
        _ => 0,
    };

    /// <summary>The lasting bonuses of the done steps: a step's own, or the option picked (a missing pick, or one the file no longer has, gives nothing)</summary>
    public static IEnumerable<BonusDef> Bonuses(BiologistFile file, string state, Func<string, int> flag)
    {
        var done = DoneSteps(state, flag(StepFlag), file.Steps.Count);
        for (var i = 0; i < done; i++)
        {
            var step = file.Steps[i];
            foreach (var bonus in step.Bonus) yield return bonus;
            if (step.Choices.Count == 0) continue;
            var pick = flag(ChoiceFlag(i + 1));
            if (pick >= 1 && pick <= step.Choices.Count)
            {
                foreach (var bonus in step.Choices[pick - 1].Bonuses) yield return bonus;
            }
        }
    }

    /// <summary>Hours and minutes (rounded up) of <paramref name="seconds"/> that are left, for the texts</summary>
    public static (int Hours, int Minutes) Left(int seconds)
    {
        var minutes = Math.Max(1, (seconds + 59) / 60);
        return (minutes / 60, minutes % 60);
    }
}

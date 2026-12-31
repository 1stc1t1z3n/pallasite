namespace Pallasite.Game.Mining;

/// <summary>
/// Mining (docs/design/items/mining.md): <c>Game:Mining</c>. The pickaxes, the NPCs, the ores and the veins are in the operator's file <c>mining.json</c>;
/// with no file there is nothing to dig
/// </summary>
public class MiningOptions
{
    /// <summary>False: a click on a vein is read and answered with a line, nothing else</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>The level from which one digs (30 on the public page)</summary>
    public int MinLevel { get; set; } = 30;

    /// <summary>How near the vein the player must stand, at the start and at the end of a dig, in game units (100 to the metre)</summary>
    public int ReachUnits { get; set; } = 500;

    /// <summary><c>TakeTenPercent</c> (default): a failed upgrade takes 10 % of the points and the pickaxe stays; <c>OneGradeDown</c>: the classic rule, one grade down with no points</summary>
    public string FailedUpgrade { get; set; } = "TakeTenPercent";

    /// <summary>The least seconds between two clicks on veins of the same player</summary>
    public double MinSecondsBetweenClicks { get; set; } = 1;

    /// <summary>The seconds of one stroke of a dig (2 on the public page: the client plays the stroke in that time). Shorter is for tests</summary>
    public double StrokeSeconds { get; set; } = MiningRules.StrokeSeconds;

    /// <summary>The seed of the draws; 0 is a secure draw. A test sets it</summary>
    public int Seed { get; set; }

    internal FailedUpgrade OnFailedUpgrade =>
        Enum.TryParse<FailedUpgrade>(FailedUpgrade, ignoreCase: true, out var rule) && Enum.IsDefined(rule) ? rule : Mining.FailedUpgrade.TakeTenPercent;

    /// <summary>What is wrong, in words, or null</summary>
    internal string? Problem()
    {
        if (StrokeSeconds is < 0.05 or > 10 || MinLevel is < 1 or > 250 || ReachUnits is < 100 or > 5000 || MinSecondsBetweenClicks < 0)
            return "Game:Mining: StrokeSeconds goes from 0.05 to 10, MinLevel from 1 to 250, ReachUnits from 100 to 5000 and MinSecondsBetweenClicks is not negative";
        if (!Enum.TryParse<FailedUpgrade>(FailedUpgrade, ignoreCase: true, out var rule) || !Enum.IsDefined(rule) || char.IsDigit(FailedUpgrade[0]))
            return "Game:Mining:FailedUpgrade is TakeTenPercent or OneGradeDown";
        return null;
    }
}

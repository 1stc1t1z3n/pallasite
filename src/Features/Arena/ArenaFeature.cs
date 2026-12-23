using Pallasite.API.Features;

namespace Pallasite.Features.Arena;

/// <summary>
/// The queue of the arena (docs/design/arenas.md, sections 2 and 4): one queue for one against one and two against two, from level 50, with
/// the fighters' own equipment, at the hours of <c>Features:arena:Windows</c>. It makes the matches through the core (<see cref="IArenaMatches"/>) and
/// only asks, it does not know the fight. Off until it is enabled.
/// </summary>
public sealed class ArenaFeature : IFeature
{
    public static string Id => "arena";

    public static void Configure(IFeatureBuilder feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        feature.AddOptions<ArenaOptions>()
            .Validate(o => o.MinLevel is >= 1 and <= 120 && o.UpperFrom > o.MinLevel, $"Features:{Id}: UpperFrom has to be above MinLevel")
            .Validate(o => o.AnswerSeconds is >= 5 and <= 120, $"Features:{Id}:AnswerSeconds goes from 5 to 120")
            .Validate(o => o.RefuseMinutes is >= 0 and <= 60, $"Features:{Id}:RefuseMinutes goes from 0 to 60")
            .Validate(o => o.OtherRankingAfterSeconds is >= 10 and <= 3600, $"Features:{Id}:OtherRankingAfterSeconds goes from 10 to 3600")
            .Validate(o => o.MaxMatches is >= 1 and <= 100, $"Features:{Id}:MaxMatches goes from 1 to 100")
            .Validate(o => o.BusySeconds is >= 5 and <= 600, $"Features:{Id}:BusySeconds goes from 5 to 600")
            .Validate(o => o.RoundSeconds is >= 10 and <= 600 && o.PairRoundSeconds is >= 10 and <= 600, $"Features:{Id}: the seconds of a round go from 10 to 600")
            .Validate(o => o.Windows.All(w => w.End > w.Start), $"Features:{Id}:Windows: End has to be after Start (a window does not cross midnight: write two)")
            .Validate(o => o.Map.Length == 0 || (o.Points.TeamA.Count is >= 1 and <= 8 && o.Points.TeamB.Count is >= 1 and <= 8), $"Features:{Id}:Points: one to eight points for each team when a Map is given (a match of n a side uses the first n; a team of two needs two)")
            .Validate(o => TimeZoneInfo.TryFindSystemTimeZoneById(o.TimeZone, out _), $"Features:{Id}:TimeZone is not a time zone this machine knows");
        feature.Add<Arena>();
        feature.AddCommand<ArenaCommand>();
    }
}

public sealed class ArenaOptions
{
    public byte MinLevel { get; set; } = 50;

    /// <summary>The second ranking starts here: 50 to 74 and 75 to 99 (a pair counts by its highest level)</summary>
    public byte UpperFrom { get; set; } = 75;

    public int MaxMatches { get; set; } = 10;

    /// <summary>The map of the matches (a map of this process that the client has: small, flat, outside a safe zone). Empty: the arena is not available</summary>
    public string Map { get; set; } = "";

    /// <summary>The start points of each team, in cells from the corner of the map: one to eight for each team; a match of n a side uses the first n</summary>
    public ArenaPoints Points { get; } = new();
    public int AnswerSeconds { get; set; } = 20;
    public int RefuseMinutes { get; set; } = 2;
    public int OtherRankingAfterSeconds { get; set; } = 90;

    /// <summary>Busy (a trade, a dungeon, a war...) for this long takes a player out of the queue</summary>
    public int BusySeconds { get; set; } = 30;

    public int RoundSeconds { get; set; } = 90;
    public int PairRoundSeconds { get; set; } = 150;
    public string TimeZone { get; set; } = "Europe/Lisbon";

    /// <summary>When the arena is open. None given: every day 21:00 to 23:30, and Saturday and Sunday 14:00 to 19:00</summary>
    public IList<ArenaWindow> Windows { get; } = [];
}

public sealed class ArenaPoints
{
    public IList<ArenaPoint> TeamA { get; } = [];
    public IList<ArenaPoint> TeamB { get; } = [];
}

public sealed class ArenaPoint
{
    public int X { get; set; }
    public int Y { get; set; }
}

public sealed class ArenaWindow
{
    /// <summary>None: every day</summary>
    public IList<DayOfWeek> Days { get; } = [];

    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
}

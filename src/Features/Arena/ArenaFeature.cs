using Pallasite.API.Features;

namespace Pallasite.Features.Arena;

/// <summary>
/// The queue of the arena (docs/design/combat/arenas.md, sections 2 and 4): one queue for one against one and two against two, from level 50, with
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
            .Validate(o => TimeZoneInfo.TryFindSystemTimeZoneById(o.TimeZone, out _), $"Features:{Id}:TimeZone is not a time zone this machine knows")
            .Validate(o => o.Season.LeaveWaitMinutes is >= 0 and <= 60 && o.Season.MatchesToBeListed is >= 0 and <= 1000, $"Features:{Id}:Season: LeaveWaitMinutes goes from 0 to 60, MatchesToBeListed from 0 to 1000")
            .Validate(o => o.Season.Effective.Count is >= 1 and <= 20 && o.Season.Effective[0].From == 0 && o.Season.Effective.Zip(o.Season.Effective.Skip(1)).All(x => x.First.From < x.Second.From)
                && o.Season.Effective.All(r => r.Pt.Length > 0 && r.En.Length > 0), $"Features:{Id}:Season:Ranks: 1 to 20 ranks, the first from 0, then going up, with a name in Portuguese and in English");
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

    /// <summary>The points and the rankings. Off until the season opens</summary>
    public ArenaSeason Season { get; } = new();
}

/// <summary>The season (docs/design/combat/arenas.md, section 5). While <see cref="Open"/> is false the matches run and the record is counted (matches, wins, losses, streak and best, and the same-opponent limit); only the points and the rank are off</summary>
public sealed class ArenaSeason
{
    public bool Open { get; set; }

    /// <summary>Matches in a list before the character is shown in it and has a rank</summary>
    public int MatchesToBeListed { get; set; } = 10;

    /// <summary>Who leaves before the first round waits this long to queue again, and as much more for each time on the same evening (up to an hour)</summary>
    public int LeaveWaitMinutes { get; set; } = 5;

    /// <summary>The day of the same-opponent limit changes at this hour of the arena's time zone, as for the dungeons</summary>
    public int DayChangesAtHour { get; set; } = 6;

    /// <summary>None given: the seven of the design. Given: these only (a list of the configuration adds to a default, so there is none)</summary>
    public IList<ArenaRank> Ranks { get; } = [];

    private static readonly ArenaRank[] Default =
    [
        new() { From = 0, Pt = "Recruta", En = "Recruit" },
        new() { From = 1000, Pt = "Soldado", En = "Soldier" },
        new() { From = 1150, Pt = "Veterano", En = "Veteran" },
        new() { From = 1300, Pt = "Capitão", En = "Captain" },
        new() { From = 1450, Pt = "Campeão", En = "Champion" },
        new() { From = 1600, Pt = "Lenda", En = "Legend" }
    ];

    /// <summary>The ranks in use. Under <see cref="MatchesToBeListed"/> a character is "Por provar" / "Unproven" (rank 0); then the highest whose <see cref="ArenaRank.From"/> he has</summary>
    internal IReadOnlyList<ArenaRank> Effective => Ranks.Count == 0 ? Default : (IReadOnlyList<ArenaRank>)Ranks;

    /// <summary>The number of the rank for the client: 0 unproven, 1 for the lowest rank, up</summary>
    internal int RankOf(int points, int matches)
    {
        if (matches < MatchesToBeListed) return 0;
        var ranks = Effective;
        var n = 1;
        for (var i = 1; i < ranks.Count; i++)
        {
            if (points >= ranks[i].From) n = i + 1;
        }

        return n;
    }

    internal string RankName(int number, Pallasite.API.Language language) =>
        number == 0 ? (language == Pallasite.API.Language.Pt ? "Por provar" : "Unproven") : language == Pallasite.API.Language.Pt ? Effective[number - 1].Pt : Effective[number - 1].En;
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

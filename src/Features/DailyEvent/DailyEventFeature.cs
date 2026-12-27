using Pallasite.API.Features;

namespace Pallasite.Features.DailyEvent;

/// <summary>
/// An event by the clock: at the hours of <c>Features:daily-event:Schedule</c>, or with <c>/event start</c>, the monsters
/// drop more items, on every map or on some. Off until it is enabled, and enabled it does nothing without a schedule.
/// </summary>
public sealed class DailyEventFeature : IFeature
{
    public static string Id => "daily-event";

    public static void Configure(IFeatureBuilder feature)
    {
        ArgumentNullException.ThrowIfNull(feature);
        feature.AddOptions<DailyEventOptions>()
            .Validate<IEventPeriods>((o, periods) => o.Schedule.All(x => x.Period is null || periods.TryGet(x.Period, out _, out _)),
                $"Features:{Id}:Schedule: Period names a period that Game:Periods:Dates does not have")
            .Validate(o => o.ItemDropPercent is >= 1 and <= 500,
                $"Features:{Id}:ItemDropPercent goes from 1 to 500 (100 doubles the drops)")
            .Validate(o => o.Schedule.All(x => x.Minutes is >= 1 and <= 1440),
                $"Features:{Id}:Schedule: Minutes goes from 1 to 1440")
            .Validate(o => o.StaffMinutesPerDay is >= 0 and <= 1440,
                $"Features:{Id}:StaffMinutesPerDay goes from 0 (no /event start) to 1440")
            .Validate(o => TimeZoneInfo.TryFindSystemTimeZoneById(o.TimeZone, out _),
                $"Features:{Id}:TimeZone is not a time zone this machine knows (on Alpine they come with the package tzdata)");
        feature.Add<DailyEvent>();
        feature.AddCommand<DailyEventCommand>();
    }
}

public sealed class DailyEventOptions
{
    /// <summary>How much more every item drop is likely during the event: 100 doubles it</summary>
    public int ItemDropPercent { get; set; }

    /// <summary>The maps with the event; none: all of them</summary>
    public IList<string> Maps { get; } = [];

    /// <summary>The time zone of <see cref="Schedule"/></summary>
    public string TimeZone { get; set; } = "Europe/Lisbon";

    /// <summary>The minutes a day that <c>/event start</c> may use on each core; the calendar does not count. 0: none</summary>
    public int StaffMinutesPerDay { get; set; } = 240;

    public IList<DailyEventTime> Schedule { get; } = [];
}

public sealed class DailyEventTime
{
    /// <summary>None: every day. An event that crosses midnight belongs to the day it starts</summary>
    public IList<DayOfWeek> Days { get; } = [];

    /// <summary>"20:00"</summary>
    public TimeOnly Start { get; set; }

    public int Minutes { get; set; } = 60;

    /// <summary>A period of <c>Game:Periods:Dates</c>: the entry counts only inside it. None: always</summary>
    public string? Period { get; set; }
}

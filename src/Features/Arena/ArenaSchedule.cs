using System.Globalization;
using Pallasite.API;

namespace Pallasite.Features.Arena;

/// <summary>When the arena opens next: a day of the week (or today) and an hour</summary>
internal sealed record ArenaOpening(DayOfWeek Day, TimeOnly Time, bool Today)
{
    public string Describe(Language language) => (Today ? ArenaTexts.Today : Day switch
    {
        DayOfWeek.Monday => ArenaTexts.Monday,
        DayOfWeek.Tuesday => ArenaTexts.Tuesday,
        DayOfWeek.Wednesday => ArenaTexts.Wednesday,
        DayOfWeek.Thursday => ArenaTexts.Thursday,
        DayOfWeek.Friday => ArenaTexts.Friday,
        DayOfWeek.Saturday => ArenaTexts.Saturday,
        _ => ArenaTexts.Sunday,
    }).Format(language, Time.ToString("HH:mm", CultureInfo.InvariantCulture));
}

/// <summary>When the arena is open: the windows of the options, in the zone of the players</summary>
internal sealed class ArenaSchedule(ArenaOptions options)
{
    private static readonly ArenaWindow[] Default = Build();
    private readonly TimeZoneInfo _zone = TimeZoneInfo.FindSystemTimeZoneById(options.TimeZone);
    private IEnumerable<ArenaWindow> Windows => options.Windows.Count > 0 ? options.Windows : Default;

    private static ArenaWindow[] Build()
    {
        var evening = new ArenaWindow { Start = new TimeOnly(21, 0), End = new TimeOnly(23, 30) };
        var weekend = new ArenaWindow { Start = new TimeOnly(14, 0), End = new TimeOnly(19, 0) };
        weekend.Days.Add(DayOfWeek.Saturday);
        weekend.Days.Add(DayOfWeek.Sunday);
        return [evening, weekend];
    }

    /// <summary>
    /// The hours the window shows: a day of the week and a day of the weekend, as minutes of the day (start, end); (0, 0) when none. The first window that
    /// holds a Monday and the first that holds a Saturday and not a Monday
    /// </summary>
    public ((ushort Start, ushort End) Day, (ushort Start, ushort End) Weekend) Hours()
    {
        static (ushort, ushort) Of(ArenaWindow? w) => w is null ? ((ushort)0, (ushort)0) : ((ushort)(w.Start.Hour * 60 + w.Start.Minute), (ushort)(w.End.Hour * 60 + w.End.Minute));
        var all = Windows.ToList();
        return (Of(all.FirstOrDefault(w => w.Days.Count == 0 || w.Days.Contains(DayOfWeek.Monday))),
            Of(all.FirstOrDefault(w => w.Days.Count > 0 && w.Days.Contains(DayOfWeek.Saturday) && !w.Days.Contains(DayOfWeek.Monday))));
    }

    public bool IsOpen(DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, _zone);
        var time = TimeOnly.FromDateTime(local.DateTime);
        return Windows.Any(w => (w.Days.Count == 0 || w.Days.Contains(local.DayOfWeek)) && time >= w.Start && time < w.End);
    }

    /// <summary>The start of the next window, in the zone of the players, or null if there is none in the next week</summary>
    public DateTimeOffset? NextOpening(DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, _zone);
        DateTimeOffset? best = null;
        for (var d = 0; d <= 7; d++)
        {
            var day = local.Date.AddDays(d);
            foreach (var w in Windows.Where(w => w.Days.Count == 0 || w.Days.Contains(day.DayOfWeek)))
            {
                var start = new DateTimeOffset(day + w.Start.ToTimeSpan(), _zone.GetUtcOffset(day + w.Start.ToTimeSpan()));
                if (start > local && (best is null || start < best)) best = start;
            }
        }

        return best;
    }

    /// <summary>A moment as the players of the zone name it, told <paramref name="now"/>: each reads it in his language</summary>
    public ArenaOpening Local(DateTimeOffset moment, DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(moment, _zone);
        return new ArenaOpening(local.DayOfWeek, TimeOnly.FromDateTime(local.DateTime), local.Date == TimeZoneInfo.ConvertTime(now, _zone).Date);
    }
}

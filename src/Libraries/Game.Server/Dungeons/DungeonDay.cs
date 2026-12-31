using System.Globalization;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// The day of the prizes of the dungeons (docs/design/dungeons/instances.md section 4): one function of the clock, the wall clock of a zone minus the hour
/// the day starts. It is compared when a win is counted and nowhere else, so 05:59 and 06:00 are two days, also on the days the clock changes
/// (the wall clock of the zone moves, and the day with it)
/// </summary>
internal static class DungeonDay
{
    /// <summary>A number that grows by one each day (days since 2020-01-01 of the zone), fit for a quest flag</summary>
    public static int Of(DateTimeOffset now, TimeZoneInfo zone, TimeOnly start)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime - start.ToTimeSpan();
        return (int)(local.Date - new DateTime(2020, 1, 1)).TotalDays;
    }

    public static bool TryParseStart(string? text, out TimeOnly start) =>
        TimeOnly.TryParseExact(text, "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out start) && text!.StartsWith(start.ToString("HH:mm", CultureInfo.InvariantCulture), StringComparison.Ordinal);
}

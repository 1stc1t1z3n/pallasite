using Pallasite.Game.Extensions;
namespace Pallasite.Game.Quest;

/// <summary>
/// The day of the quests (QM-08): it changes at <see cref="QuestOptions.DailyResetTime"/> in <see cref="QuestOptions.DailyResetZone"/>
/// (06:00 in Lisbon), as a function of the clock and nothing saved. A daily quest saves <see cref="DayOf"/> (a number) and is open again
/// when today's number is another. The zone does the summer time and a clock that is set back or forward changes the answer at once
/// </summary>
public sealed class DailyReset
{
    private readonly TimeProvider _time;
    private readonly TimeZoneInfo _zone;
    private readonly TimeSpan _at;

    public DailyReset(TimeProvider time, QuestOptions options)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(options);
        _time = time;
        _zone = TimeZoneInfo.FindSystemTimeZoneById(options.DailyResetZone);
        _at = options.ResetAt;
    }

    /// <summary>The number of the quest day <paramref name="now"/> is in: it goes up by one at each reset</summary>
    public int DayOf(DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, _zone).DateTime;
        return DateOnly.FromDateTime(local - _at).DayNumber;
    }

    public int Today => DayOf(_time.GetUtcNow());

    /// <summary>
    /// A daily thing is open again when the day it was saved on is before today, not when it differs: a clock put back over a reset must not
    /// open what was done today a second time. 0 (nothing saved) is open
    /// </summary>
    public bool IsOpen(int savedDay) => savedDay < Today;

    /// <summary>The first reset after <paramref name="now"/></summary>
    public DateTimeOffset NextReset(DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, _zone).DateTime;
        var next = (local - _at).Date.AddDays(1) + _at;
        if (_zone.IsInvalidTime(next)) next = next.AddHours(1); // a reset inside the hour that summer time skips happens when it ends
        return new DateTimeOffset(next, _zone.GetUtcOffset(next)).ToUniversalTime();
    }
}

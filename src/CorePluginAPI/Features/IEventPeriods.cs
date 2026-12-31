namespace Pallasite.API.Features;

/// <summary>The named periods of <c>Game:Periods:Dates</c> (docs/design/events/event-periods.md)</summary>
public interface IEventPeriods
{
    /// <summary>
    /// When the period of that name begins and ends (it is on from <paramref name="start"/> and no longer at
    /// <paramref name="end"/>); false when the configuration has none
    /// </summary>
    bool TryGet(string name, out DateTimeOffset start, out DateTimeOffset end);
}

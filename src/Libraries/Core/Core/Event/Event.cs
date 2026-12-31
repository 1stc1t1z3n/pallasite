namespace Pallasite.Core.Event;

public class Event
{
    public long Id { get; }
    public required Func<TimeSpan> Callback { get; init; }
    /// <summary>When it runs, in the time the <see cref="EventSystem"/> has counted</summary>
    public TimeSpan Due { get; set; }

    /// <summary>When it runs again if the callback throws; zero: never</summary>
    public TimeSpan RetryAfter { get; init; }

    public Event(long id, TimeSpan due)
    {
        Id = id;
        Due = due;
    }
}

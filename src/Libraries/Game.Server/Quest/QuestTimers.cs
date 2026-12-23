using Microsoft.Extensions.Logging;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// Timers of the quests (QM-08), run on the tick: one for a player (cancelled when he leaves the game) or one of the server. They wait in an ordered
/// queue by the moment they are due, so a tick with nothing due costs one peek, however many players there are. A timer fires once; what has to survive
/// a logout or a restart (a seal a day later) is a saved day or time, not a timer
/// </summary>
public sealed class QuestTimers
{
    private readonly TimeProvider _time;
    private readonly DailyReset _reset;
    private readonly ILogger<QuestTimers> _logger;
    private readonly PriorityQueue<Timer, long> _queue = new();
    private DateTimeOffset _nextReset;

    public QuestTimers(TimeProvider time, DailyReset reset, ILogger<QuestTimers> logger)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(reset);
        _time = time;
        _reset = reset;
        _logger = logger;
        _nextReset = reset.NextReset(time.GetUtcNow());
    }

    /// <summary>The quest day changed: the new number. For the server's own timers; the quests compare a saved day with <see cref="DailyReset.Today"/></summary>
    public event Action<int>? DayChanged;

    /// <summary>Timers waiting (cancelled ones are counted until their turn comes)</summary>
    public int Count => _queue.Count;

    /// <summary>Runs <paramref name="work"/> once, on the tick, after <paramref name="delay"/>. With an <paramref name="owner"/> it is cancelled when he leaves. Tick</summary>
    public IDisposable Start(TimeSpan delay, Action work, PlayerEntity? owner = null)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (delay < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(delay));
        var due = _time.GetTimestamp() + (long)(delay.TotalSeconds * _time.TimestampFrequency);
        var timer = new Timer(work, owner);
        _queue.Enqueue(timer, due);
        owner?.Timers.Add(timer);
        return timer;
    }

    /// <summary>He leaves the game: every timer of his stops. Tick</summary>
    public static void CancelAll(PlayerEntity owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        foreach (var timer in owner.Timers) timer.Dispose();
        owner.Timers.Clear();
    }

    /// <summary>Once each tick: what is due runs, and the day's reset is looked at</summary>
    public void Update()
    {
        var now = _time.GetTimestamp();
#pragma warning disable CA2000 // a timer owns nothing: Dispose only marks it
        while (_queue.TryPeek(out var timer, out var due) && due <= now)
        {
            _queue.Dequeue();
            if (timer.Cancelled) continue;
            timer.Cancelled = true; // done: a second Dispose changes nothing
            timer.Owner?.Timers.Remove(timer);
            try
            {
                timer.Work();
            }
            catch (Exception e)
            {
                _logger.LogError(e, "A quest timer failed and was removed");
            }
        }
#pragma warning restore CA2000

        var utc = _time.GetUtcNow();
        // a clock set forward passes the reset (once); set back, the next one may be a day too far
        if (utc >= _nextReset || _nextReset - utc > TimeSpan.FromHours(26))
        {
            var passed = utc >= _nextReset;
            _nextReset = _reset.NextReset(utc);
            if (passed) DayChanged?.Invoke(_reset.DayOf(utc));
        }
    }

    internal sealed class Timer(Action work, PlayerEntity? owner) : IDisposable
    {
        public Action Work { get; } = work;
        public PlayerEntity? Owner { get; } = owner;
        public bool Cancelled { get; set; }

        public void Dispose() => Cancelled = true; // the queue drops it when its turn comes
    }
}

using Microsoft.Extensions.Logging;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// Timers of the quests (QM-08), run on the tick: one for a player (cancelled when he leaves the game) or one of the server. They wait in an ordered
/// queue by the moment they are due, so a tick with nothing due costs one peek, however many players there are. A timer fires once; what has to survive
/// a logout or a restart (a seal a day later) is a saved day or time, not a timer. The work of a timer runs on the tick: it must be short and do no I/O.
/// A timer started while the timers run (one that starts itself again with no delay) waits for the next tick
/// </summary>
public sealed class QuestTimers
{
    private readonly TimeProvider _time;
    private readonly DailyReset _reset;
    private readonly ILogger<QuestTimers> _logger;
    private readonly PriorityQueue<Timer, long> _queue = new();
    private readonly List<(Timer Timer, long Due)> _started = []; // started while the timers run: in the queue after them
    private bool _running;
    private DateTimeOffset _nextReset;

    /// <summary>The timers one player may have at a time</summary>
    public const int MaxPerPlayer = 32;

    public QuestTimers(TimeProvider time, DailyReset reset, ILogger<QuestTimers> logger)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(reset);
        _time = time;
        _reset = reset;
        _logger = logger;
        _nextReset = reset.NextReset(time.GetUtcNow());
    }

    /// <summary>
    /// A reset passed while this server runs: the new day's number. Only that: a server that was down over a reset, or another process, never gets it,
    /// so nobody may rely on it alone (a quest compares the day it saved: <see cref="DailyReset.IsOpen"/>). One listener that throws does not stop the others
    /// </summary>
    public event Action<int>? DayChanged;

    /// <summary>Timers waiting (cancelled ones are counted until their turn comes)</summary>
    public int Count => _queue.Count;

    /// <summary>Runs <paramref name="work"/> once, on the tick, after <paramref name="delay"/>. With an <paramref name="owner"/> it is cancelled when he leaves. Tick</summary>
    public IDisposable Start(TimeSpan delay, Action work, PlayerEntity? owner = null)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
        if (owner is not null && owner.Timers.Count >= MaxPerPlayer)
        {
            _logger.LogWarning("{Player} has {Count} quest timers already: one more is refused", owner.Name, owner.Timers.Count);
            return Timer.None;
        }

        var due = _time.GetTimestamp() + (long)(delay.TotalSeconds * _time.TimestampFrequency);
        var timer = new Timer(work, owner);
        if (_running) _started.Add((timer, due));
        else _queue.Enqueue(timer, due);
        owner?.Timers.Add(timer);
        return timer;
    }

    /// <summary>He leaves the game: every timer of his stops. Tick</summary>
    public static void CancelAll(PlayerEntity owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        foreach (var timer in owner.Timers.ToArray()) timer.Dispose(); // each takes itself out of the list
    }

    /// <summary>Once each tick: what is due runs, and the day's reset is looked at</summary>
    public void Update()
    {
        var now = _time.GetTimestamp();
#pragma warning disable CA2000 // a timer owns nothing: Dispose only marks it
        _running = true;
        while (_queue.TryPeek(out var timer, out var due) && due <= now)
        {
            _queue.Dequeue();
            if (timer.Cancelled) continue; // already out of its owner's list
            timer.Dispose(); // done: out of the list, and a second Dispose changes nothing
            if (timer.Owner is { LeftTheGame: true }) continue; // his connection ended and the tick has not taken him out yet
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
        _running = false;
        foreach (var (timer, due) in _started) _queue.Enqueue(timer, due);
        _started.Clear();

        var utc = _time.GetUtcNow();
        // a clock set forward passes the reset (once); set back, the next one may be a day too far
        if (utc >= _nextReset || _nextReset - utc > TimeSpan.FromHours(26))
        {
            var passed = utc >= _nextReset;
            _nextReset = _reset.NextReset(utc);
            if (passed) RaiseDayChanged(_reset.DayOf(utc));
        }
    }

    private void RaiseDayChanged(int day)
    {
        if (DayChanged is not { } listeners) return;
        foreach (var listener in listeners.GetInvocationList().Cast<Action<int>>())
        {
            try
            {
                listener(day);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "A listener of the day change failed");
            }
        }
    }

    internal sealed class Timer(Action work, PlayerEntity? owner) : IDisposable
    {
        public Action Work { get; } = work;
        public PlayerEntity? Owner { get; } = owner;
        public bool Cancelled { get; set; }

        /// <summary>Nothing started: over the limit, or no timers here</summary>
        public static readonly Timer None = new(() => { }, null) { Cancelled = true };

        /// <summary>Out of its owner's list at once; the queue drops it when its turn comes</summary>
        public void Dispose()
        {
            Cancelled = true;
            Owner?.Timers.Remove(this);
        }
    }
}

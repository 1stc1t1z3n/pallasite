using System.Reflection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API.Core.Timekeeping;
using Pallasite.Core.Utils;

namespace Pallasite.Core.Event;

/// <summary>
/// Timed events of one game server. Registered once per host (DI singleton) so several servers in the same process
/// (E2E, Single) each run their own events at their own tick.
/// </summary>
public sealed class EventSystem
{
    private readonly Lock _lock = new();

    private readonly Dictionary<long, Event> _pendingEvents = new();
    /// <summary>
    /// The pending ones by the time they are due, then by age: a tick looks only at the first. A cancelled one stays until its time or
    /// until there are more of those than of the others (<see cref="CancelEvent"/>)
    /// </summary>
    private PriorityQueue<Event, (TimeSpan Due, long Id)> _queue = new();
    private TimeSpan _elapsed; // the sum of the ticks
    private long _nextEventId = 1;

    /// <summary>What the queue holds, the cancelled ones too</summary>
    internal int Queued
    {
        get
        {
            lock (_lock) return _queue.Count;
        }
    }

    private readonly List<Event> _due = new(); // of the running tick
    private readonly ILogger _logger;
    private readonly RepeatedErrors<MethodInfo> _errors = new();

    public EventSystem(ILogger<EventSystem>? logger = null)
    {
        _logger = logger ?? NullLogger<EventSystem>.Instance;
    }

    /// <summary>Events still pending (the game server's "Events" gauge)</summary>
    public int Count
    {
        get
        {
            lock (_lock) return _pendingEvents.Count;
        }
    }

    /// <summary>
    /// Updates all pending events and calls the ones that are due, each on its own: one that throws is logged and does
    /// not stop the others. A callback may enqueue and cancel events: a new one counts from the next tick, a cancelled
    /// one does not run any more, not even later in this same tick.
    /// This method isn't thread safe and should be only called once each update cycle.
    /// </summary>
    /// <param name="ctx">Elapsed time since last update call and current timestamp</param>
    public void Update(TickContext ctx)
    {
        _due.Clear();
        lock (_lock)
        {
            _elapsed += ctx.Delta;
            while (_queue.TryPeek(out var evt, out var at) && at.Due <= _elapsed)
            {
                _queue.Dequeue();
                if (_pendingEvents.ContainsKey(evt.Id)) _due.Add(evt);
            }
        }

        // outside the lock: the callbacks take others (the connections' ping lock, the duels' one)
        foreach (var evt in _due)
        {
            lock (_lock)
            {
                if (!_pendingEvents.ContainsKey(evt.Id)) continue; // cancelled after it came due
            }

            TimeSpan timeout;
            try
            {
                timeout = evt.Callback();
            }
            catch (Exception e)
            {
                LogFailure(e, evt);
                timeout = evt.RetryAfter;
            }

            lock (_lock)
            {
                if (timeout <= TimeSpan.Zero) _pendingEvents.Remove(evt.Id);
                else if (_pendingEvents.ContainsKey(evt.Id)) // or it cancelled itself
                {
                    evt.Due = After(evt.Due, timeout);
                    _queue.Enqueue(evt, (evt.Due, evt.Id));
                }
            }
        }
    }

    /// <summary>A timeout that means "never" (<see cref="TimeSpan.MaxValue"/>) does not overflow</summary>
    private static TimeSpan After(TimeSpan from, TimeSpan timeout) => timeout > TimeSpan.MaxValue - from ? TimeSpan.MaxValue : from + timeout;

    private void LogFailure(Exception e, Event evt)
    {
        var method = evt.Callback.Method;
        if (!_errors.ShouldLog(method, out var suppressed)) return;
        _logger.LogError(e,
            "Event {Id} ({Class}.{Method}) failed and {Outcome} ({Suppressed} more of these since the last log)", evt.Id,
            method.DeclaringType, method.Name,
            evt.RetryAfter > TimeSpan.Zero ? $"runs again in {evt.RetryAfter}" : "was removed", suppressed);
    }

    /// <summary>
    /// Enqueues the given function to be executed in the event loop.
    /// </summary>
    /// <param name="callback">
    /// Function to be called after the given timeout.
    /// If the function returns <see cref="TimeSpan.Zero"/> the event is canceled, otherwise it will be executed again
    /// after the new returned timeout.
    /// </param>
    /// <param name="timeout">
    /// TimeSpan until the event is executed
    /// </param>
    /// <param name="retryAfter">
    /// When to run the callback again if it throws. By default it does not run again: it stopped halfway, and only its
    /// writer knows whether a second run repeats what the first one did. Give it for what must not vanish (a ping).
    /// </param>
    /// <returns>
    /// The enqueued event ID to be used if canceling.
    /// </returns>
    public long EnqueueEvent(Func<TimeSpan> callback, TimeSpan timeout, TimeSpan retryAfter = default)
    {
        lock (_lock)
        {
            var id = _nextEventId++;
            var evt = new Event(id, After(_elapsed, timeout)) { Callback = callback, RetryAfter = retryAfter };
            _pendingEvents[id] = evt;
            _queue.Enqueue(evt, (evt.Due, id));

            return id;
        }
    }

    /// <summary>Time until the event runs next, or null if it is not pending</summary>
    public TimeSpan? Remaining(long eventId)
    {
        lock (_lock)
        {
            return _pendingEvents.TryGetValue(eventId, out var evt) ? evt.Due - _elapsed : null;
        }
    }

    /// <summary>
    /// Cancels the given event for further execution.
    /// </summary>
    /// <param name="eventId">Event ID to cancel</param>
    public void CancelEvent(long eventId)
    {
        lock (_lock)
        {
            if (!_pendingEvents.Remove(eventId) || _queue.Count <= 2 * _pendingEvents.Count + 1000) return;

            // more cancelled than pending ones: what they hold (an item picked up, a player gone) must not wait for their time
            var kept = new PriorityQueue<Event, (TimeSpan Due, long Id)>(_pendingEvents.Count);
            foreach (var (evt, at) in _queue.UnorderedItems)
            {
                if (_pendingEvents.ContainsKey(evt.Id)) kept.Enqueue(evt, at);
            }

            _queue = kept;
        }
    }
}
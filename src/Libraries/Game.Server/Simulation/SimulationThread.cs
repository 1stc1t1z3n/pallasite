using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Pallasite.Game.World.Entities;
namespace Pallasite.Game;

/// <summary>
/// The game's tick thread (ADR-001). <see cref="GameServer"/> marks it while the tick runs; with no tick running
/// (unit tests, a server not started) nothing is queued and the handlers run where they are called, as before.
/// </summary>
internal sealed class SimulationThread
{
    private int _id;
    private int _drainer; // after the stop: the one thread that runs what is posted, 0 for none
    private volatile bool _stopped;

    /// <summary>
    /// The players with something in their <see cref="PlayerInbox"/>, once each (S1-60): the tick visits only these.
    /// A queue that stays small reuses its segment, so it does not allocate once warm.
    /// </summary>
    public ConcurrentQueue<PlayerEntity> Pending { get; } = new();

    /// <summary>
    /// Rare work from any thread for the tick: a GM command on another player or on monsters, a warp. Many
    /// producers, unlike a <see cref="PlayerInbox"/>.
    /// ponytail: a closure per call; fine for commands, not for packets (those go through the inbox)
    /// </summary>
    public ConcurrentQueue<Action> Posted { get; } = new();

    /// <summary>S2-01: the connections this tick sent something to, once each (tick thread only)</summary>
    public List<GameConnection> Unsent { get; } = [];

    /// <summary>S2-01: at the end of the tick, one write per connection with all it got; the writes are off the tick</summary>
    public void SendUnsent()
    {
        foreach (var connection in Unsent) connection.SendTick();
        Unsent.Clear();
    }

    /// <summary>The tick is running: the work that belongs to it is queued for it</summary>
    public bool IsRunning => Volatile.Read(ref _id) != 0;

    /// <summary>The caller is the tick thread</summary>
    public bool IsCurrent => Volatile.Read(ref _id) == Environment.CurrentManagedThreadId;

    /// <summary>The caller may touch the world: it is the tick, or, after the tick stopped, the one thread that runs what goes on</summary>
    public bool IsTurn => IsCurrent || Volatile.Read(ref _drainer) == Environment.CurrentManagedThreadId;

    public void Enter()
    {
        _stopped = false;
        Volatile.Write(ref _id, Environment.CurrentManagedThreadId);
    }

    /// <summary>
    /// The server's tick thread, for its whole life: <see cref="Enter"/>, and the tick's synchronization context on the thread. Whatever the
    /// tick starts and awaits (a listener's write, the fire and forget of a handler of the inbox, a kill's quest) goes on on the tick after
    /// the await, as the work of <see cref="RunAsync"/> does (rule 1). Set once, so a packet costs nothing more; an await that completes at
    /// once posts nothing. Not for a test's thread, which keeps its own context
    /// </summary>
    public void EnterAsTheTick()
    {
        Enter();
        SynchronizationContext.SetSynchronizationContext(_context);
    }

    /// <summary>
    /// The tick stopped: what was posted to it and not run yet runs here, or its awaiters would wait forever. What goes on later (a write that
    /// was under way, the players who log out) has no tick, and still runs one piece at a time (<see cref="RunPostedHere"/>)
    /// </summary>
    public void Exit()
    {
        Volatile.Write(ref _drainer, Environment.CurrentManagedThreadId); // before the tick is gone: nobody else begins on what is left
        _stopped = true;
        Volatile.Write(ref _id, 0);
        Drain();
        RunPostedHere(); // posted while the turn was given back
    }

    private readonly TickSynchronizationContext _context;
    private readonly ILogger? _logger;

    public SimulationThread(ILogger<SimulationThread>? logger = null)
    {
        _logger = logger;
        _context = new TickSynchronizationContext(this);
    }

    /// <summary>
    /// The tick's turn at <see cref="Posted"/>: the work that was there when it began, until <paramref name="budget"/> is spent. The rest
    /// waits for the next tick, in order, so a burst of posted work cannot hold one tick. A failure is logged and the rest runs. Not for the
    /// stop: <see cref="Exit"/> runs everything left. Returns how many of those that were there wait for the next tick.
    /// </summary>
    public int RunPosted(TimeSpan budget)
    {
        var end = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);
        var left = Posted.Count;
        while (left > 0 && Posted.TryDequeue(out var action))
        {
            left--;
            Run(action);
            if (left > 0 && Stopwatch.GetTimestamp() >= end) break;
        }

        return left;
    }

    private void Run(Action action)
    {
        try
        {
            action();
        }
#pragma warning disable CA1031 // one failed piece of work must not stop the others, nor the tick
        catch (Exception e)
#pragma warning restore CA1031
        {
            _logger?.LogError(e, "Work posted to the tick failed");
        }
    }

    /// <summary>
    /// S1-60 step 3: runs async work (a packet handler, a logout) on the tick. Its synchronous parts run on the tick
    /// thread; at each await it lets the tick go, and it comes back to the tick after (a synchronization context
    /// for this work only: the tick itself has none). Nothing blocks the tick (rule 2), and the world is only
    /// touched there (rule 1). Before the first tick it runs where it is called, as before; after the last one, in turn with all the rest.
    /// ponytail: a few objects per call (closures, the completion); for the rare packets, not for movement or
    /// combat, which go through the player's inbox
    /// </summary>
    public Task RunAsync(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);
        if (IsTurn) return RunHereAsync(work);
        if (!IsRunning && !_stopped) return work();

        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            Task task;
            try
            {
                task = RunHereAsync(work);
            }
            catch (Exception e)
            {
                task = Task.FromException(e);
            }

            _ = task.ContinueWith(static (t, d) => ((TaskCompletionSource)d!).TrySetFromTask(t), done,
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        });
        return done.Task;
    }

    /// <summary>
    /// Debug builds: throws when the tick runs and this is another thread. On the paths only the tick may take
    /// (spawn, despawn, placement, the inboxes): a race found by a test instead of a corrupted world in production.
    /// Each failure is also kept in <see cref="FailedChecks"/>: a handler's caller only logs what it throws.
    /// </summary>
    [Conditional("DEBUG")]
    public void AssertTick([System.Runtime.CompilerServices.CallerMemberName] string what = "")
    {
        if (IsRunning && !IsCurrent)
        {
            var failure =
                $"{what} ran on thread {Environment.CurrentManagedThreadId}, not on the tick ({Volatile.Read(ref _id)})";
            FailedChecks.Enqueue(failure + Environment.NewLine + Environment.StackTrace); // the handler that catches it loses who it was
            throw new InvalidOperationException(failure);
        }
    }

    /// <summary>The debug checks that failed (<see cref="AssertTick"/>), for the tests: empty in Release</summary>
    internal ConcurrentQueue<string> FailedChecks { get; } = new();

    private Task RunHereAsync(Func<Task> work)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_context);
        try
        {
            return work();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private void Post(Action action)
    {
        Posted.Enqueue(action);
        // the tick stopped, maybe between the check and the enqueue: it drains nothing any more
        if (!IsRunning) RunPostedHere();
    }

    /// <summary>
    /// After the stop: one thread at a time runs what is posted, in order. Who finds another at it leaves its work to that one and does not
    /// wait. Two at once would change the world from two threads
    /// </summary>
    private void RunPostedHere()
    {
        // looked at again after the turn is given back: what was posted in between found it taken
        while (!Posted.IsEmpty && Interlocked.CompareExchange(ref _drainer, Environment.CurrentManagedThreadId, 0) == 0) Drain();
    }

    /// <summary>The caller has the turn, and gives it back at the end</summary>
    private void Drain()
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_context); // what an action starts and awaits comes back to the turn too
        try
        {
            while (Posted.TryDequeue(out var action)) Run(action);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
            Interlocked.Exchange(ref _drainer, 0);
        }
    }

    /// <summary>Brings the continuations of <see cref="RunAsync"/>'s work back to the tick</summary>
    private sealed class TickSynchronizationContext(SimulationThread tick) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state)
        {
            tick.Posted.Enqueue(() =>
            {
                var previous = Current;
                SetSynchronizationContext(this);
                try
                {
                    d(state);
                }
                finally
                {
                    SetSynchronizationContext(previous);
                }
            });
            // no tick drains it any more: on the pool, not on the thread that completed what was awaited
            if (!tick.IsRunning) ThreadPool.UnsafeQueueUserWorkItem(static t => t.RunPostedHere(), tick, preferLocal: false);
        }

        public override SynchronizationContext CreateCopy() => this;
    }
}

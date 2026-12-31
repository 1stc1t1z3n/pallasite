using AwesomeAssertions;
using Pallasite.Game;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// S1-60 step 3: <see cref="SimulationThread.RunAsync"/>, which runs the rest of the packets (items, chat, commands,
/// the entry into the game) and the logout on the tick: their synchronous parts there, their awaits off it.
/// </summary>
public class SimulationThreadTests
{
    /// <summary>A tick on a thread of its own, as GameServer.RunTicks: it runs what is posted until disposed</summary>
    private sealed class Tick : IDisposable
    {
        private readonly Thread _thread;
        private volatile bool _done;
        private readonly ManualResetEventSlim _entered = new();
        public SimulationThread Simulation { get; } = new();
        public int ThreadId { get; private set; }

        public Tick()
        {
            _thread = new Thread(() =>
            {
                ThreadId = Environment.CurrentManagedThreadId;
                Simulation.Enter();
                _entered.Set();
                try
                {
                    while (!_done)
                    {
                        while (Simulation.Posted.TryDequeue(out var action)) action();
                        Thread.Sleep(1);
                    }
                }
                finally
                {
                    Simulation.Exit();
                }
            }) { IsBackground = true };
            _thread.Start();
            _entered.Wait();
        }

        public void Stop()
        {
            _done = true;
            _thread.Join(TimeSpan.FromSeconds(10)).Should().BeTrue();
        }

        public void Dispose()
        {
            if (!_done) Stop();
            _entered.Dispose();
        }
    }

    [Fact]
    public async Task TheWork_RunsOnTheTick_BeforeAndAfterEachAwait()
    {
        using var tick = new Tick();
        var threads = new List<int>();

        await tick.Simulation.RunAsync(async () =>
        {
            threads.Add(Environment.CurrentManagedThreadId);
            await Task.Delay(5, TestContext.Current.CancellationToken); // completes on a timer thread
            threads.Add(Environment.CurrentManagedThreadId);
            await Task.Yield();
            threads.Add(Environment.CurrentManagedThreadId);
        }).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        threads.Should().Equal(tick.ThreadId, tick.ThreadId, tick.ThreadId);
    }

    [Fact]
    public async Task WorkStartedOnTheTick_RunsThereAtOnce()
    {
        using var tick = new Tick();
        var ran = new TaskCompletionSource<(bool Inline, int Thread)>(TaskCreationOptions.RunContinuationsAsynchronously);

        tick.Simulation.Posted.Enqueue(() =>
        {
            var inline = false;
            _ = tick.Simulation.RunAsync(() =>
            {
                inline = true;
                return Task.CompletedTask;
            });
            ran.SetResult((inline, Environment.CurrentManagedThreadId));
        });

        var (inline, thread) = await ran.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        inline.Should().BeTrue("a logout from a command on the tick does not wait for the next tick");
        thread.Should().Be(tick.ThreadId);
    }

    [Fact]
    public async Task WithNoTick_TheWorkRunsWhereItIsCalled()
    {
        var simulation = new SimulationThread();
        var thread = 0;

        await simulation.RunAsync(() =>
        {
            thread = Environment.CurrentManagedThreadId;
            return Task.CompletedTask;
        });

        thread.Should().Be(Environment.CurrentManagedThreadId);
    }

    [Fact]
    public async Task AFailure_ReachesTheCaller()
    {
        using var tick = new Tick();

        var sync = () => tick.Simulation.RunAsync(() => throw new InvalidOperationException("sync"));
        var async = () => tick.Simulation.RunAsync(async () =>
        {
            await Task.Yield();
            throw new InvalidOperationException("async");
        });

        await sync.Should().ThrowAsync<InvalidOperationException>().WithMessage("sync");
        await async.Should().ThrowAsync<InvalidOperationException>().WithMessage("async");
    }

    [Fact]
    public async Task WorkLeftWhenTheTickStops_StillEnds()
    {
        var simulation = new SimulationThread();
        var entered = new Thread(simulation.Enter); // a tick that never drains
        entered.Start();
        entered.Join();

        var work = simulation.RunAsync(() => Task.CompletedTask);
        work.IsCompleted.Should().BeFalse("it waits for the tick");
        simulation.Exit();

        await work.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact]
    public void PostedWork_PastTheTicksShare_WaitsForTheNextTick_InOrder()
    {
        var simulation = new SimulationThread();
        var ran = new List<int>();
        for (var i = 0; i < 3; i++)
        {
            var n = i;
            simulation.Posted.Enqueue(() => ran.Add(n));
        }

        simulation.RunPosted(TimeSpan.Zero).Should().Be(2, "one piece, then the share is spent");
        ran.Should().Equal(0);
        simulation.Posted.Enqueue(() => ran.Add(3));
        simulation.RunPosted(TimeSpan.FromSeconds(10)).Should().Be(0);
        ran.Should().Equal(0, 1, 2, 3);
    }

    [Fact]
    public void AFailedPieceOfPostedWork_IsLogged_AndTheRestRuns_AlsoAfterTheStop()
    {
        var logger = new Errors();
        var simulation = new SimulationThread(logger);
        var ran = 0;
        simulation.Posted.Enqueue(() => throw new InvalidOperationException("on the tick"));
        simulation.Posted.Enqueue(() => ran++);
        simulation.RunPosted(TimeSpan.FromSeconds(10)).Should().Be(0);

        var entered = new Thread(simulation.Enter); // a tick that stops with work left
        entered.Start();
        entered.Join();
        simulation.Posted.Enqueue(() => throw new InvalidOperationException("after the stop"));
        simulation.Posted.Enqueue(() => ran++);
        simulation.Exit();

        ran.Should().Be(2);
        logger.Messages.Should().Equal("on the tick", "after the stop");
    }

    private static void Slow() => Thread.Sleep(1);

    /// <summary>
    /// What a warp or a logout waits for (their work goes through RunAsync) behind a long queue, with more work posted after it on every tick:
    /// at least one piece runs in each tick and the order is strict, so it ends within as many ticks as there were pieces before it
    /// </summary>
    [Fact]
    public async Task WorkBehindALongQueue_EndsInBoundedTicks_WhateverComesAfterIt()
    {
        var simulation = new SimulationThread();
        var entered = new Thread(simulation.Enter); // the tick is another thread: RunAsync posts
        entered.Start();
        entered.Join();
        const int before = 40;
        for (var i = 0; i < before; i++) simulation.Posted.Enqueue(Slow);
        var warp = simulation.RunAsync(() => Task.CompletedTask);

        var ticks = 0;
        while (!warp.IsCompleted && ticks <= before)
        {
            for (var i = 0; i < 10; i++) simulation.Posted.Enqueue(Slow); // what comes after it
            simulation.RunPosted(TimeSpan.Zero); // the least a tick gives: one piece
            ticks++;
        }

        warp.IsCompleted.Should().BeTrue();
        ticks.Should().Be(before + 1, "one piece a tick, in order");
        simulation.Exit();
        await warp;
    }

    /// <summary>A server that closes runs everything left, past any share of the time: nothing that waits for it hangs</summary>
    [Fact]
    public async Task AClosingServer_RunsTheWholeQueue_PastTheShare()
    {
        var simulation = new SimulationThread();
        var entered = new Thread(simulation.Enter);
        entered.Start();
        entered.Join();
        for (var i = 0; i < 20; i++) simulation.Posted.Enqueue(Slow);
        var logout = simulation.RunAsync(() => Task.CompletedTask);
        simulation.RunPosted(TimeSpan.Zero);

        simulation.Exit();

        simulation.Posted.IsEmpty.Should().BeTrue();
        await logout.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    /// <summary>
    /// A server that closes with work half done (two purchases that wait for the database, players who log out): nothing ticks any more, and
    /// what goes on touches the world all the same, so it goes on one piece at a time
    /// </summary>
    [Fact]
    public async Task WorkThatGoesOnAfterTheStop_RunsOneAtATime()
    {
        const int each = 8;
        var tick = new Tick();
        var database = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int inside = 0, most = 0, ran = 0;
        void TouchTheWorld()
        {
            var now = Interlocked.Increment(ref inside);
            if (now > Volatile.Read(ref most)) Volatile.Write(ref most, now);
            Thread.Sleep(5);
            Interlocked.Decrement(ref inside);
            Interlocked.Increment(ref ran);
        }

        async Task WorkAsync()
        {
#pragma warning disable VSTHRD003 // the test's own
            await database.Task;
#pragma warning restore VSTHRD003
            TouchTheWorld();
            await Task.Delay(1, CancellationToken.None);
            TouchTheWorld(); // also after a second wait
        }

        var begunBefore = Enumerable.Range(0, each).Select(_ => tick.Simulation.RunAsync(WorkAsync)).ToList();
        await tick.Simulation.RunAsync(() => Task.CompletedTask); // all of them wait for the database now
        tick.Stop();
        var begunAfter = Enumerable.Range(0, each).Select(_ => Task.Run(() => tick.Simulation.RunAsync(WorkAsync))).ToList();
        database.SetResult();

        await Task.WhenAll([.. begunBefore, .. begunAfter]).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        tick.Dispose();
        ran.Should().Be(4 * each);
        most.Should().Be(1);
    }

    /// <summary>Work posted as a plain action after the stop, that waits and goes on: as the rest, and it knows that it is in the tick's place</summary>
    [Fact]
    public async Task WhatThePostedWorkStartsAfterTheStop_ComesBackToTheSameTurn()
    {
        var tick = new Tick();
        tick.Stop();
        var turns = new List<bool>();
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task GoOnAsync()
        {
            turns.Add(tick.Simulation.IsTurn);
            await Task.Delay(5, CancellationToken.None);
            turns.Add(tick.Simulation.IsTurn);
            done.SetResult();
        }

        tick.Simulation.Posted.Enqueue(() => _ = GoOnAsync());
        await tick.Simulation.RunAsync(() => Task.CompletedTask);

        await done.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        tick.Dispose();
        turns.Should().Equal(true, true);
        tick.Simulation.IsTurn.Should().BeFalse("this thread is the test's");
    }

    private sealed class Errors : Microsoft.Extensions.Logging.ILogger<SimulationThread>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == Microsoft.Extensions.Logging.LogLevel.Error) Messages.Add(exception?.Message ?? "");
        }
    }

#if DEBUG
    [Fact]
    public void TheDebugCheck_CatchesAnotherThreadWhileTheTickRuns()
    {
        using var tick = new Tick();

        var offTheTick = () => tick.Simulation.AssertTick("Health");
        offTheTick.Should().Throw<InvalidOperationException>().WithMessage("Health ran on thread *");
        tick.Simulation.FailedChecks.Should().ContainSingle("kept for the tests, whatever the caller does with the throw")
            .Which.Should().StartWith("Health ran on thread ");

        tick.Stop();
        offTheTick.Should().NotThrow("no tick runs: tests and tools call the world directly");
    }

    [Fact]
    public void AnEntityInTheWorld_MovedOffTheTick_FailsTheDebugCheck()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var simulation = world.Get<SimulationThread>();
        var player = world.Players[0];
        var entered = new Thread(simulation.Enter); // the tick is another thread
        entered.Start();
        entered.Join();
        try
        {
            ((Action)(() => player.PositionX += 100)).Should().Throw<InvalidOperationException>()
                .WithMessage("PositionX ran on thread *");
            ((Action)(() => player.Goto(player.PositionX + 500, player.PositionY, default)))
                .Should().Throw<InvalidOperationException>().WithMessage("Goto ran on thread *");
            ((Action)(() => player.Mana = 1)).Should().Throw<InvalidOperationException>()
                .WithMessage("Mana ran on thread *");
            ((Action)player.Stop).Should().Throw<InvalidOperationException>().WithMessage("Stop ran on thread *");
        }
        finally
        {
            simulation.Exit();
        }

        player.PositionX += 100; // no tick runs: allowed
    }
#endif
}

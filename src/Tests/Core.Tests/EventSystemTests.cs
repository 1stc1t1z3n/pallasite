using AwesomeAssertions;
using Game.Tests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Pallasite.API.Core.Timekeeping;
using Pallasite.Core.Event;
using Xunit;

#pragma warning disable CA5394 // a seeded Random for the events of a test
namespace Core.Tests;

/// <summary>Each event on its own: what one callback does or throws does not reach the others of the tick</summary>
public class EventSystemTests
{
    private static readonly TimeSpan Due = TimeSpan.FromMilliseconds(10);
    private static readonly TimeSpan Never = TimeSpan.Zero;
    private readonly ErrorLog _log = new();
    private readonly EventSystem _events;
    private readonly ServerClock _clock = new(new FakeTimeProvider());

    public EventSystemTests()
    {
        _events = new ServiceCollection().AddSingleton<ILogger<EventSystem>>(_log).AddSingleton<EventSystem>()
            .BuildServiceProvider().GetRequiredService<EventSystem>();
    }

    [Fact]
    public void ACallbackThatThrows_LosesOnlyItself_AndRunsOnce()
    {
        int broken = 0, before = 0, after = 0;
        _events.EnqueueEvent(() => Count(ref before, Due), Due);
        _events.EnqueueEvent(() =>
        {
            broken++;
            throw new InvalidOperationException("broken");
        }, Due);
        _events.EnqueueEvent(() => Count(ref after, Due), Due);

        for (var i = 0; i < 3; i++) Tick();

        (before, broken, after).Should().Be((3, 1, 3));
        _events.Count.Should().Be(2, "the one that failed is out");
        _log.Errors.Should().ContainSingle().Which.Should().Contain(nameof(ACallbackThatThrows_LosesOnlyItself_AndRunsOnce));
    }

    [Fact]
    public void ACallbackThatThrows_WithARetry_RunsAgainAfterIt_AndIsLoggedOnceASecond()
    {
        var runs = 0;
        _events.EnqueueEvent(() => ++runs < 6 ? throw new InvalidOperationException("broken") : Due, Due,
            retryAfter: 2 * Due);

        Tick();
        runs.Should().Be(1);
        Tick();
        runs.Should().Be(1, "not on every tick");
        for (var i = 0; i < 9; i++) Tick();
        runs.Should().Be(6);
        Tick();
        runs.Should().Be(7, "it works again, at its own pace");
        _log.Errors.Should().ContainSingle("the five failures took far less than a second");
    }

    [Fact]
    public void ACallbackThatFailsAllTheTime_DoesNotHideTheErrorOfAnother()
    {
        _events.EnqueueEvent(() => throw new InvalidOperationException("always"), Due, retryAfter: Due);
        _events.EnqueueEvent(() => throw new InvalidOperationException("once"), 3 * Due);

        for (var i = 0; i < 5; i++) Tick();

        _log.Errors.Should().HaveCount(2);
    }

    /// <summary>
    /// Thousands of events that come, repeat and are cancelled, against the plain rule: each counts its own time down on every tick and runs
    /// when none is left, a late one once a tick until it caught up
    /// </summary>
    [Fact]
    public void EveryEventRunsOnItsTick()
    {
        var dice = new Random(11);
        var plain = new Dictionary<long, (TimeSpan Left, TimeSpan Every)>();
        var ran = new List<long>();
        for (var tick = 0; tick < 5000; tick++)
        {
            var every = TimeSpan.FromMilliseconds(dice.Next(0, 3) * dice.Next(1, 400));
            var first = TimeSpan.FromMilliseconds(dice.Next(0, 3000));
            var id = 0L;
            id = _events.EnqueueEvent(() =>
            {
                ran.Add(id);
                return every;
            }, first);
            plain[id] = (first, every);
            if (dice.Next(4) == 0)
            {
                var gone = plain.Keys.ElementAt(dice.Next(plain.Count));
                plain.Remove(gone);
                _events.CancelEvent(gone);
            }

            var delta = TimeSpan.FromMilliseconds(tick % 50 == 49 ? 490 : 10);
            var expected = new List<long>();
            foreach (var (key, (left, again)) in plain.ToList())
            {
                var now = left - delta;
                if (now > TimeSpan.Zero) plain[key] = (now, again);
                else
                {
                    expected.Add(key);
                    if (again > TimeSpan.Zero) plain[key] = (now + again, again);
                    else plain.Remove(key);
                }
            }

            ran.Clear();
            _events.Update(new TickContext(_clock, delta, _clock.Now));

            ran.Order().Should().Equal(expected.Order(), "tick {0}", tick);
            _events.Count.Should().Be(plain.Count);
        }

        foreach (var (key, (left, _)) in plain) _events.Remaining(key).Should().Be(left);
    }

    /// <summary>In one tick: whoever was due first, and the oldest of those due at the same time</summary>
    [Fact]
    public void TheEventsOfATickRunByTimeThenByAge()
    {
        var ran = new List<int>();
        for (var i = 0; i < 20; i++)
        {
            var number = i;
            _events.EnqueueEvent(() =>
            {
                ran.Add(number);
                return Never;
            }, i < 10 ? Due : Due / 2);
        }

        Tick();

        ran.Should().Equal([.. Enumerable.Range(10, 10), .. Enumerable.Range(0, 10)]);
    }

    [Fact]
    public void CancelledEventsDoNotPileUp()
    {
        var kept = 0;
        _events.EnqueueEvent(() => Count(ref kept, Never), Due);
        _events.EnqueueEvent(() => Never, TimeSpan.MaxValue);
        for (var i = 0; i < 20_000; i++) _events.CancelEvent(_events.EnqueueEvent(() => Never, TimeSpan.FromMinutes(5)));

        _events.Queued.Should().BeLessThan(1100);
        Tick();
        kept.Should().Be(1);
    }

    [Fact]
    public void Update_AllocatesNothing()
    {
        for (var i = 0; i < 100; i++) _events.EnqueueEvent(() => Due, Due);
        Tick(); // JIT, and the list of the due ones at its size
        var ctx = new TickContext(_clock, Due, _clock.Now);

        AllocationProbe.Bytes(() =>
        {
            for (var i = 0; i < 100; i++) _events.Update(ctx);
        }).Should().Be(0);
    }

    [Fact]
    public void ACallbackThatEnqueues_LosesNothing_AndTheNewOneCountsFromTheNextTick()
    {
        int outer = 0, inner = 0, after = 0;
        _events.EnqueueEvent(() =>
        {
            _events.EnqueueEvent(() => Count(ref inner, Never), Due);
            return Count(ref outer, Never);
        }, Due);
        _events.EnqueueEvent(() => Count(ref after, Never), Due);

        Tick();
        (outer, inner, after).Should().Be((1, 0, 1));
        Tick();
        (outer, inner, after).Should().Be((1, 1, 1));
        _events.Count.Should().Be(0);
    }

    [Fact]
    public void ACallbackThatCancelsItself_DoesNotRunAgain_WhateverItReturns()
    {
        long id = 0;
        var runs = 0;
        id = _events.EnqueueEvent(() =>
        {
            _events.CancelEvent(id);
            return Count(ref runs, Due);
        }, Due);

        for (var i = 0; i < 3; i++) Tick();

        runs.Should().Be(1);
        _events.Count.Should().Be(0);
        _events.Remaining(id).Should().BeNull();
    }

    [Fact]
    public void ACallbackThatCancelsAnotherDueInTheSameTick_StopsIt()
    {
        long second = 0;
        int first = 0, cancelled = 0, third = 0;
        _events.EnqueueEvent(() =>
        {
            _events.CancelEvent(second);
            return Count(ref first, Never);
        }, Due);
        second = _events.EnqueueEvent(() => Count(ref cancelled, Due), Due);
        _events.EnqueueEvent(() => Count(ref third, Never), Due);

        for (var i = 0; i < 3; i++) Tick();

        (first, cancelled, third).Should().Be((1, 0, 1));
        _events.Count.Should().Be(0);
    }

    [Fact]
    public async Task ACallbackThatWaitsForAThreadThatEnqueues_DoesNotDeadlockAsync()
    {
        // a connection schedules and cancels its ping on its own threads, under its own lock: no callback may run
        // while the system holds its lock, or the two can wait for each other
        var enqueued = false;
        _events.EnqueueEvent(() =>
        {
            var other = new Thread(() => _events.EnqueueEvent(() => Never, Due));
            other.Start();
            enqueued = other.Join(TimeSpan.FromSeconds(2));
            return Never;
        }, Due);

        await Task.Run(() => Tick(), TestContext.Current.CancellationToken);

        enqueued.Should().BeTrue();
    }

    private static TimeSpan Count(ref int runs, TimeSpan next)
    {
        runs++;
        return next;
    }

    private void Tick(double ms = 10) => _events.Update(new TickContext(_clock, TimeSpan.FromMilliseconds(ms), _clock.Now));

    private sealed class ErrorLog : ILogger<EventSystem>
    {
        public List<string> Errors { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error) Errors.Add(formatter(state, exception));
        }
    }
}

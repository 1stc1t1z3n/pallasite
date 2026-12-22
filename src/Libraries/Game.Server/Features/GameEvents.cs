using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API;
using Pallasite.API.Features;
using Pallasite.Core.Utils;

namespace Pallasite.Game.Features;

/// <summary>
/// The events the core raises for the features (ADR-008), one field each: the listeners are an array filled at the
/// start, so raising one costs no lookup and no allocation, and an event nobody hears costs a length check. Tick only.
/// There is none for a hit, a move or a packet: those run too often to share.
/// </summary>
internal sealed class GameEvents
{
    /// <summary>A listener that raises an event from an event, and so on: at this depth the event is dropped, before the stack is</summary>
    internal const int MaxDepth = 8;

    /// <summary>One call this long is logged at once: a quarter of a tick at 25 Hz</summary>
    internal static readonly TimeSpan VerySlow = TimeSpan.FromMilliseconds(10);

    /// <summary>Shorter calls over the budget are logged each time a listener has made this many (a GC or the first call is one)</summary>
    internal const int SlowCallsToLog = 10;

    /// <summary>The most all the features together raise the experience or the drops</summary>
    internal const int MaxPercent = 500;

    private static readonly Histogram<double> Duration = GameServer.Meter.CreateHistogram<double>("FeatureListener",
        "us", "Time of one feature's listener in one event");

    private static readonly Counter<long> Failures =
        GameServer.Meter.CreateCounter<long>("FeatureFailures", description: "Listeners of a feature that threw");

    private readonly ILogger _logger;
    private readonly RepeatedErrors<(Listener, string)> _logged = new();
    private int _depth;

    // the listener that runs now, for the watchdog of another thread
    private Listener? _running;
    private long _runningSince;

    public FactPoint<PlayerEntered> PlayerEntered { get; }
    public FactPoint<PlayerLeft> PlayerLeft { get; }
    public FactPoint<MonsterKilled> MonsterKilled { get; }
    public FactPoint<LevelUp> LevelUp { get; }
    public QuestionPoint<TradeStart> TradeStart { get; }
    public ModifierPoint<ExperienceGain> Experience { get; }
    public ModifierPoint<ItemDropChance> ItemDrop { get; }

    public GameEvents(ILogger<GameEvents>? logger = null)
    {
        _logger = logger ?? NullLogger<GameEvents>.Instance;
        PlayerEntered = new(this, 50);
        PlayerLeft = new(this, 50);
        MonsterKilled = new(this, 20);
        LevelUp = new(this, 50);
        TradeStart = new(this, 10);
        Experience = new(this, 1);
        ItemDrop = new(this, 1);
    }

    /// <summary>Adds the listener to every event it has an interface for</summary>
    public void Add(string feature, object listener)
    {
        ArgumentNullException.ThrowIfNull(listener);
        PlayerEntered.Add(feature, listener);
        PlayerLeft.Add(feature, listener);
        MonsterKilled.Add(feature, listener);
        LevelUp.Add(feature, listener);
        TradeStart.Add(feature, listener);
        Experience.Add(feature, listener);
        ItemDrop.Add(feature, listener);
    }

    /// <summary>The feature whose listener has been running for longer than <paramref name="limit"/>, or null. Any thread</summary>
    public string? Stuck(TimeSpan limit)
    {
        var running = Volatile.Read(ref _running);
        return running is not null && Stopwatch.GetElapsedTime(Volatile.Read(ref _runningSince)) > limit
            ? $"{running.Feature} ({running.Event})"
            : null;
    }

    /// <summary>One listener of one event</summary>
    internal sealed class Listener(string feature, string name)
    {
        public string Feature { get; } = feature;
        public string Event { get; } = name;
        public int SlowCalls;
        public readonly KeyValuePair<string, object?> FeatureTag = new("feature", feature), EventTag = new("event", name);
    }

    /// <summary>What the three kinds share: the listeners, and what surrounds each call</summary>
    internal abstract class Point<TEvent, TListener>(GameEvents events, double budgetMicroseconds)
        where TEvent : struct where TListener : class
    {
        private readonly long _budget = (long)(budgetMicroseconds * Stopwatch.Frequency / 1_000_000);

        protected (Listener Info, TListener Target)[] Listeners { get; private set; } = [];
        protected GameEvents Events => events;

        public void Add(string feature, object listener)
        {
            if (listener is TListener target) Listeners = [.. Listeners, (new Listener(feature, typeof(TEvent).Name), target)];
        }

        protected bool Enter()
        {
            if (Listeners.Length == 0) return false;
            if (events._depth >= MaxDepth)
            {
                events.TooDeep(typeof(TEvent).Name, Listeners[0].Info);
                return false;
            }

            events._depth++;
            return true;
        }

        protected void Leave() => events._depth--;

        /// <summary>Marks who runs; the answer goes back to <see cref="End"/></summary>
        protected Listener? Begin(Listener info, long now)
        {
            var outer = events._running;
            Volatile.Write(ref events._runningSince, now);
            Volatile.Write(ref events._running, info);
            return outer;
        }

        /// <summary>Counts the time of the call; the end of one is the start of the next, so n calls read the clock n + 1 times</summary>
        protected long End(Listener info, Listener? outer, long started)
        {
            Volatile.Write(ref events._running, outer);
            var now = Stopwatch.GetTimestamp();
            var took = now - started;
            if (Duration.Enabled)
                Duration.Record(took * 1_000_000d / Stopwatch.Frequency, info.FeatureTag, info.EventTag);
            if (took > _budget) events.Slow(info, took, budgetMicroseconds);
            return now;
        }
    }

    private void Slow(Listener info, long took, double budget)
    {
        var elapsed = TimeSpan.FromSeconds(took / (double)Stopwatch.Frequency);
        if (++info.SlowCalls % SlowCallsToLog != 0 && elapsed < VerySlow) return;
        if (!_logged.ShouldLog((info, "slow"), out _)) return;
        _logger.LogWarning(
            "Feature {Feature} is slow in {Event}: {Elapsed:F0} us, the budget is {Budget} us ({Count} slow calls so far)",
            info.Feature, info.Event, elapsed.TotalMicroseconds, budget, info.SlowCalls);
    }

    private void Failed(Listener info, Exception e)
    {
        Failures.Add(1, info.FeatureTag, info.EventTag);
        if (!_logged.ShouldLog((info, "failed"), out var suppressed)) return;
        _logger.LogError(e, "Feature {Feature} failed in {Event} ({Suppressed} more since the last log)", info.Feature,
            info.Event, suppressed);
    }

    private void TooDeep(string name, Listener first)
    {
        if (!_logged.ShouldLog((first, "depth"), out _)) return;
        _logger.LogError("Event {Event} dropped: events raised from events, {Depth} deep (the first listener is of {Feature})",
            name, MaxDepth, first.Feature);
    }

    internal sealed class FactPoint<T>(GameEvents events, double budget) : Point<T, IOn<T>>(events, budget) where T : struct
    {
        public void Raise(in T e)
        {
            if (!Enter()) return;
            var clock = Stopwatch.GetTimestamp();
            foreach (var (info, target) in Listeners)
            {
                var outer = Begin(info, clock);
                try
                {
                    target.On(in e);
                }
#pragma warning disable CA1031 // whatever a feature throws, the game goes on
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    Events.Failed(info, ex);
                }

                clock = End(info, outer, clock);
            }

            Leave();
        }
    }

    internal sealed class QuestionPoint<T>(GameEvents events, double budget) : Point<T, IAsk<T>>(events, budget) where T : struct
    {
        /// <summary>The first refusal, or null when all allow it</summary>
        public Text? Refusal(in T e)
        {
            if (!Enter()) return null;
            Text? refusal = null;
            var clock = Stopwatch.GetTimestamp();
            foreach (var (info, target) in Listeners)
            {
                var outer = Begin(info, clock);
                try
                {
                    refusal = target.Ask(in e);
                }
#pragma warning disable CA1031 // whatever a feature throws, the game goes on
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    Events.Failed(info, ex);
                    refusal = Texts.Features.Refused;
                }

                clock = End(info, outer, clock);
                if (refusal is not null) break;
            }

            Leave();
            return refusal;
        }
    }

    internal sealed class ModifierPoint<T>(GameEvents events, double budget) : Point<T, IModify<T>>(events, budget) where T : struct
    {
        /// <summary>The sum of the listeners, from -100 to <see cref="MaxPercent"/></summary>
        public int Percent(in T e)
        {
            if (!Enter()) return 0;
            var sum = 0L;
            var clock = Stopwatch.GetTimestamp();
            foreach (var (info, target) in Listeners)
            {
                var outer = Begin(info, clock);
                try
                {
                    sum += target.Percent(in e);
                }
#pragma warning disable CA1031 // whatever a feature throws, the game goes on
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    Events.Failed(info, ex);
                }

                clock = End(info, outer, clock);
            }

            Leave();
            return (int)Math.Clamp(sum, -100, MaxPercent);
        }

        /// <summary><paramref name="value"/> with the sum on it</summary>
        public long Apply(long value, in T e) => Percent(in e) is not 0 and var percent ? value + value * percent / 100 : value;
    }
}

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;

namespace Pallasite.LoadTest;

/// <summary>
/// Every stop of the server's threads by the collector, from the runtime's own events: from GCSuspendEEBegin to GCRestartEEEnd, under
/// the generation of the collection that started in it ("bgc": the second stop of a background collection, which starts none). Printed
/// for each window of <see cref="Mark"/> and for the whole run, with the collector's settings and the memory of the process
/// </summary>
internal sealed class GcPauses : EventListener
{
    private readonly ConcurrentQueue<(DateTime At, string Gen, double Ms)> _pauses = new();
    private readonly ConcurrentQueue<(string Name, DateTime At)> _marks = new();
    private DateTime? _since;
    private string _gen = "bgc";
    private long _peakPrivate, _peakCommitted;
    private Timer? _memory;

    /// <summary>PALLASITE_ALLOC_MBPS: garbage made during the "steady" window, for a world that hardly allocates to collect often enough</summary>
    private readonly int _ballastMbps = int.TryParse(Environment.GetEnvironmentVariable("PALLASITE_ALLOC_MBPS"), CultureInfo.InvariantCulture, out var v) ? v : 0;

    private volatile bool _allocate;
    private Thread? _ballast;

    public void Mark(string name)
    {
        _allocate = name == "steady" && _ballastMbps > 0;
        if (_allocate)
        {
            _ballast = new Thread(Allocate) { IsBackground = true, Name = "ballast" };
            _ballast.Start();
        }

        _marks.Enqueue((name, DateTime.UtcNow));
        _memory ??= new Timer(_ => Sample(), null, TimeSpan.Zero, TimeSpan.FromSeconds(1));
    }

    private void Sample()
    {
        using var process = Process.GetCurrentProcess();
        _peakPrivate = Math.Max(_peakPrivate, process.PrivateMemorySize64);
        _peakCommitted = Math.Max(_peakCommitted, GC.GetGCMemoryInfo().TotalCommittedBytes);
    }

    // 256-byte objects; one in 20 lives for some seconds (25 MB of them), so that some are promoted as a server's are
    private void Allocate()
    {
        var kept = new byte[100_000][];
        var clock = Stopwatch.StartNew();
        long made = 0, count = 0;
        while (_allocate)
        {
            while (made < clock.Elapsed.TotalSeconds * _ballastMbps * 1048576)
            {
                var one = new byte[256];
                if (++count % 20 == 0) kept[count / 20 % kept.Length] = one;
                made += 280;
            }

            Thread.Sleep(10);
        }
    }

    protected override void OnEventSourceCreated(EventSource eventSource)
    {
        if (eventSource.Name == "Microsoft-Windows-DotNETRuntime") EnableEvents(eventSource, EventLevel.Informational, (EventKeywords)1); // GC
    }

    protected override void OnEventWritten(EventWrittenEventArgs eventData)
    {
        var name = eventData.EventName ?? "";
        // reasons 1 and 6 are the collector's; the others are stops for a debugger and the like
        if (name.StartsWith("GCSuspendEEBegin", StringComparison.Ordinal))
            (_since, _gen) = (Value(eventData, "Reason") is 1 or 6 ? eventData.TimeStamp : null, "bgc");
        else if (name.StartsWith("GCStart", StringComparison.Ordinal))
            _gen = "gen" + Value(eventData, "Depth").ToString(CultureInfo.InvariantCulture) + (Value(eventData, "Type") == 1 ? "-background" : "");
        else if (name.StartsWith("GCRestartEEEnd", StringComparison.Ordinal) && _since is { } since)
        {
            _pauses.Enqueue((since, _gen, (eventData.TimeStamp - since).TotalMilliseconds));
            _since = null;
        }
    }

    private static int Value(EventWrittenEventArgs e, string name) =>
        e.PayloadNames?.IndexOf(name) is int i and >= 0 ? Convert.ToInt32(e.Payload![i], CultureInfo.InvariantCulture) : -1;

    public IEnumerable<string> Report()
    {
        _memory?.Dispose();
        Sample();
        Thread.Sleep(1000); // the events arrive on the runtime's own thread, a little late
        yield return "GCCONFIG " + string.Join(' ', GC.GetConfigurationVariables().Select(v => $"{v.Key}={v.Value}")) +
                     $" IsServerGC={System.Runtime.GCSettings.IsServerGC} processors={Environment.ProcessorCount}";
        using var process = Process.GetCurrentProcess();
        yield return string.Create(CultureInfo.InvariantCulture,
            $"GCMEM peakWorkingSetMB={process.PeakWorkingSet64 / 1048576.0:0} peakPrivateMB={_peakPrivate / 1048576.0:0} peakGcCommittedMB={_peakCommitted / 1048576.0:0}");

        var marks = _marks.ToArray();
        var windows = marks.Select((m, i) => (m.Name, From: m.At, To: i + 1 < marks.Length ? marks[i + 1].At : DateTime.MaxValue))
            .Prepend(("all", DateTime.MinValue, DateTime.MaxValue));
        foreach (var (window, from, to) in windows)
        foreach (var gen in _pauses.Where(p => p.At >= from && p.At < to).GroupBy(p => p.Gen).OrderBy(g => g.Key, StringComparer.Ordinal))
            yield return string.Create(CultureInfo.InvariantCulture,
                $"GCPAUSE window={window} {gen.Key} count={gen.Count()} totalMs={gen.Sum(p => p.Ms):0.0} longestMs={gen.Max(p => p.Ms):0.0}");
    }
}

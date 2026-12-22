using System.Diagnostics;
using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Xunit;

namespace Game.Tests;

/// <summary>What the economy meter costs on the tick (rule 5: nothing allocated)</summary>
[Collection(EconomyMeterCollection.Name)]
public class EconomyMeterTests(ITestOutputHelper output)
{
    [Fact]
    public void TheCountOnTheTick_AllocatesNothing()
    {
        EconomyMeter.Items(MoveReason.MobDrop, 1); // the first call loads the type
        var before = GC.GetAllocatedBytesForCurrentThread();

        for (var i = 0; i < 100_000; i++)
        {
            EconomyMeter.Items(MoveReason.MobDrop, 1);
            EconomyMeter.Yang(MoveReason.MobDrop, 250);
            EconomyMeter.Items(MoveReason.GroundExpired, -1);
        }

        (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
    }

    /// <summary>60 pairs, off then on in turn (the order flips each pair): the cost of one kill's counts and what the tick's work around it costs</summary>
    [Fact]
    public void Measure_TheTickWorkWithAndWithoutTheCount()
    {
        var off = new List<double>();
        var on = new List<double>();
        double Run(bool enabled)
        {
            EconomyMeter.Enabled = enabled;
            var watch = Stopwatch.StartNew();
            var sink = 0L;
            for (var kill = 0; kill < 20_000; kill++)
            {
                // a kill: 3 items and 4 piles on the ground, and the work of a drop around them (a roll and some arithmetic)
                for (var i = 0; i < 3; i++) { sink += Math.Abs(HashCode.Combine(kill, i)) % 97; EconomyMeter.Items(MoveReason.MobDrop, 1); }
                for (var i = 0; i < 4; i++) { sink += Math.Abs(HashCode.Combine(kill, i, 7)) % 89; EconomyMeter.Yang(MoveReason.MobDrop, 300); }
            }

            GC.KeepAlive(sink);
            return watch.Elapsed.TotalMilliseconds;
        }

        try
        {
            Run(true);
            Run(false);
            for (var pair = 0; pair < 60; pair++)
            {
                if (pair % 2 == 0) { off.Add(Run(false)); on.Add(Run(true)); }
                else { on.Add(Run(true)); off.Add(Run(false)); }
            }
        }
        finally
        {
            EconomyMeter.Enabled = true;
        }

        var offMedian = off.Order().ElementAt(30);
        var onMedian = on.Order().ElementAt(30);
        output.WriteLine($"20000 kills (7 counts each), median of 60 pairs: off {offMedian:F3} ms, on {onMedian:F3} ms; per kill {(onMedian - offMedian) * 1000 / 20_000:F1} us more");
        // a loose bound, only to catch something wrong: a kill is a few hundred microseconds of tick, this must be well under 5 % of it
        ((onMedian - offMedian) * 1000 / 20_000).Should().BeLessThan(5.0, "microseconds per kill");
    }
}

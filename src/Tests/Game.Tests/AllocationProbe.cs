namespace Game.Tests;

/// <summary>
/// The one way the allocation tests count (CLAUDE.md rule 5). A raw <c>GC.GetAllocatedBytesForCurrentThread()</c> beside a
/// background GC of another test adds a few KB to the same work now and then (measured: 2 rounds in 300 with 4.7 and 8.1 KB for
/// a loop that allocates nothing, with a GC forced beside it; inside a no GC region: 0 in 100 rounds), so a test using it fails
/// once in a while and passes when it is run again. A real allocation on each call is in every round: nothing is lost.
/// </summary>
internal static class AllocationProbe
{
    private const long NO_GC_BUDGET = 256 * 1024 * 1024; // what the whole process may allocate while one count runs

    private static readonly object Gate = new();

    /// <summary>
    /// Bytes <paramref name="run"/> allocates on this thread, counted inside a no GC region. S1-101: a background GC
    /// running beside the count (the full suite's other tests fill gen2) made GetAllocatedBytesForCurrentThread add
    /// a few KB to the same 2000 mob moves (91-105 KB instead of 80 000 B with background GCs forced beside it;
    /// blocking GCs, even 400 per count, add nothing). Starting the region waits for a background GC in progress,
    /// and none starts inside it. If the other tests allocate past the budget a GC ends the region: counted again.
    /// When no count kept its region, the lowest one is the answer: a GC only ever adds. So <paramref name="run"/> may run up to
    /// <paramref name="attempts"/> times, and what it allocates only now and then (a list that grows, a first use) can be missed then: warm it up
    /// before, and let it do enough work for the rare one to come in every run.
    /// </summary>
    internal static long Bytes(Action run, int attempts = 10)
    {
        // one region at a time in the process: the test classes run in parallel and starting a second one throws
        lock (Gate)
        {
            var lowest = long.MaxValue;
            for (var attempt = 0; attempt < attempts; attempt++)
            {
                var started = StartRegion();
                bool held;
                try
                {
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    run();
                    lowest = Math.Min(lowest, GC.GetAllocatedBytesForCurrentThread() - before);
                }
                finally
                {
                    // also when run throws: a region left open makes every later start throw
                    held = EndRegion() && started;
                }

                if (held) break;
            }

            return lowest;
        }
    }

    /// <summary>For the test of the probe: a region that is on when the next count begins</summary>
    internal static void LeaveARegionOpen()
    {
        lock (Gate) StartRegion();
    }

    /// <summary>False when there is no region: no memory for it, or the runtime still holds the last one (seen in CI), which is then ended</summary>
    private static bool StartRegion()
    {
        try
        {
            return GC.TryStartNoGCRegion(NO_GC_BUDGET);
        }
        catch (InvalidOperationException)
        {
            EndRegion();
            return false;
        }
    }

    /// <summary>
    /// Ends the region; false if a GC ended it first. Always asked: whether one is on cannot be known before, since a GC of another
    /// test or the budget running out can end it at any moment.
    /// </summary>
    private static bool EndRegion()
    {
        try
        {
            GC.EndNoGCRegion();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false; // ended by a GC, or never started
        }
    }
}

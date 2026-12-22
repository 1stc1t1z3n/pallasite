using System.Runtime;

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

    /// <summary>
    /// Bytes <paramref name="run"/> allocates on this thread, counted inside a no GC region. S1-101: a background GC
    /// running beside the count (the full suite's other tests fill gen2) made GetAllocatedBytesForCurrentThread add
    /// a few KB to the same 2000 mob moves (91-105 KB instead of 80 000 B with background GCs forced beside it;
    /// blocking GCs, even 400 per count, add nothing). Starting the region waits for a background GC in progress,
    /// and none starts inside it. If the other tests allocate past the budget a GC ends the region: counted again.
    /// </summary>
    internal static long Bytes(Action run, int attempts = 5)
    {
        // one region at a time in the process: the test classes run in parallel and starting a second one throws
        lock (Gate) return Count(run, attempts);
    }

    private static readonly object Gate = new();

    private static long Count(Action run, int attempts)
    {
        for (var attempt = 1;; attempt++)
        {
            var started = GC.TryStartNoGCRegion(NO_GC_BUDGET);
            long allocated;
            bool held;
            try
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                run();
                allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            }
            finally
            {
                // also when run throws: a region left open makes every later TryStartNoGCRegion throw
                held = EndRegion() && started;
            }

            if (held)
            {
                return allocated;
            }

            if (attempt == attempts)
            {
                throw new InvalidOperationException($"a GC came in all {attempts} counts: no exact count");
            }
        }
    }

    /// <summary>
    /// Ends the region; false if a GC ended it first. Checking the latency mode before is not enough: a GC.Collect
    /// of another test or the budget running out can end it between the check and EndNoGCRegion, which then throws.
    /// </summary>
    private static bool EndRegion()
    {
        if (GCSettings.LatencyMode != GCLatencyMode.NoGCRegion)
        {
            return false;
        }

        try
        {
            GC.EndNoGCRegion();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false; // ended by a GC since the check: lost
        }
    }
}

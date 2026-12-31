// Never part of a build of ours: check-blocking-waits.sh puts it in each project of the tick and builds that project.
// The build has to refuse the lines marked REFUSED, and no other (docs/decisions/ADR-012-no-blocking-waits.md).
namespace Pallasite;

internal static class BlockingWaits
{
    private static Task OneAsync(Task t) => t;
    private static Task<int> TwoAsync(Task<int> t) => t;

    // in a method that returns no task
    internal static void Wait(Task t) => t.Wait(); // REFUSED
    internal static bool WaitFor(Task t) => t.Wait(100); // REFUSED
    internal static void WaitCall(Task t) => OneAsync(t).Wait(CancellationToken.None); // REFUSED
    internal static void WaitMaybe(Task? t) => t?.Wait(); // REFUSED
    internal static void All(Task t) => Task.WaitAll(t, t); // REFUSED
    internal static bool AllFor(Task t) => Task.WaitAll([t], 100); // REFUSED
    internal static int Any(Task t) => Task.WaitAny(t, t); // REFUSED
    internal static int Result(Task<int> t) => t.Result; // REFUSED
    internal static int ResultCall(Task<int> t) => TwoAsync(t).Result; // REFUSED
    internal static int ResultValue(ValueTask<int> t) => t.Result; // REFUSED
    internal static void Get(Task t) => t.GetAwaiter().GetResult(); // REFUSED
    internal static int GetOf(Task<int> t) => t.GetAwaiter().GetResult(); // REFUSED
    internal static void GetValue(ValueTask t) => t.GetAwaiter().GetResult(); // REFUSED
    internal static int GetValueOf(ValueTask<int> t) => t.GetAwaiter().GetResult(); // REFUSED
    internal static void GetConfigured(Task t) => t.ConfigureAwait(false).GetAwaiter().GetResult(); // REFUSED
    internal static int GetConfiguredValue(ValueTask<int> t) => t.ConfigureAwait(false).GetAwaiter().GetResult(); // REFUSED
    internal static int Property => TwoAsync(Task.FromResult(1)).Result; // REFUSED
    internal static Func<int> Lambda(Task<int> t) => () => t.Result; // REFUSED

    // a look at the task the rule does not take for "finished"
    internal static int Ternary(Task<int> t) => t.IsCompletedSuccessfully ? t.Result : 0; // REFUSED
    internal static int NotYet(Task<int> t) { if (!t.IsCompleted) return t.Result; return 0; } // REFUSED
    internal static int Other(Task<int> t, Task<int> u) { if (t.IsCompleted) return u.Result; return 0; } // REFUSED

    // in a method that returns a task
    internal static Task Plain(Task t) { t.Wait(); return t; } // REFUSED
    internal static Task<int> PlainResult(Task<int> t) { var x = TwoAsync(t).Result; return Task.FromResult(x); } // REFUSED
    internal static async Task WaitAsync(Task t) { await Task.Yield(); t.Wait(); } // REFUSED
    internal static async Task AllAsync(Task t) { await Task.Yield(); Task.WaitAll(t, t); } // REFUSED
    internal static async Task AnyAsync(Task t) { await Task.Yield(); Task.WaitAny(t, t); } // REFUSED
    internal static async Task<int> ResultAsync(Task<int> t) { await Task.Yield(); return t.Result; } // REFUSED
    internal static async Task<int> ResultValueAsync(ValueTask<int> t) { await Task.Yield(); return t.Result; } // REFUSED
    internal static async Task GetAsync(Task t) { await Task.Yield(); t.GetAwaiter().GetResult(); } // REFUSED
    internal static async Task GetValueAsync(ValueTask t) { await Task.Yield(); t.GetAwaiter().GetResult(); } // REFUSED
    internal static async Task GetConfiguredAsync(Task t) { await Task.Yield(); t.ConfigureAwait(false).GetAwaiter().GetResult(); } // REFUSED

    // finished too, but in an async method the wait is an await, which costs nothing then
    internal static async Task<int> AwaitedAsync(Task<int> t) { await Task.WhenAll(t); return t.Result; } // REFUSED
    internal static async Task<int> FinishedAsync(Task<int> t) { await Task.Yield(); if (t.IsCompletedSuccessfully) return t.Result; return 0; } // REFUSED

    // a task known to be finished
    internal static int Finished(Task<int> t) { if (t.IsCompletedSuccessfully) return t.Result; return 0; }
    internal static bool FinishedOr(Task<int> t) { if (!t.IsCompletedSuccessfully || t.Result == 0) return false; return true; }

    // a try that never waits
    internal static bool Try(SemaphoreSlim s) => s.Wait(0);

    internal static int Reasoned(Task<int> t)
    {
#pragma warning disable VSTHRD002 // start-up: the tick does not run yet
        return t.Result;
#pragma warning restore VSTHRD002
    }

    // waits the rules do not see: the review looks for them. Mark a line once a newer version of the rules refuses it
    private static readonly int Field = TwoAsync(Task.FromResult(1)).Result;
    internal static int? ResultMaybe(Task<int>? t) => t?.Result + Field;
    internal static bool Pattern(Task<int> t) => t is { Result: 1 };
    internal static Action Group(Task t) => t.Wait;
}

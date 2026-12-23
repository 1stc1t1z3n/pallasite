namespace Pallasite.Game.Dungeons;

/// <summary>The tries that the server makes by itself to give a prize that waits: a claim that fails (or throws) is tried again, but not for ever. The guard still gives it</summary>
internal sealed class ClaimBudget(int tries)
{
    public int Failures { get; private set; }

    public bool Exhausted => Failures >= tries;

    /// <summary>Runs the claim unless the tries are used. True when this failure used the last one</summary>
    public async Task<bool> RunAsync(Func<Task<bool>> claim, Action<Exception> onThrow)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentNullException.ThrowIfNull(onThrow);
        if (Exhausted) return false;
        var failed = false;
        try
        {
            failed = await claim();
        }
#pragma warning disable CA1031 // any failure of the claim is counted: the exception is the caller's to log
        catch (Exception e)
#pragma warning restore CA1031
        {
            failed = true;
            onThrow(e);
        }

        if (failed) Failures++;
        return failed && Exhausted;
    }
}

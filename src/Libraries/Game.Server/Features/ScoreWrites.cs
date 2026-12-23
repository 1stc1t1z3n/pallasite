using System.Collections.Concurrent;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Pallasite.Game.Features;

/// <summary>
/// The writes of the scores that are on their way (<see cref="Scores"/>). A server that stops waits for them (at most <see cref="Limit"/>): the
/// result of a match that ended just before is not lost. It stops after the game server, which is registered later, so the last tick is over
/// and no result comes after it
/// </summary>
internal sealed class ScoreWrites(ILogger<ScoreWrites> logger) : IHostedService
{
    internal static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);
    private readonly ConcurrentDictionary<Task, byte> _open = new();

    internal int Open => _open.Count;

    /// <summary>Counts a write while it runs and gives its answer</summary>
    public async Task<T> TrackAsync<T>(Task<T> write)
    {
        _open[write] = 0;
        try
        {
#pragma warning disable VSTHRD003 // the write was started by the caller in the same call
            return await write.ConfigureAwait(false);
#pragma warning restore VSTHRD003
        }
        finally
        {
            _open.TryRemove(write, out _);
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var pending = _open.Keys.ToArray();
        if (pending.Length == 0) return;
        try
        {
            await Task.WhenAll(pending).WaitAsync(Limit, cancellationToken);
        }
#pragma warning disable CA1031 // a write that failed was logged by its own owner; the stop goes on
        catch (Exception e)
        {
            logger.LogWarning(e, "{Count} score write(s) did not finish before the stop", pending.Length);
        }
#pragma warning restore CA1031
    }
}

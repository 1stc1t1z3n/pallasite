using Microsoft.Extensions.Logging;

namespace Pallasite.Game;

/// <summary>How many lines of the other processes this one takes in a second (<see cref="Extensions.ChatOptions.RemoteLinesPerSecond"/>), for one kind of line</summary>
// ponytail: one window of a second for all processes; a count for each sender if one should not starve another
internal sealed class RemoteLineLimit(int limit, TimeProvider time, ILogger? logger, string what)
{
    private static readonly TimeSpan DropLogEvery = TimeSpan.FromSeconds(10);
    private readonly Lock _received = new();
    private long _second = time.GetTimestamp();
    private long? _droppedSaidAt;
    private int _inSecond;
    private int _dropped;

    /// <summary>Counts one; false when it is over the limit and is dropped</summary>
    public bool Take()
    {
        if (limit <= 0) return true;

        lock (_received)
        {
            var now = time.GetTimestamp();
            if (time.GetElapsedTime(_second, now) >= TimeSpan.FromSeconds(1)) (_second, _inSecond) = (now, 0);
            if (_inSecond < limit)
            {
                _inSecond++;
                return true;
            }

            _dropped++;
            if (_droppedSaidAt is not { } said || time.GetElapsedTime(said, now) >= DropLogEvery)
            {
                logger?.LogWarning("Dropped {Count} {What} of other processes: more than {Limit} a second", _dropped, what, limit);
                (_droppedSaidAt, _dropped) = (now, 0);
            }

            return false;
        }
    }
}

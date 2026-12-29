using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Pallasite.API;

namespace Pallasite.Game.Channels;

/// <summary>
/// Takes a lease of the cache at the start. One held by another process is waited out: that of a process that died runs out by itself, that of
/// a living one is renewed, and then the answer is no as soon as that is seen
/// </summary>
internal static class Leases
{
    public static async Task<bool> TakeAsync(IRedisStore store, string key, object value, TimeSpan ttl, ILogger logger, CancellationToken stop)
    {
        if (await store.SetIfAbsentAsync(key, value, ttl)) return true; // a free lease costs nothing

        var every = TimeSpan.FromSeconds(Math.Min(1, ttl.TotalSeconds / 4));
        var atMost = ttl + 2 * every;
        logger.LogWarning("The lease {Key} is held by another process: waiting for it to run out, {Seconds:0} s at most", key, atMost.TotalSeconds);
        var waited = Stopwatch.StartNew();
        var left = await store.TimeToLiveAsync(key);
        while (waited.Elapsed < atMost)
        {
            await Task.Delay(every, stop);
            if (await store.SetIfAbsentAsync(key, value, ttl))
            {
                logger.LogWarning("The lease {Key} ran out and is this process's, after {Seconds:0.0} s", key, waited.Elapsed.TotalSeconds);
                return true;
            }

            var now = await store.TimeToLiveAsync(key);
            if (now > left) break; // it grew: renewed, so somebody alive holds it
            left = now;
        }

        logger.LogWarning("The lease {Key} is still held, after {Seconds:0.0} s: the process that has it is alive", key, waited.Elapsed.TotalSeconds);
        return false;
    }
}

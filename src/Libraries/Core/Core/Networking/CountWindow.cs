using System.Globalization;
using Pallasite.API;

namespace Pallasite.Core.Networking;

/// <summary>
/// "At most so many in this time", counted in the shared cache. The windows are fixed (the hour from 10:00 to 11:00, in UTC) and the number of the
/// window is in the key, so the count starts over by itself. <see cref="IRedisStore.IncrAsync(string, TimeSpan)"/> alone is no window: it sets
/// the expiry again at each call, so a counter in steady use never ends, and one that is over its limit stays so for as long as somebody tries.
/// Fixed windows let up to twice the limit through around the turn of one: a limit against abuse can take that.
/// </summary>
public static class CountWindow
{
    /// <summary>Where the count of the window of now is</summary>
    public static string Key(string name, TimeSpan window, DateTimeOffset now) =>
        string.Create(CultureInfo.InvariantCulture, $"{name}:{(long)window.TotalSeconds}s:{now.UtcTicks / window.Ticks}");

    /// <summary>Counts one more in the window of now; how many there are, with this one</summary>
    public static ValueTask<long> CountAsync(IRedisStore store, string name, TimeSpan window, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(store);
        return store.IncrAsync(Key(name, window, now), window + TimeSpan.FromMinutes(1)); // the clocks of two processes are not the same
    }
}

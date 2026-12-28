using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Pallasite;

/// <summary>
/// The cache of <see cref="IOptionsMonitor{TOptions}"/> that keeps the last values that could be read. A reload with a value that is refused
/// throws from the monitor's own callback, on the thread that reloads, and then from every read: here it is logged and the values before it
/// stay. The first read still throws, so a server does not start with a bad value.
/// </summary>
public sealed class LastValidOptionsCache<TOptions>(ILogger<LastValidOptionsCache<TOptions>> logger) : OptionsCache<TOptions>
    where TOptions : class
{
    private readonly ConcurrentDictionary<string, TOptions> _last = new(StringComparer.Ordinal);

    public override TOptions GetOrAdd(string? name, Func<TOptions> createOptions)
    {
        ArgumentNullException.ThrowIfNull(createOptions);
        var key = name ?? Options.DefaultName;
        return base.GetOrAdd(name, () =>
        {
            try
            {
                return _last[key] = createOptions();
            }
            catch (Exception e) when (_last.TryGetValue(key, out var kept))
            {
                logger.LogError(e, "Configuration reload refused, {Options} keeps the values before it: {Reason}", typeof(TOptions).Name, e.Message);
                return kept;
            }
        });
    }
}

public static class LastValidOptionsExtensions
{
    /// <summary>The monitor of <typeparamref name="TOptions"/> keeps the last values that could be read (<see cref="LastValidOptionsCache{TOptions}"/>)</summary>
    public static IServiceCollection KeepLastValidOptions<TOptions>(this IServiceCollection services) where TOptions : class =>
        services.AddLogging() // the cache logs a refused reload; adds only what is missing
            .AddSingleton<IOptionsMonitorCache<TOptions>, LastValidOptionsCache<TOptions>>();
}

using System.Collections.Concurrent;
using System.Text.RegularExpressions;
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
                // not the exception: its text, and what it wraps, may carry the refused value
                logger.LogError("Configuration reload refused, {Options} keeps the values before it: {Reason}", typeof(TOptions).Name,
                    LastValidOptionsExtensions.Reason(e));
                return kept;
            }
        });
    }
}

public static partial class LastValidOptionsExtensions
{
    /// <summary>What was wrong, never the value that was refused: it may be anything somebody typed</summary>
    internal static string Reason(Exception e) => e switch
    {
        OptionsValidationException refused => string.Join("; ", refused.Failures),
        _ when UnreadKey().Match(e.Message) is { Success: true } unread => $"the value at {unread.Groups[1].Value} cannot be read",
        _ => e.GetType().Name,
    };

    // the end of the binder's message: "... at 'Section:Key' to type 'System.Int32'."
    [GeneratedRegex(@" at '([^']*)' to type '[^']*'\.?$")]
    private static partial Regex UnreadKey();

    /// <summary>The monitor of <typeparamref name="TOptions"/> keeps the last values that could be read (<see cref="LastValidOptionsCache{TOptions}"/>)</summary>
    public static IServiceCollection KeepLastValidOptions<TOptions>(this IServiceCollection services) where TOptions : class =>
        services.AddLogging() // the cache logs a refused reload; adds only what is missing
            .AddSingleton<IOptionsMonitorCache<TOptions>, LastValidOptionsCache<TOptions>>();
}

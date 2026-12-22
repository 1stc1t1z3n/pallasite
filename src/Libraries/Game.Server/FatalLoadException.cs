using Microsoft.Extensions.Hosting;

namespace Pallasite.Game;

/// <summary>
/// A loadable that cannot do without its data (the experience table): <see cref="GameServer"/> does not swallow it like the
/// other loading errors, so the server stops at the start and the message says what is wrong
/// </summary>
public sealed class FatalLoadException(string message) : Exception(message)
{
    /// <summary>The exit code of a server that stopped because its data is wrong (the configuration error of sysexits.h)</summary>
    public const int ExitCode = 78;

    /// <summary>
    /// Runs the host. If it stops for a <see cref="FatalLoadException"/>, the last thing written is one line with the message
    /// (not a stack trace) and the result is <see cref="ExitCode"/>; a clean stop is 0. Any other failure is thrown as before.
    /// </summary>
    public static async Task<int> RunAsync(IHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        try
        {
            await host.RunAsync().ConfigureAwait(false);
            return 0;
        }
        catch (Exception e) when (Find(e) is { } fatal)
        {
            await Console.Error.WriteLineAsync($"The server did not start: {fatal.Message}").ConfigureAwait(false);
            return ExitCode;
        }
    }

    internal static FatalLoadException? Find(Exception e) => e switch
    {
        FatalLoadException f => f,
        AggregateException a => a.InnerExceptions.Select(Find).FirstOrDefault(x => x is not null),
        _ => e.InnerException is null ? null : Find(e.InnerException)
    };
}

using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API.Extensions;

namespace Pallasite;

/// <summary>A server that cannot start, and why, in one line: what <see cref="RunAsync"/> writes before it ends with <see cref="ExitCode"/></summary>
public class ServerStartException(string message, Exception? cause = null) : Exception(message, cause)
{
    /// <summary>The exit code of a server that does not start for its configuration or its data (the configuration error of sysexits.h)</summary>
    public const int ExitCode = 78;

    public static ServerStartException PortNotFree(IPAddress address, ushort port, SocketException cause)
    {
        ArgumentNullException.ThrowIfNull(cause);
        var advice = cause.SocketErrorCode == SocketError.AddressAlreadyInUse ? ". Is a server already running? Stop it, or give this one another port" : "";
        return new($"the port {port} on {address} cannot be used ({cause.Message}){advice}", cause);
    }

    /// <summary>
    /// Asked before the database is touched: every settings class can be read, and each of these servers can have its port. The port is bound and given back at once, without listening,
    /// so no client gets in; it is taken for good when the server is ready, and a port taken in between is the same error
    /// </summary>
    public static void EnsurePortsFree(IServiceProvider services, params string[] modes)
    {
        ArgumentNullException.ThrowIfNull(modes);
        using var scope = services.CreateScope();
        OptionsExtensions.ReadBoundSettings(scope.ServiceProvider);
        var options = scope.ServiceProvider.GetRequiredService<IOptionsSnapshot<HostingOptions>>();
        foreach (var mode in modes)
        {
            var hosting = options.Get(mode);
            var address = hosting.ListenAddress;
            try
            {
                using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
                socket.Bind(new IPEndPoint(address, hosting.Port));
            }
            catch (SocketException e)
            {
                throw PortNotFree(address, hosting.Port, e);
            }
        }
    }

    /// <summary>
    /// Runs the start and the life of a server. If it stops for a <see cref="ServerStartException"/>, the last thing written is one line with the
    /// message (not a stack trace) and the result is <see cref="ExitCode"/>; a clean stop is 0. Any other failure is thrown as before.
    /// </summary>
    public static async Task<int> RunAsync(Func<Task> server)
    {
        ArgumentNullException.ThrowIfNull(server);
        try
        {
            await server().ConfigureAwait(false);
            return 0;
        }
        catch (Exception e) when (Find(e) is { } fatal)
        {
            await Console.Error.WriteLineAsync($"The server did not start: {fatal.Message}").ConfigureAwait(false);
            return ExitCode;
        }
        catch (Exception e) when (Refused(e) is { Count: > 0 } faults)
        {
            // the options validation at the start: one line for each fault
            foreach (var fault in faults) await Console.Error.WriteLineAsync($"The server did not start: {fault}").ConfigureAwait(false);
            return ExitCode;
        }
    }

    private static List<string> Refused(Exception e) => e switch
    {
        OptionsValidationException refused => [.. refused.Failures],
        AggregateException several => [.. several.InnerExceptions.SelectMany(Refused)],
        _ => []
    };

    /// <summary>The one inside, however deep it is wrapped</summary>
    public static ServerStartException? Find(Exception e) => e switch
    {
        ServerStartException f => f,
        AggregateException a => a.InnerExceptions.Select(Find).FirstOrDefault(x => x is not null),
        _ => e.InnerException is null ? null : Find(e.InnerException)
    };
}

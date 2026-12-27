using System.Diagnostics;
using System.Globalization;
using Docker.DotNet.Models;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using DotNet.Testcontainers.Containers;

namespace Pallasite.Tests;

/// <summary>
/// Linked into every test project that starts Testcontainers. Test containers must not open a Windows Firewall
/// prompt: nothing may listen outside 127.0.0.1.
/// </summary>
internal static class LoopbackContainers
{
    /// <summary>The test process that started the container: "host/pid/start ticks"</summary>
    internal const string OWNER_LABEL = "pallasite.tests.owner";

    internal static readonly string Owner = OwnerOf(Process.GetCurrentProcess());

    /// <summary>
    /// MySQL without the kernel's native AIO: each MySQL takes thousands of the Docker VM's AIO contexts
    /// (fs.aio-max-nr, 65536), and with a few test processes left running a new one died at startup
    /// ("io_setup() failed with EAGAIN"). The tests do not measure I/O.
    /// </summary>
    internal const string MysqlNoNativeAio = "--innodb-use-native-aio=0";

    private static readonly Lazy<bool> Cleanup = new(() =>
    {
        RemoveContainers(IsOrphan);
        // a process ended by SIGTERM/SIGINT does not dispose the fixtures; a killed one is swept by the next run
        AppDomain.CurrentDomain.ProcessExit += (_, _) => RemoveContainers(x => x == Owner);
        return true;
    });

    /// <summary>
    /// Publishes the ports only on 127.0.0.1 and starts no Ryuk container (it listens on every interface). Without
    /// Ryuk, whoever starts the container must dispose it (DisposeAsync removes it). Not AutoRemove: a container that
    /// dies at once would take its log with it (<see cref="StartWithLogAsync"/>);
    /// a test process that dies before it does leaves the container running, so each container is labelled with its
    /// process (<see cref="OWNER_LABEL"/>), removed when that process exits, and removed by the next test process if
    /// its own died first.
    /// </summary>
    public static TBuilder OnLoopbackOnly<TBuilder, TContainer, TConfiguration>(
        this ContainerBuilder<TBuilder, TContainer, TConfiguration> builder)
        where TBuilder : ContainerBuilder<TBuilder, TContainer, TConfiguration>
        where TContainer : IContainer
        where TConfiguration : IContainerConfiguration
    {
        ArgumentNullException.ThrowIfNull(builder);
        _ = Cleanup.Value;
        return builder
            .WithLabel(OWNER_LABEL, Owner)
            .WithCleanUp(false)
            .WithCreateParameterModifier(parameters =>
            {
                foreach (var binding in parameters.HostConfig!.PortBindings!.Values.SelectMany(x => x))
                {
                    binding.HostIP = "127.0.0.1";
                }
            });
    }

    private const int StartTries = 3;

    /// <summary>
    /// Starts the container; when it does not start, throws with the reason and its log (a MySQL out of kernel AIO only says so
    /// there, a few seconds after it started) and removes it. When the image did not come (the registry answers 502 now and
    /// then) there is no container and no log: it is asked for again.
    /// </summary>
    public static async Task StartWithLogAsync(this IContainer container, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(container);
        for (var attempt = 1;; attempt++)
        {
            try
            {
                await container.StartAsync(cancellationToken);
                return;
            }
            catch (Exception e) when (e is not OperationCanceledException and not DockerUnavailableException)
            {
                var created = IsCreated(container);
                if (!created && attempt < StartTries)
                {
                    await Task.Delay(TimeSpan.FromSeconds(attempt), cancellationToken);
                    continue;
                }

                var log = created ? await LogOfTheEndedAsync(container, e) : "(no log: the container was never created)";
                await container.DisposeAsync();
                throw new InvalidOperationException($"The {container.Image.FullName} container did not start: {e.Message}\nIts log:\n{log}", e);
            }
        }
    }

    private static bool IsCreated(IContainer container)
    {
        try
        {
            _ = container.Id;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// The start can fail while the container is still ending (a command in it is refused), before its last lines are in the log: Docker
    /// says when it has ended. One that was only too slow (a timeout) still runs, and its log is read as it is.
    /// </summary>
    private static async Task<string> LogOfTheEndedAsync(IContainer container, Exception failure)
    {
        try
        {
            if (failure is not TimeoutException)
            {
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10)); // it may be alive after all
                try
                {
                    await container.GetExitCodeAsync(limit.Token);
                }
                catch (OperationCanceledException)
                {
                    // read what there is
                }
            }

            var (stdout, stderr) = await container.GetLogsAsync(ct: CancellationToken.None);
            return stdout + stderr;
        }
        catch (Exception)
        {
            return "(no log: the container is gone)";
        }
    }

    /// <summary>
    /// Whether the process that started a container is gone. Containers of another machine (a shared Docker) and of
    /// processes this one may not inspect are left alone.
    /// </summary>
    internal static bool IsOrphan(string owner)
    {
        var parts = owner.Split('/');
        if (parts.Length != 3 || parts[0] != Environment.MachineName ||
            !int.TryParse(parts[1], CultureInfo.InvariantCulture, out var pid) ||
            !long.TryParse(parts[2], CultureInfo.InvariantCulture, out var started))
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById(pid);
            // the pid was reused. Not an exact match: on Linux StartTime is computed from the uptime on each read
            // and moves by milliseconds, so a live process would look reused and lose its containers
            return Math.Abs(StartOf(process) - started) > TimeSpan.TicksPerSecond;
        }
        catch (ArgumentException)
        {
            return true; // no such process
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false; // it exists, but its start time cannot be read
        }
    }

    private static string OwnerOf(Process process) => $"{Environment.MachineName}/{process.Id}/{StartOf(process)}";

    private static long StartOf(Process process) => process.StartTime.ToUniversalTime().Ticks;

    // the builder methods and ProcessExit cannot await; on the thread pool there is no context to deadlock on
#pragma warning disable VSTHRD002
    private static void RemoveContainers(Func<string, bool> owner) =>
        Task.Run(() => RemoveContainersAsync(owner)).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002

    private static async Task RemoveContainersAsync(Func<string, bool> owner)
    {
        try
        {
            using var client = TestcontainersSettings.OS.DockerEndpointAuthConfig
                .GetDockerClientBuilder(Guid.Empty).Build();
            var containers = await client.Containers.ListContainersAsync(new ContainersListParameters
            {
                All = true,
                Filters = new Dictionary<string, IDictionary<string, bool>>
                {
                    ["label"] = new Dictionary<string, bool> { [OWNER_LABEL] = true },
                },
            });
            foreach (var container in containers.Where(x => owner(x.Labels[OWNER_LABEL])))
            {
                await client.Containers.RemoveContainerAsync(container.ID,
                    new ContainerRemoveParameters { Force = true });
            }
        }
        catch (Exception)
        {
            // best effort: without Docker the tests that need it skip or fail on their own
        }
    }
}

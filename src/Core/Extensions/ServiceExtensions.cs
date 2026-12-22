using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.PluginTypes;
using Pallasite.Networking;
using Serilog;
using Serilog.Events;

namespace Pallasite.Extensions;

public static class ServiceExtensions
{
    private const string MESSAGE_TEMPLATE = "[{Timestamp:HH:mm:ss.fff}][{Level:u3}]{Message:lj} " +
                                            "{NewLine:1}{Exception:1}";

    /// <summary>
    /// Used to register a packet provider per application type.
    /// The application types might have duplicate packet definitions (by header) but they still might be handled
    /// differently. Thus multiple packet providers may be registered if necessary with each registered as a keyed
    /// service.
    /// </summary>
    /// <param name="services"></param>
    /// <param name="mode"></param>
    /// <param name="direction">Packets the reader accepts: the server reads <see cref="EDirection.INCOMING"/>,
    /// the headless client reads <see cref="EDirection.OUTGOING"/></param>
    /// <typeparam name="T"></typeparam>
    /// <returns></returns>
    public static IServiceCollection AddPacketProvider<T>(this IServiceCollection services, string mode,
        EDirection direction = EDirection.INCOMING)
        where T : class, IPacketLocationProvider
    {
        services.AddKeyedSingleton<IPacketLocationProvider, T>(mode);
        services.AddKeyedSingleton<IPacketReader, PacketReader>(mode);
        services.AddKeyedSingleton<IPacketManager>(mode, (provider, key) =>
        {
            var packetLocationProvider = provider.GetRequiredKeyedService<IPacketLocationProvider>(key);
            var assemblies = packetLocationProvider.GetPacketAssemblies();
            var assemblyTypes = assemblies.SelectMany(x => x.DefinedTypes).ToArray();
            var packetTypes = packetLocationProvider.GetPacketTypes(direction);
            var handlerTypes = assemblyTypes
                .Where(x =>
                    x.IsAssignableTo(typeof(IPacketHandler)) &&
                    x is { IsClass: true, IsAbstract: false, IsInterface: false })
                .OrderBy(x => x.FullName)
                .ToArray();
            var logger = provider.GetRequiredService<ILogger<IPacketHandler>>();
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.LogDebug(
                    "Found {Count:d} packet types:\n{PacketTypes}", packetTypes.Count,
                    packetTypes.Select(x => x.FullName));
                logger.LogDebug(
                    "Found {Count:d} packet handler types:\n{PacketHandlerTypes}", handlerTypes.Length,
                    handlerTypes.Select(x => x.FullName));
            }

            // the original client's packets we do not define yet are skipped by the server (SEC-04)
            return new PacketManager(provider.GetRequiredService<ILogger<PacketManager>>(), packetTypes, handlerTypes,
                direction == EDirection.INCOMING ? OriginalClientPackets.Sizes : null);
        });
        return services;
    }

    /// <summary>
    /// Services required by Auth & Game
    /// </summary>
    public static IServiceCollection AddCoreServices(this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        services.AddCustomLogging(configuration);
        services.AddSingleton(_ => TimeProvider.System);
        services.AddSingleton<ServerClock>();

        return services;
    }

    private static IServiceCollection AddCustomLogging(this IServiceCollection services, IConfiguration configuration)
    {
        var config = new LoggerConfiguration();

        // add minimum log level for the instances
        config.MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", LogEventLevel.Warning);

        // add destructuring for entities
        config.Destructure.ToMaximumDepth(4)
            .Destructure.ToMaximumCollectionCount(10)
            .Destructure.ToMaximumStringLength(100);

        // add environment variable
        config.Enrich.WithEnvironmentUserName()
            .Enrich.WithMachineName();

        // add process information
        config.Enrich.WithProcessId()
            .Enrich.WithProcessName();

        // add assembly information
        // TODO: uncomment if needed
        /* config.Enrich.WithAssemblyName() // {AssemblyName}
            .Enrich.WithAssemblyVersion(true) // {AssemblyVersion}
            .Enrich.WithAssemblyInformationalVersion(); */

        // add exception information
        config.Enrich.WithExceptionData();

        // sink to console
        config.WriteTo.Console(outputTemplate: MESSAGE_TEMPLATE);

        // sink to files
        var files = configuration.GetSection(LogFileOptions.Section).Get<LogFileOptions>() ?? new();
        if (files.KeepDays > 0) AddFiles(config, Path.GetFullPath(files.Folder), files);

        config.ReadFrom.Configuration(configuration);

        // finally, create the logger
        services.AddLogging(x =>
        {
            x.ClearProviders();
            x.AddSerilog(config.CreateLogger(), dispose: true); // the last lines are still in memory when the host stops
        });
        return services;
    }

    /// <summary>
    /// A file a day, and another one when it is full: a single file with a size limit stops writing at the limit, and what happens after it is lost. A
    /// file goes when its day is older than <see cref="LogFileOptions.KeepDays"/>, because lines can have addresses of players.
    /// </summary>
    internal static LoggerConfiguration AddFiles(LoggerConfiguration config, string folder, LogFileOptions options)
    {
        // the one of the versions that had a single file: the rolling never looks at it
        var single = new FileInfo(Path.Combine(folder, "api.log"));
        if (single.Exists && single.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-options.KeepDays)) single.Delete();
        return config.WriteTo.File(Path.Combine(folder, "api-.log"),
            rollingInterval: RollingInterval.Day,
            fileSizeLimitBytes: Math.Max(1, options.MaxFileMegabytes) * 1024L * 1024,
            rollOnFileSizeLimit: true,
            retainedFileTimeLimit: TimeSpan.FromDays(options.KeepDays),
            // of all the days: a flood of lines fills this and not the disk of the database
            retainedFileCountLimit: Math.Max(1, options.MaxFiles),
            buffered: true,
            flushToDiskInterval: TimeSpan.FromSeconds(1), // a crash loses a second and not a buffer
            outputTemplate: MESSAGE_TEMPLATE);
    }
}
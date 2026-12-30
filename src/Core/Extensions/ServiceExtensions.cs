using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Extensions;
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
        services.AddOptions<PacketBufferSettings>().BindOptions(""); // the reader reads it at the first connection: refused at the start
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
                .ToArray<Type>();
            // last, so they win over the placeholders of the core: the packet manager takes the last handler
            handlerTypes = [.. handlerTypes, .. packetLocationProvider.GetFeatureHandlers()];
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

    private sealed class PacketBufferSettings
    {
        public int? BufferSize { get; set; }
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
        var files = new LogFileOptions();
        configuration.GetSection(LogFileOptions.Section).BindOptions(files);
        if (files.KeepDays > 0) LogFiles.AddTo(config, Path.GetFullPath(files.Folder), files, MESSAGE_TEMPLATE);

        config.ReadFrom.Configuration(configuration);

        // finally, create the logger
        var logger = config.CreateLogger();
        if (files.KeepDays > 0) logger.Information("Log files are in {Folder} and kept for {Days} days (LogFiles:KeepDays)", Path.GetFullPath(files.Folder), files.KeepDays);
        else logger.Warning("There are no log files, only the console: LogFiles:KeepDays is {Days}", files.KeepDays);
        services.AddLogging(x =>
        {
            x.ClearProviders();
            x.AddSerilog(logger, dispose: true); // the last lines are still in memory when the host stops
        });
        return services;
    }

}
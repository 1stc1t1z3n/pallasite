using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Extensions;
using Pallasite.API.Features;
using Pallasite.API.PluginTypes;
using Pallasite.Core.Event;

namespace Pallasite.Game.Features;

/// <summary>What one feature brings, as its <see cref="IFeature.Configure"/> said it</summary>
internal sealed class FeatureRegistration(string id, IServiceCollection services) : IFeatureBuilder
{
    public string Id { get; } = id;
    public List<Type> Listeners { get; } = [];
    public List<Type> Commands { get; } = [];
    public List<Type> Quests { get; } = [];
    public List<Type> PacketHandlers { get; } = [];

    public OptionsBuilder<T> AddOptions<T>() where T : class =>
        services.AddOptions<T>().BindOptions($"{FeatureHost.Section}:{Id}");

    public void Add<T>() where T : class
    {
        var id = Id;
        services.AddSingleton<T>(p => ActivatorUtilities.CreateInstance<T>(new FeatureServices(id, p)));
        Listeners.Add(typeof(T));
    }

    public void AddCommand<T>() where T : class => Commands.Add(typeof(T));
    public void AddQuest<T>() where T : class, IQuest => Quests.Add(typeof(T));
    public void AddPacketHandler<T>() where T : class, IPacketHandler => PacketHandlers.Add(typeof(T));
}

public static partial class FeatureExtensions
{
    /// <summary>
    /// Lists a feature (ADR-008): the executable says which ones this server has, <c>Features:{Id}:Enabled</c> which
    /// ones are on
    /// </summary>
    public static IServiceCollection AddFeature<T>(this IServiceCollection services) where T : IFeature
    {
        ArgumentNullException.ThrowIfNull(services);
        var id = T.Id;
        if (!ValidId().IsMatch(id))
            throw new InvalidOperationException($"{typeof(T)}: '{id}' is not a feature id (1 to 32 of a-z 0-9 -)");
        if (services.Any(x => x.ServiceType == typeof(FeatureRegistration) && ((FeatureRegistration)x.ImplementationInstance!).Id == id))
            throw new InvalidOperationException($"{typeof(T)}: the server has a feature '{id}' already");

        var feature = new FeatureRegistration(id, services);
        T.Configure(feature);
        services.AddSingleton(feature);
        return services;
    }

    [GeneratedRegex("^[a-z0-9-]{1,32}$")]
    private static partial Regex ValidId();
}

/// <summary>The features of this server and which are on; starts these</summary>
internal sealed class FeatureHost : IDisposable
{
    public const string Section = "Features";

    /// <summary>A listener that has not come back after this long will not: the world has stopped</summary>
    private static readonly TimeSpan StuckAfter = TimeSpan.FromSeconds(5);

    private readonly IServiceProvider _services;
    private readonly GameEvents _events;
    private readonly ILogger _logger;
    private readonly FeatureRegistration[] _enabled;
    private Timer? _watchdog;

    public FeatureHost(IEnumerable<FeatureRegistration> features, IConfiguration configuration, GameEvents events,
        IServiceProvider services, ILogger<FeatureHost> logger)
    {
        (_services, _events, _logger) = (services, events, logger);
        var all = features.ToArray();
        var section = configuration.GetSection(Section);
        foreach (var child in section.GetChildren())
        {
            // a typo would leave the feature off with nobody told
            if (!all.Any(x => string.Equals(x.Id, child.Key, StringComparison.OrdinalIgnoreCase)))
                throw new FatalLoadException(
                    $"{child.Path}: this server has no such feature (it has: {string.Join(", ", all.Select(x => x.Id))})");
        }

        try
        {
            _enabled = [.. all.Where(x => section.GetValue($"{x.Id}:Enabled", false))];
        }
        catch (InvalidOperationException e)
        {
            throw new FatalLoadException($"{Section}: {e.Message}"); // Enabled is not true or false
        }

        PacketHandlers = CheckedPacketHandlers(typeof(GameServer).Assembly.GetTypes(),
            _enabled.SelectMany(x => x.PacketHandlers.Select(handler => (x.Id, handler))));
    }

    /// <summary>The packet handlers of the features that are on</summary>
    public IReadOnlyCollection<Type> PacketHandlers { get; }

    /// <summary>
    /// A feature takes a packet nobody handles or that has only a placeholder; for anything else the start stops with
    /// both names, instead of the order of the handlers deciding who wins
    /// </summary>
    internal static Type[] CheckedPacketHandlers(IEnumerable<Type> core, IEnumerable<(string Feature, Type Handler)> features)
    {
        var owners = new Dictionary<Type, Type>();
        foreach (var handler in core.Where(x =>
                     x is { IsClass: true, IsAbstract: false } && !x.IsDefined(typeof(PlaceholderHandlerAttribute), inherit: false)))
        {
            foreach (var packet in PacketsOf(handler)) owners.TryAdd(packet, handler);
        }

        var added = new List<Type>();
        foreach (var (feature, handler) in features)
        {
            foreach (var packet in PacketsOf(handler))
            {
                if (!owners.TryAdd(packet, handler))
                    throw new FatalLoadException($"Feature '{feature}': {handler} cannot handle {packet.Name}, {owners[packet]} does");
            }

            added.Add(handler);
        }

        return [.. added];

        static IEnumerable<Type> PacketsOf(Type handler) => handler.GetInterfaces()
            .Where(x => x.IsGenericType && x.IsAssignableTo(typeof(IPacketHandler)))
            .Select(x => x.GenericTypeArguments[0]);
    }

    /// <summary>
    /// Once, after the core has its own commands and quests and before the first connection. A feature that cannot
    /// start stops the server: half a feature is worse than none
    /// </summary>
    public void Start(ICommandManager commands, IQuestManager quests)
    {
        foreach (var feature in _enabled)
        {
            try
            {
                foreach (var command in feature.Commands) commands.Register(command);
                foreach (var quest in feature.Quests) quests.RegisterQuest(quest);
                foreach (var listener in feature.Listeners) _events.Add(feature.Id, _services.GetRequiredService(listener));
            }
            catch (Exception e)
            {
                // the whole of it here; what stops the server is one line, and the exit code of a wrong configuration
                _logger.LogError(e, "Feature {Feature} could not start", feature.Id);
                throw new FatalLoadException($"Feature '{feature.Id}' could not start: {e.Message}");
            }

            _logger.LogInformation("Feature {Feature} is on", feature.Id);
        }

        if (_enabled.Length > 0) _watchdog = new Timer(_ => ReportStuck(StuckAfter), null, StuckAfter, StuckAfter);
    }

    /// <summary>Nothing can stop a listener that loops: at least the log says which one stopped the world</summary>
    internal void ReportStuck(TimeSpan limit)
    {
        if (_events.Stuck(limit) is { } feature)
            _logger.LogCritical("The tick is stopped inside the feature {Feature}: restart the server without it", feature);
    }

    public void Dispose() => _watchdog?.Dispose();
}

internal sealed class GameTimers(EventSystem events) : IGameTimers
{
    public IDisposable Every(TimeSpan period, Action work)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(period, TimeSpan.Zero);
        var id = events.EnqueueEvent(() =>
        {
            work();
            return period;
        }, period, retryAfter: period);
        return new Cancel(events, id);
    }

    private sealed class Cancel(EventSystem events, long id) : IDisposable
    {
        public void Dispose() => events.CancelEvent(id);
    }
}

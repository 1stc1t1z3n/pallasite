using System.Collections.Immutable;
using System.Diagnostics.Metrics;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.Core.Event;
using Pallasite.Core.Networking;
using Pallasite.Extensions;
using Pallasite.Game.Extensions;
using Pallasite.API.Core.Models;
using Pallasite.Networking;

namespace Pallasite.Game;

public class GameServer : ServerBase<GameConnection>, IGameServer
{
    public static readonly Meter Meter = new Meter("Pallasite:Game");

    /// <summary>The server the gauges read: the one running (a test that builds several reads the latest)</summary>
    private static volatile GameServer? _live;

    // once for the process: a gauge is never removed, and one that reads an instance would keep it, with its world, for ever
    static GameServer()
    {
        Meter.CreateObservableGauge("Connections", () => _live?.Connections.Length ?? 0);
        Meter.CreateObservableGauge("Events", () => _live?._events.Count ?? 0, description: "Currently queued events");
        EconomyMeter.Register(Meter);
    }

    /// <summary>Time spent in the fixed updates of one tick, without the sleep (Tools/Pallasite.LoadTest)</summary>
    private readonly Histogram<double> _tickDuration =
        Meter.CreateHistogram<double>("TickDuration", "ms", "Time spent in the fixed updates of one tick");

    private readonly Histogram<double> _tickPeriod =
        Meter.CreateHistogram<double>("TickPeriod", "ms", "Time between the starts of two ticks");

    private readonly Counter<long> _ticksLate =
        Meter.CreateCounter<long>("TicksLate", description: "Ticks that started one or more periods late");

    private readonly ILogger<GameServer> _logger;
    private readonly ICommandManager _commandManager;
    private readonly SimulationThread? _simulation;
    private readonly IWorld _world;
    private readonly EventSystem _events;
    private readonly Quest.QuestTimers? _questTimers;
    private readonly TickStats? _tickStats;
    private readonly Management.ManagementTickQueue? _managementQueue;

    private ServerTimestamp? _lastTick;

    // tick thread only: at most one "Tick failed" a second, with the count of the ones it left out
    private long _lastTickErrorLog;
    private int _suppressedTickErrors;
    private readonly TimeSpan _targetElapsedTime; // Game:TickRate
    private readonly TimeSpan _maxElapsedTime = TimeSpan.FromMilliseconds(500);

    /// <summary>The clients' connections to play: a guild mark connection is nobody's</summary>
    public new ImmutableArray<IGameConnection> Connections =>
        [.. base.Connections.Values.Cast<IGameConnection>().Where(c => c is not GameConnection { Mark: not null })];

    public GameServer(
        [FromKeyedServices(HostingOptions.MODE_GAME)]
        IPacketManager packetManager, ILogger<GameServer> logger,
        IServiceProvider serviceProvider, ServerClock clock,
        ICommandManager commandManager, IWorld world, EventSystem events, TickStats? tickStats = null, Management.ManagementTickQueue? managementQueue = null)
        : base(packetManager, logger, serviceProvider, clock, HostingOptions.MODE_GAME)
    {
        _logger = logger;
        _simulation = serviceProvider.GetService<SimulationThread>();
        _commandManager = commandManager;
        _world = world;
        _events = events;
        _questTimers = serviceProvider.GetService<Quest.QuestTimers>();
        _tickStats = tickStats;
        _managementQueue = managementQueue;
        _targetElapsedTime = TimeSpan.FromSeconds(1) /
                             (serviceProvider.GetService<IOptions<GameOptions>>()?.Value ?? new GameOptions()).TickRate;
        _live = this;
        EconomyMeter.SetOnlineYang(() =>
        {
            long sum = 0; // read from the scrape thread: a number that is a moment old is enough for a gauge
            foreach (var connection in Connections)
            {
                if (connection is { Player: { } player }) sum += player.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.GOLD);
            }

            return sum;
        });
    }

    private ServerTimestamp? _onlinePublishedAt;

    /// <summary>Tick thread: once a second, the players in the game for the management API (which never walks the connections itself)</summary>
    private void PublishOnline(ServerTimestamp now)
    {
        if (_onlinePublishedAt is { } last && Clock.ElapsedBetween(last, now) < TimeSpan.FromSeconds(1)) return;
        _onlinePublishedAt = now;
        var ids = new List<uint>();
        var unseen = 0;
        foreach (var connection in base.Connections.Values)
        {
            if (connection is not IGameConnection { Player: { } player }) continue;
            ids.Add(player.Player.Id);
            if (player is World.Entities.PlayerEntity { StaffWatching: true }) unseen++;
        }

        ids.Sort();
        _tickStats!.PublishOnline(new OnlineSnapshot(Clock.TimeProvider.GetUtcNow().UtcDateTime, [.. ids], unseen));
    }

    private void Update(TickContext ctx)
    {
        _managementQueue?.Drain(); // at most MaxPerTick commands of the management API
        _events.Update(ctx);
        _questTimers?.Update();

        _world.Update(ctx);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Load game data
        var loadables = Scope.ServiceProvider.GetServices<ILoadable>().ToArray();
        _logger.LogDebug("Loading loadables: {Loadables}", loadables.Select(x => x.GetType().Name));
        await Task.WhenAll(loadables.Select(async x =>
        {
            try
            {
                await x.LoadAsync(stoppingToken);
            }
            catch (Exception e) when (e is not FatalLoadException && !stoppingToken.IsCancellationRequested) // a stop ends a load that waits
            {
                _logger.LogError(e,
                    "Loadable {Name} failed to load. This may or may not be an error. Please review it's error message",
                    x.GetType().Name);
            }
        }));

        // what the quests from files need from the realm (its items, monsters, texts, teleporters and dungeons are read by now): a fault stops the start
        (Scope.ServiceProvider.GetService<IQuestManager>() as Quest.QuestManager)?.ValidateDefinitions();
        if (Scope.ServiceProvider.GetService<IQuestManager>() is Quest.QuestManager quests)
            Scope.ServiceProvider.GetService<Dungeons.DungeonManager>()?.CheckNeededQuests(quests.WhyNeverFinished);
        var takenItems = Dungeons.KeyItems.Taken(Scope.ServiceProvider);
        Scope.ServiceProvider.GetService<Dungeons.DungeonManager>()?.CheckKeyItems(takenItems);
        Scope.ServiceProvider.GetService<KingdomWar.KingdomWarService>()?.CheckKeyItem(takenItems,
            Scope.ServiceProvider.GetService<Dungeons.DungeonManager>()?.AllKeys);
        Scope.ServiceProvider.GetService<Quest.QuestBinding>()?.Set(); // the market's end job looks at the bound items from now on

        await _world.InitAsync();

        // a plot sold by another process while this one was starting: read again now that the agents stand
        if (Scope.ServiceProvider.GetService<Lands.LandService>() is { } lands)
        {
            await lands.RefreshAsync();
            if (lands.LosesPlots) // a realm without guild land runs nothing
            {
                await lands.PassAsync(); // the count of the days without a login, then every few minutes
                Scope.ServiceProvider.GetRequiredService<Pallasite.API.Features.IGameTimers>()
                    .Every(Lands.LandService.PassPace, () => GameEventManager.RunWithoutWaiting(lands.PassAsync(), _logger));
            }
        }

        // the periods of the configuration begin and end by themselves from here on; a drop of an unknown item stops the start
        Scope.ServiceProvider.GetService<Periods.EventPeriods>()?.Start(_world,
            Scope.ServiceProvider.GetRequiredService<Pallasite.API.Features.IGameTimers>(), Scope.ServiceProvider.GetRequiredService<IItemManager>(),
            Scope.ServiceProvider.GetRequiredService<IMonsterManager>());

        // Register all default commands
        _commandManager.Register("Pallasite.Game.Commands", Assembly.GetExecutingAssembly());
        _commandManager.Register("Pallasite.Game.Commands.Guild", Assembly.GetExecutingAssembly());
        if (Scope.ServiceProvider.GetRequiredService<IOptions<GameOptions>>().Value is { ChangeChannelInGame: true, Channels.Count: > 1 })
            _commandManager.Register(typeof(Channels.ChannelCommand));

        // and what the features that are on bring (ADR-008): their mistakes stop the start
        Scope.ServiceProvider.GetService<Features.FeatureHost>()?.Start(_commandManager,
            Scope.ServiceProvider.GetRequiredService<IQuestManager>());

        // Put all new connections into login phase
        RegisterNewConnectionListener(connection =>
        {
            connection.SetPhase(EPhase.LOGIN);
            return true;
        });

        // The tick runs on its own thread, not on the thread pool, so a busy pool (handlers, sends, I/O) can't
        // delay it. ExecuteAsync ends when the thread does, so StopAsync waits for the last tick.
        var ticking = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                RunTicks(ticking, stoppingToken);
                stopped.SetResult();
            }
            catch (Exception e)
            {
                stopped.SetException(e);
            }
        }) { IsBackground = true, Name = "Game tick" };
        thread.Start();

        // the port opens only once the tick runs: before it, a connection's first packets would run on its own
        // thread (SimulationThread.RunAsync with no tick). A tick that fails to start, or a stop first: no port
        await Task.WhenAny(ticking.Task, stopped.Task).ConfigureAwait(false);
        if (ticking.Task.IsCompletedSuccessfully) StartListening();
        await stopped.Task.ConfigureAwait(false);
    }

    private void RunTicks(TaskCompletionSource ticking, CancellationToken stoppingToken)
    {
        using var sleeper = new TickSleeper(_logger);
        _logger.LogInformation("Tick thread started at {Hz} Hz (high resolution timer: {HighResolution})",
            TimeSpan.FromSeconds(1) / _targetElapsedTime, sleeper.HighResolution);
        _simulation?.EnterAsTheTick();
        ticking.SetResult();
        try
        {
            new TickLoop(Clock.TimeProvider, _targetElapsedTime, _maxElapsedTime, sleeper.Sleep)
                .Run(Tick, stoppingToken);
        }
        finally
        {
            Scope.ServiceProvider.GetService<Matches.MatchManager>()?.Stop(); // every match ends and frees everybody, on the tick thread
            Scope.ServiceProvider.GetService<Dungeons.DungeonManager>()?.Stop(); // a line for each win that was owed and is lost
            _simulation?.Exit();
        }
    }

    /// <param name="delta">One period, or more when this tick is late (see <see cref="TickLoop"/>)</param>
    private void Tick(TimeSpan delta)
    {
        var start = Clock.Now;
        if (_lastTick is { } last) _tickPeriod.Record(Clock.ElapsedBetween(last, start).TotalMilliseconds);
        _lastTick = start;

        if (delta > _targetElapsedTime)
        {
            _ticksLate.Add(1);
            if (delta >= _maxElapsedTime)
                _logger.LogWarning("Server is running slow: tick {Delay}ms late, game time clamped",
                    delta.TotalMilliseconds);
        }

        try
        {
            Update(new TickContext(Clock, delta, start));
        }
        catch (Exception e)
        {
            var now = Environment.TickCount64;
            if (now - _lastTickErrorLog >= 1000)
            {
                _logger.LogError(e, "Tick failed ({Suppressed} more since the last log)", _suppressedTickErrors);
                _lastTickErrorLog = now;
                _suppressedTickErrors = 0;
            }
            else
            {
                _suppressedTickErrors++;
            }
        }

        _simulation?.SendUnsent(); // also after a failed tick: what it sent before the failure

        var tickMs = Clock.ElapsedBetween(start, Clock.Now).TotalMilliseconds;
        _tickDuration.Record(tickMs);
        _tickStats?.Record(tickMs);
        if (_tickStats is not null) PublishOnline(start);
    }
}

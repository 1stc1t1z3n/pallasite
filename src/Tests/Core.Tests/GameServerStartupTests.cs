using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using AwesomeAssertions;
using Core.Tests.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.World;
using Pallasite.Core.Event;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Networking;
using Xunit;

namespace Core.Tests;

public class GameServerStartupTests
{
    private sealed class Warnings : ILoggerProvider, ILogger
    {
        public List<string> Lines { get; } = [];
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) Lines.Add(formatter(state, exception));
        }

        public void Dispose()
        {
        }
    }

    [Theory]
    [InlineData("0.0.0.0", null, true)]
    [InlineData("0.0.0.0", "203.0.113.7", false)]
    [InlineData("127.0.0.1", null, false)]
    public void AGameServerWhoseClientsWouldBeToldNoAddressWarns(string listens, string? advertised, bool warns)
    {
        using var warnings = new Warnings();
        var provider = new ServiceCollection()
            .AddKeyedSingleton(HostingOptions.MODE_GAME, Substitute.For<IPacketManager>())
            .AddSingleton(Substitute.For<ICommandManager>())
            .AddSingleton(Substitute.For<IWorld>())
            .AddSingleton(new ServerClock(TimeProvider.System))
            .AddSingleton<EventSystem>()
            .AddOptions<HostingOptions>(HostingOptions.MODE_GAME)
            .Configure(options => (options.IpAddress, options.AdvertisedIpAddress) = (listens, advertised))
            .Services
            .AddLogging(l => l.AddProvider(warnings))
            .BuildServiceProvider();

        using var server = ActivatorUtilities.CreateInstance<GameServer>(provider); // not started: nothing listens

        warnings.Lines.Where(l => l.Contains("Hosting:AdvertisedIpAddress", StringComparison.Ordinal)).Should().HaveCount(warns ? 1 : 0);
    }

    [Fact]
    public async Task StartAsync_GamePortOnlyAcceptsAfterTheWorldIsLoadedAsync()
    {
        // S1-33: ServerBase.StartAsync opened the port before GameServer.ExecuteAsync had loaded the world (and
        // GameServer then started a second accept loop), so clients got in before there was a world to enter
        var ct = TestContext.Current.CancellationToken;
        var port = GetFreePort();
        var worldLoaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var world = Substitute.For<IWorld>();
        world.InitAsync().Returns(worldLoaded.Task);
        var provider = new ServiceCollection()
            .AddKeyedSingleton(HostingOptions.MODE_GAME, Substitute.For<IPacketManager>())
            .AddSingleton(Substitute.For<ICommandManager>())
            .AddSingleton(world)
            .AddSingleton(new ServerClock(TimeProvider.System))
            .AddSingleton<EventSystem>()
            .AddOptions<HostingOptions>(HostingOptions.MODE_GAME)
            .Configure(options =>
            {
                options.Port = port;
                options.IpAddress = "127.0.0.1";
            })
            .Services
            .AddPallasiteTestLogger()
            .BuildServiceProvider();
        using var server = ActivatorUtilities.CreateInstance<GameServer>(provider);

        await server.StartAsync(ct);
        try
        {
            using (var early = new TcpClient())
            {
                var connect = () => early.ConnectAsync(IPAddress.Loopback, port, ct).AsTask();
                await connect.Should().ThrowAsync<SocketException>("the world is still loading");
            }

            server.Listening.IsCompleted.Should().BeFalse("the world is still loading");
            worldLoaded.SetResult();

            // the port opens from ExecuteAsync on another thread right after the world is loaded; Listening is
            // the signal the LoadTest and the E2E server wait for, so the port must accept as soon as it completes
            await server.Listening.WaitAsync(TimeSpan.FromSeconds(10), ct);
            using var late = new TcpClient();
            await late.ConnectAsync(IPAddress.Loopback, port, ct);

            late.Connected.Should().BeTrue();
        }
        finally
        {
            worldLoaded.TrySetResult(); // or StopAsync waits forever for ExecuteAsync
            await server.StopAsync(ct);
        }
    }

    [Fact]
    public async Task StartAsync_TicksOnADedicatedThreadThatStopAsyncEndsAsync()
    {
        // S1-01 (ADR-001 step 1): the tick has its own thread, off the thread pool, and stops with the server
        var ct = TestContext.Current.CancellationToken;
        var ticked = new TaskCompletionSource<(Thread Thread, bool Pool, bool Background)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ticks = 0;
        var world = Substitute.For<IWorld>();
        world.InitAsync().Returns(Task.CompletedTask);
        world.When(x => x.Update(Arg.Any<TickContext>())).Do(_ =>
        {
            Interlocked.Increment(ref ticks);
            var thread = Thread.CurrentThread;
            ticked.TrySetResult((thread, thread.IsThreadPoolThread, thread.IsBackground));
        });
        var provider = new ServiceCollection()
            .AddKeyedSingleton(HostingOptions.MODE_GAME, Substitute.For<IPacketManager>())
            .AddSingleton(Substitute.For<ICommandManager>())
            .AddSingleton(world)
            .AddSingleton(new ServerClock(TimeProvider.System))
            .AddSingleton<EventSystem>()
            .AddOptions<HostingOptions>(HostingOptions.MODE_GAME)
            .Configure(options =>
            {
                options.Port = GetFreePort();
                options.IpAddress = "127.0.0.1";
            })
            .Services
            .AddPallasiteTestLogger()
            .BuildServiceProvider();
        using var server = ActivatorUtilities.CreateInstance<GameServer>(provider);

        await server.StartAsync(ct);
        var (thread, pool, background) = await ticked.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        await server.StopAsync(ct);

        pool.Should().BeFalse();
        background.Should().BeTrue();
        // the thread completes ExecuteAsync as its last step, so it is gone right after
        thread.Join(TimeSpan.FromSeconds(1)).Should().BeTrue("StopAsync waits for the tick thread to end");
        var stoppedAt = Volatile.Read(ref ticks);
        await Task.Delay(50, ct);
        Volatile.Read(ref ticks).Should().Be(stoppedAt, "no tick runs after StopAsync");
    }

    [Fact]
    public async Task StartAsync_ThePortOpensOnlyOnceTheTickRunsAsync()
    {
        // the port opened before the tick thread had entered: the first packets of a connection in that moment ran
        // on their own thread (SimulationThread.RunAsync with no tick), not on the tick. The tick is held at its
        // start (its first log) for up to a second, so a port that opens before it is seen
        var ct = TestContext.Current.CancellationToken;
        var world = Substitute.For<IWorld>();
        world.InitAsync().Returns(Task.CompletedTask);
        var logger = Substitute.For<ILogger<GameServer>>();
        logger.IsEnabled(Arg.Any<LogLevel>()).Returns(true);
        logger.When(x => x.Log(LogLevel.Information, Arg.Any<EventId>(), Arg.Any<Arg.AnyType>(), Arg.Any<Exception?>(),
                Arg.Any<Func<Arg.AnyType, Exception?, string>>()))
            .Do(_ =>
            {
                if (Thread.CurrentThread.Name == "Game tick") Thread.Sleep(1000);
            });
        var simulation = new SimulationThread();
        var provider = new ServiceCollection()
            .AddKeyedSingleton(HostingOptions.MODE_GAME, Substitute.For<IPacketManager>())
            .AddSingleton(Substitute.For<ICommandManager>())
            .AddSingleton(world)
            .AddSingleton(new ServerClock(TimeProvider.System))
            .AddSingleton<EventSystem>()
            .AddSingleton(simulation)
            .AddOptions<HostingOptions>(HostingOptions.MODE_GAME)
            .Configure(options =>
            {
                options.Port = GetFreePort();
                options.IpAddress = "127.0.0.1";
            })
            .Services
            .AddPallasiteTestLogger()
            .AddSingleton(logger)
            .BuildServiceProvider();
        using var server = ActivatorUtilities.CreateInstance<GameServer>(provider);

        await server.StartAsync(ct);
        try
        {
            await server.Listening.WaitAsync(TimeSpan.FromSeconds(10), ct);
            simulation.IsRunning.Should().BeTrue("the port opens once the tick runs");
        }
        finally
        {
            await server.StopAsync(ct);
        }
    }

    [Fact]
    public async Task StopAsync_ThePortClosesBeforeTheLastTickAsync()
    {
        // the accept loop stopped, but the port stayed open until the process ended: connections went on landing
        // in its queue while the tick finished, and after. The last tick is held here until the port is tried
        var ct = TestContext.Current.CancellationToken;
        var port = GetFreePort();
        var stopping = false;
        using var held = new ManualResetEventSlim();
        var inLastTick = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var world = Substitute.For<IWorld>();
        world.InitAsync().Returns(Task.CompletedTask);
        world.When(x => x.Update(Arg.Any<TickContext>())).Do(_ =>
        {
            if (!Volatile.Read(ref stopping)) return;
            inLastTick.TrySetResult();
            held.Wait(TimeSpan.FromSeconds(10));
        });
        var provider = new ServiceCollection()
            .AddKeyedSingleton(HostingOptions.MODE_GAME, Substitute.For<IPacketManager>())
            .AddSingleton(Substitute.For<ICommandManager>())
            .AddSingleton(world)
            .AddSingleton(new ServerClock(TimeProvider.System))
            .AddSingleton<EventSystem>()
            .AddOptions<HostingOptions>(HostingOptions.MODE_GAME)
            .Configure(options =>
            {
                options.Port = port;
                options.IpAddress = "127.0.0.1";
            })
            .Services
            .AddPallasiteTestLogger()
            .BuildServiceProvider();
        using var server = ActivatorUtilities.CreateInstance<GameServer>(provider);
        await server.StartAsync(ct);
        await server.Listening.WaitAsync(TimeSpan.FromSeconds(10), ct);

        Volatile.Write(ref stopping, true);
        await inLastTick.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        var stop = server.StopAsync(ct);
        try
        {
            // the port closes in StopAsync before it waits for the tick: tried until it refuses, a second at most
            var refused = false;
            for (var i = 0; i < 20 && !refused; i++)
            {
                using var client = new TcpClient();
                try
                {
                    await client.ConnectAsync(IPAddress.Loopback, port, ct);
                    await Task.Delay(50, ct);
                }
                catch (SocketException)
                {
                    refused = true;
                }
            }

            stop.IsCompleted.Should().BeFalse("the tick is still held");
            refused.Should().BeTrue("the port closes before the last tick ends");
        }
        finally
        {
            held.Set();
            await stop;
        }
    }

    [Theory]
    [InlineData(null, 10)] // the default
    [InlineData(50, 20)]
    [InlineData(25, 40)]
    public async Task Tick_LastsWhatTheTickRateSaysAsync(int? rate, int periodMs)
    {
        // S2-02: Game:TickRate. The first tick's game time is one period
        var ct = TestContext.Current.CancellationToken;
        var ticked = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
        var world = Substitute.For<IWorld>();
        world.InitAsync().Returns(Task.CompletedTask);
        world.When(x => x.Update(Arg.Any<TickContext>())).Do(x => ticked.TrySetResult(x.Arg<TickContext>().Delta));
        var provider = new ServiceCollection()
            .AddKeyedSingleton(HostingOptions.MODE_GAME, Substitute.For<IPacketManager>())
            .AddSingleton(Substitute.For<ICommandManager>())
            .AddSingleton(world)
            .AddSingleton(new ServerClock(TimeProvider.System))
            .AddSingleton<EventSystem>()
            .Configure<GameOptions>(options => options.TickRate = rate ?? options.TickRate)
            .Configure<HostingOptions>(HostingOptions.MODE_GAME, options =>
            {
                options.Port = GetFreePort();
                options.IpAddress = "127.0.0.1";
            })
            .AddPallasiteTestLogger()
            .BuildServiceProvider();
        using var server = ActivatorUtilities.CreateInstance<GameServer>(provider);

        await server.StartAsync(ct);
        var delta = await ticked.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        await server.StopAsync(ct);

        delta.Should().Be(TimeSpan.FromMilliseconds(periodMs));
    }

    [Fact]
    public async Task Tick_WorldThrowsEveryTick_LogsAtMostOnceASecondAsync()
    {
        // "Tick failed" was logged on every failing tick: 100 a second when a system breaks for good
        var ct = TestContext.Current.CancellationToken;
        var updates = 0;
        var failing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var world = Substitute.For<IWorld>();
        world.InitAsync().Returns(Task.CompletedTask);
        world.When(x => x.Update(Arg.Any<TickContext>())).Do(_ =>
        {
            if (Interlocked.Increment(ref updates) == 20) failing.TrySetResult();
            throw new InvalidOperationException("broken system");
        });
        var logger = Substitute.For<ILogger<GameServer>>();
        var provider = new ServiceCollection()
            .AddKeyedSingleton(HostingOptions.MODE_GAME, Substitute.For<IPacketManager>())
            .AddSingleton(Substitute.For<ICommandManager>())
            .AddSingleton(world)
            .AddSingleton(new ServerClock(TimeProvider.System))
            .AddSingleton<EventSystem>()
            .AddOptions<HostingOptions>(HostingOptions.MODE_GAME)
            .Configure(options =>
            {
                options.Port = GetFreePort();
                options.IpAddress = "127.0.0.1";
            })
            .Services
            .AddPallasiteTestLogger()
            .AddSingleton(logger)
            .BuildServiceProvider();
        using var server = ActivatorUtilities.CreateInstance<GameServer>(provider);

        var started = Stopwatch.StartNew();
        await server.StartAsync(ct);
        await failing.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        await server.StopAsync(ct);

        var errors = logger.ReceivedCalls().Count(x => x.GetMethodInfo().Name == nameof(ILogger.Log) &&
                                                       x.GetArguments()[0] is LogLevel.Error);
        errors.Should().BeGreaterThan(0).And.BeLessThanOrEqualTo(1 + (int)started.Elapsed.TotalSeconds,
            "20 failing ticks, at most one log a second");
    }

    private static ushort GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = (ushort)((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}

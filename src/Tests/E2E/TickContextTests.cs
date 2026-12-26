using System.Collections.Concurrent;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Features;
using Pallasite.API.Game;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game;
using Pallasite.Game.Commands;
using Pallasite.Game.Features;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// Rule 1 after an await: whatever the core or a feature starts on the tick (a command, a packet handler, a listener) goes on on the tick
/// once the awaited work of the pool is done, also when the player left meanwhile
/// </summary>
public sealed class TickContextTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    /// <summary>What each one saw after its await: on the tick or not</summary>
    private sealed class Seen(SimulationThread tick)
    {
        public ConcurrentDictionary<string, bool> OnTheTick { get; } = new();
        public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Awaits work of the pool, then notes where it goes on</summary>
        public async Task AfterThePoolAsync(string who)
        {
            await Task.Run(() => Thread.Sleep(5));
            OnTheTick[who] = tick.IsCurrent;
        }
    }

    private sealed class Probe : IFeature
    {
        public static string Id => "tick-probe";

        public static void Configure(IFeatureBuilder feature)
        {
            feature.Add<Listener>();
            feature.AddCommand<FeatureCommand>();
            feature.AddPacketHandler<FeatureHandler>();
        }
    }

    private sealed class Listener(Seen seen) : IOn<MonsterKilled>
    {
        public void On(in MonsterKilled e) => _ = seen.AfterThePoolAsync("listener"); // as a feature writes its scores from an event
    }

    [Command("tick_core", "")]
    [CommandNoPermission]
    private sealed class CoreCommand(Seen seen) : ICommandHandler
    {
        public async Task ExecuteAsync(CommandContext context)
        {
            await seen.AfterThePoolAsync("core command");
            context.Player.SendChatInfo("core done");
        }
    }

    [Command("tick_feature", "")]
    [CommandNoPermission]
    private sealed class FeatureCommand(Seen seen) : ICommandHandler
    {
        public async Task ExecuteAsync(CommandContext context)
        {
            await seen.AfterThePoolAsync("feature command");
            context.Player.SendChatInfo("feature done");
        }
    }

    /// <summary>Waits for the test, which lets it go once the player is gone; then touches the player as a command would</summary>
    [Command("tick_wait", "")]
    [CommandNoPermission]
    private sealed class WaitCommand(Seen seen, SimulationThread tick) : ICommandHandler
    {
        public async Task ExecuteAsync(CommandContext context)
        {
            seen.Waiting.SetResult();
#pragma warning disable VSTHRD003 // the test's own gate: it is let go from the test, never from the tick
            await seen.Release.Task;
#pragma warning restore VSTHRD003
            await Task.Run(() => Thread.Sleep(5));
            seen.OnTheTick["after the logout"] = tick.IsCurrent;
            context.Player.SendChatInfo("too late"); // a connection that is closed: nothing goes out, nothing throws
            seen.OnTheTick["sent after the logout"] = tick.IsCurrent;
        }
    }

    private sealed class FeatureHandler(Seen seen) : IGamePacketHandler<ChangeNameRequest>
    {
        public async Task ExecuteAsync(GamePacketContext<ChangeNameRequest> ctx, CancellationToken token = default)
        {
            await seen.AfterThePoolAsync("packet handler");
            ctx.Connection.Player!.SendChatInfo("handler done");
        }
    }

    private static async Task<TestServer> StartAsync()
    {
        var server = new TestServer
        {
            Configuration = new Dictionary<string, string?> { ["Features:tick-probe:Enabled"] = "true" },
            ReplaceServices = services =>
            {
                services.AddSingleton<Seen>();
                services.AddFeature<Probe>();
            },
        };
        await server.InitializeAsync();
        var commands = server.Services.GetRequiredService<ICommandManager>();
        commands.Register(typeof(CoreCommand));
        commands.Register(typeof(WaitCommand));
        return server;
    }

    [Fact]
    public async Task ACommand_OfTheCoreAndOfAFeature_AndAPacketHandler_GoOnOnTheTick_AfterAnAwaitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var seen = server.Services.GetRequiredService<Seen>();
        var (bot, _) = await server.EnterGameAsync("tick1", "Tick1", ct);
        await using var _ = bot;

        await bot.ChatAsync("/tick_core", ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == "core done", Timeout, ct);
        await bot.ChatAsync("/tick_feature", ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == "feature done", Timeout, ct);
        await bot.SendAsync(new ChangeNameRequest { Index = 1, Name = "x" }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == "handler done", Timeout, ct);

        seen.OnTheTick.Should().BeEquivalentTo(new Dictionary<string, bool>
        {
            ["core command"] = true, ["feature command"] = true, ["packet handler"] = true,
        });
    }

    [Fact]
    public async Task WhatAListenerStarts_OnAKill_GoesOnOnTheTick_AfterAnAwaitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        server.Services.GetRequiredService<IMonsterManager>().GetMonster(TestServer.WildDog)!.Hp = 1;
        var seen = server.Services.GetRequiredService<Seen>();
        var (bot, _) = await server.EnterGameAsync("tick2", "Tick2", ct);
        await using var _ = bot;
        var player = server.Player("Tick2");

        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);
        await TestServer.KillAsync(bot, player, dog, ct);

        await TestServer.WaitUntilAsync(() => Task.FromResult(seen.OnTheTick.ContainsKey("listener")), "the listener's work", ct);
        seen.OnTheTick["listener"].Should().BeTrue();
    }

    [Fact]
    public async Task ACommand_ThatGoesOnAfterThePlayerLeft_GoesOnOnTheTick_AndSendsNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var seen = server.Services.GetRequiredService<Seen>();
        var (bot, _) = await server.EnterGameAsync("tick3", "Tick3", ct);

        await using var _ = bot;

        await bot.ChatAsync("/tick_wait", ct);
        await seen.Waiting.Task.WaitAsync(Timeout, ct);
        server.Player("Tick3").Connection.Close(); // the server ends the session while the command waits: the connection reads nothing meanwhile
        await server.WaitForTheSessionToEndAsync("tick3", ct);
        seen.Release.SetResult();

        await TestServer.WaitUntilAsync(() => Task.FromResult(seen.OnTheTick.ContainsKey("sent after the logout")), "the end of the command", ct);
        seen.OnTheTick["after the logout"].Should().BeTrue();
        seen.OnTheTick["sent after the logout"].Should().BeTrue();
    }
}

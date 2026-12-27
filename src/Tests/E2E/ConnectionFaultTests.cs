using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Features;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game;
using Pallasite.Game.Features;
using Pallasite.Networking;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A connection whose packets keep failing, or keep being refused, is closed; one that fails now and then stays</summary>
public sealed class ConnectionFaultTests(ConnectionFaultServer fixture) : IClassFixture<ConnectionFaultServer>
{
    private const string Closed = "failed or refused packets";
    private readonly TestServer _server = fixture.Server;

    [Fact]
    public async Task PacketsThatKeepFailing_CloseTheConnection_WhichSavesAndLeavesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await _server.EnterGameAsync("falhar", "Falhar", ct);
        await using var _ = bot;
        var connection = ((PlayerEntity)_server.Player("Falhar")).Connection.Id.ToString();

        await SendAsync(bot, new ChangeNameRequest { Index = 1, Name = "segredo" }, ConnectionFaultServer.Limit + 1, ct);

        await TestServer.WaitUntilAsync(() => Task.FromResult(Lines(connection) == 1), "the connection was closed", ct);
        await _server.WaitOnTheTickAsync(() => _server.World.GetPlayer("Falhar") is null, "the character left", ct);
        _server.Logs.Single(l => l.Contains(Closed) && l.Contains(connection)).Should().NotContain("segredo");
    }

    [Fact]
    public async Task PacketsOutOfTheirPhase_KeptUp_CloseTheConnectionAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await _server.EnterGameAsync("foradefase", "ForaDeFase", ct);
        await using var _ = bot;
        var connection = ((PlayerEntity)_server.Player("ForaDeFase")).Connection.Id.ToString();

        await SendAsync(bot, new SelectCharacter { Slot = 0 }, ConnectionFaultServer.Limit + 1, ct);

        await TestServer.WaitUntilAsync(() => Task.FromResult(Lines(connection) == 1), "the connection was closed", ct);
    }

    [Fact]
    public async Task PacketsThatFailInTheTicksQueue_CountTooAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await _server.EnterGameAsync("fila", "Fila", ct);
        await using var _ = bot;
        var player = (PlayerEntity)_server.Player("Fila");
        var connection = player.Connection.Id.ToString();

        // no client can send this one (the reader always gives an array): it stands for a handler that fails on the tick
        await _server.OnTheTickAsync(() =>
        {
            for (var i = 0; i <= ConnectionFaultServer.Limit; i++)
                player.QueueForTheTick(new PlayerInbox.Item(new SyncPosition { Data = null! }, 0, 0));
        });

        await TestServer.WaitUntilAsync(() => Task.FromResult(Lines(connection) == 1), "the connection was closed", ct);
    }

    [Fact]
    public async Task AFewThatFail_LeaveTheConnectionAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await _server.EnterGameAsync("poucas", "Poucas", ct);
        await using var _ = bot;
        var connection = ((PlayerEntity)_server.Player("Poucas")).Connection.Id.ToString();

        await SendAsync(bot, new ChangeNameRequest { Index = 1, Name = "x" }, ConnectionFaultServer.Limit, ct);
        await bot.SyncAsync(ct);

        Lines(connection).Should().Be(0);
    }

    private int Lines(string connection) => _server.Logs.Count(l => l.Contains(Closed) && l.Contains(connection));

    private static async Task SendAsync<T>(HeadlessClient bot, T packet, int times, CancellationToken ct)
        where T : IPacketSerializable
    {
        for (var i = 0; i < times; i++) await bot.SendAsync(packet, ct);
    }
}

public sealed class ConnectionFaultServer : IAsyncLifetime
{
    internal const int Limit = 5;

    public TestServer Server { get; } = new()
    {
        Configuration = new Dictionary<string, string?> { ["Features:failing:Enabled"] = "true" },
        ReplaceServices = services => services.AddFeature<Failing>(),
        // a window no test outlives
        Hosting = (_, opts) => opts.PacketLimits = new PacketLimitOptions { FaultsPerWindow = Limit, FaultWindowSeconds = 3600 }
    };

    public ValueTask InitializeAsync() => Server.InitializeAsync();

    public ValueTask DisposeAsync() => Server.DisposeAsync();

    private sealed class Failing : IFeature
    {
        public static string Id => "failing";

        public static void Configure(IFeatureBuilder feature) => feature.AddPacketHandler<FailingHandler>();
    }

    private sealed class FailingHandler : IGamePacketHandler<ChangeNameRequest>
    {
        public Task ExecuteAsync(GamePacketContext<ChangeNameRequest> ctx, CancellationToken token = default) =>
            throw new InvalidOperationException("a handler that fails");
    }
}

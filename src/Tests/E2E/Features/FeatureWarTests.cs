using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Features;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Pallasite.Game;
using Pallasite.Game.Features;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>ADR-008 beside the guild wars (S2-32): the core goes first, and a feature that fails on every event changes nothing</summary>
public sealed class FeatureWarTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private sealed class Failing : IFeature
    {
        public static string Id => "failing";
        public static void Configure(IFeatureBuilder feature) => feature.Add<Listener>();
    }

    private sealed class Listener : IOn<PlayerEntered>, IOn<PlayerLeft>, IOn<MonsterKilled>, IOn<LevelUp>
    {
        public int MonsterKills { get; private set; }

        public void On(in PlayerEntered e)
        {
            e.Player.SendChatInfo("the feature says hello");
            throw new InvalidOperationException("entered");
        }

        public void On(in PlayerLeft e) => throw new InvalidOperationException("left");
        public void On(in LevelUp e) => throw new InvalidOperationException("level");

        public void On(in MonsterKilled e)
        {
            MonsterKills++;
            throw new InvalidOperationException("killed");
        }
    }

    [Fact]
    public async Task TheWarStarts_IsToldToWhoEnters_AndScores_WithAFeatureThatFailsOnEveryEventAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Configuration = new Dictionary<string, string?> { ["Features:failing:Enabled"] = "true" },
            ReplaceServices = services => services.AddFeature<Failing>(),
            GameSettings = o =>
            {
                o.Guild.WarMinMembers = 1;
                o.Guild.WarStartSeconds = 1;
                o.Guild.WarSeconds = 600;
            }
        };
        await server.InitializeAsync();
        var (ana, _) = await server.EnterGameAsync("frente1", "Frente1", ct);
        await using var _ = ana;
        var (cris, _) = await server.EnterGameAsync("frente2", "Frente2", ct);
        await using var __ = cris;
        var alpha = await FoundAsync(server.Player("Frente1"), "FrenteA");
        var bravo = await FoundAsync(server.Player("Frente2"), "FrenteB");
        await ana.ChatAsync("/war FrenteB 0", ct);
        await cris.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare, Timeout, ct);
        await cris.ChatAsync("/war FrenteA", ct);
        await ana.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.OnWar, Timeout, ct); // the clock of the wars runs

        // who enters during the war hears of it from the core, and then the feature
        var (late, _) = await server.EnterGameAsync("frente3", "Frente3", ct);
        await using var ___ = late;
        await late.WaitForAsync<ChatOutcoming>(m => m.Message == "the feature says hello", Timeout, ct);
        var packets = late.PacketLog.Select(x => x.Packet).ToList();
        packets.FindIndex(x => x is GuildWarList).Should().BeInRange(0,
            packets.FindIndex(x => x is ChatOutcoming { Message: "the feature says hello" }) - 1);

        // the kill of an enemy scores, and it is not a monster's
        await server.OnTheTickAsync(() => server.Player("Frente2").Health = 1);
        await ana.SendAsync(new Attack { Vid = server.Player("Frente2").Vid }, ct);
        var point = await ana.WaitForAsync<GuildWarPoint>(p => p.Points > 0, Timeout, ct);
        (point.Gaining, point.Other).Should().Be((alpha, bravo));
        await ana.SyncAsync(ct);
        server.Services.GetRequiredService<Listener>().MonsterKills.Should().Be(0);

        async Task<uint> FoundAsync(IPlayerEntity leader, string guild)
        {
            using var scope = server.Services.CreateScope();
            var id = (await scope.ServiceProvider.GetRequiredService<IGuildManager>().CreateGuildAsync(guild, leader.Player.Id, ct)).Id;
            await server.OnTheTickAsync(async () => await leader.RefreshGuildAsync());
            return id;
        }
    }
}

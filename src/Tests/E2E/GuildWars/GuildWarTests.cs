using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Pallasite.Game;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A server where a war lasts three seconds and one member is enough to fight it</summary>
public sealed class GuildWarServer : IAsyncLifetime
{
    public TestServer Server { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        Server = new TestServer
        {
            GameSettings = o =>
            {
                o.Guild.WarMinMembers = 1;
                o.Guild.WarStartSeconds = 1;
                o.Guild.WarSeconds = 15; // long enough for a slow machine to invite while it runs
                o.Guild.LadderMinKills = 1; // the scenario has one kill
            }
        };
        await Server.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await Server.DisposeAsync();
}

/// <summary>
/// S2-32: two bots lead two guilds. One declares, the other accepts, the war starts, one kill scores the victim's
/// level, the war ends with a winner, and a guild at war refuses an invite
/// </summary>
public sealed class GuildWarTests(GuildWarServer fixture) : IClassFixture<GuildWarServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private TestServer Server => fixture.Server;

    private async Task<uint> FoundAsync(IPlayerEntity leader, string guild)
    {
        uint id;
        using (var scope = Server.Services.CreateScope())
        {
            id = (await scope.ServiceProvider.GetRequiredService<IGuildManager>().CreateGuildAsync(guild, leader.Player.Id)).Id;
        }

        await Server.OnTheTickAsync(async () => await leader.RefreshGuildAsync());
        return id;
    }

    [Fact]
    public async Task Declare_Accept_OneKillScores_TheWarEnds_AndAGuildAtWarRefusesAnInviteAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, _) = await Server.EnterGameAsync("guerra1", "Guerra1", ct);
        await using var _ = ana;
        var (cris, _) = await Server.EnterGameAsync("guerra2", "Guerra2", ct);
        await using var __ = cris;
        var (ben, _) = await Server.EnterGameAsync("guerra3", "Guerra3", ct); // no guild
        await using var ___ = ben;
        var (anaPlayer, crisPlayer, benPlayer) = (Server.Player("Guerra1"), Server.Player("Guerra2"), Server.Player("Guerra3"));
        var alpha = await FoundAsync(anaPlayer, "GuerraA");
        var bravo = await FoundAsync(crisPlayer, "GuerraB");
        await Server.OnTheTickAsync(() => crisPlayer.Player.Level = 25);

        // before a war nobody can be hit: same empire, no duel
        crisPlayer.Empire.Should().Be(anaPlayer.Empire);
        var health = crisPlayer.Health;
        await ana.SendAsync(new Attack { Vid = crisPlayer.Vid }, ct);
        await ana.SyncAsync(ct);
        crisPlayer.Health.Should().Be(health);

        // declare and accept
        await ana.ChatAsync("/war GuerraB 0", ct);
        var asked = await cris.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare, Timeout, ct);
        (asked.Guild, asked.Enemy).Should().Be((bravo, alpha));
        await ana.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.SendDeclare, Timeout, ct);
        await cris.ChatAsync("/war GuerraA", ct);
        await cris.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.WaitStart, Timeout, ct);
        await ana.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.OnWar, Timeout, ct);
        await cris.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.OnWar, Timeout, ct);
        var list = await ben.WaitForAsync<GuildWarList>(null, Timeout, ct);
        list.Pairs.Should().ContainSingle(p => p.First == alpha && p.Second == bravo, "everyone online sees the war");

        // a hit now lands, and the kill scores the victim's level for the killer's guild
        await Server.OnTheTickAsync(() => crisPlayer.Health = 1);
        await ana.SendAsync(new Attack { Vid = crisPlayer.Vid }, ct);
        var point = await ana.WaitForAsync<GuildWarPoint>(null, Timeout, ct);
        (point.Gaining, point.Other, point.Points).Should().Be((alpha, bravo, 25));
        await cris.WaitForAsync<GuildWarPoint>(p => p.Gaining == alpha && p.Points == 25, Timeout, ct);

        // a guild at war cannot invite
        await ana.SendAsync(new GuildInviteIncoming { InvitedPlayerId = benPlayer.Vid }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.War.InviteAtWar.Format(Language.Pt), Timeout, ct);

        // the minute passes: Alpha won
        await ana.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.End, TimeSpan.FromSeconds(30), ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.War.Won.Format(Language.Pt, ["GuerraB", 25, 0, 1050]), Timeout, ct);
        await cris.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.War.Lost.Format(Language.Pt, ["GuerraA", 0, 25, 930]), Timeout, ct);
        await ben.WaitForAsync<GuildWarEndList>(null, Timeout, ct);

        using var scope = Server.Services.CreateScope();
        var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
        (await guilds.GetGuildByIdAsync(alpha, ct))!.LadderPoints.Should().Be(1000 + 50);
        (await guilds.GetGuildByIdAsync(bravo, ct))!.LadderPoints.Should().Be(1000 - 70);

        // and the invite works again
        await ana.SendAsync(new GuildInviteIncoming { InvitedPlayerId = benPlayer.Vid }, ct);
        await ben.WaitForAsync<GuildInviteOutgoing>(i => i.GuildId == alpha, Timeout, ct);
    }
}

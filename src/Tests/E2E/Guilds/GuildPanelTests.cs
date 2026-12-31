using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// The guild window is filled once, at its owner's entry: coming into somebody's view sends it to nobody (in a crowd that filled the send
/// queue and closed connections), and the online signs have messages of their own
/// </summary>
public sealed class GuildPanelTests(GuildMembersServer fixture) : IClassFixture<GuildMembersServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private TestServer Server => fixture.Server;

    private static List<object> Since(HeadlessClient bot, int mark) => bot.PacketLog.Skip(mark).Where(e => !e.Sent).Select(e => e.Packet).ToList();

    private static void ShouldHavePanels(List<object> got, int each)
    {
        got.OfType<GuildInfo>().Should().HaveCount(each);
        got.OfType<GuildMemberPacket>().Should().HaveCount(each);
        got.OfType<GuildRankPacket>().Should().HaveCount(each);
        got.OfType<GuildSkillList>().Should().HaveCount(each);
    }

    [Fact]
    public async Task ALevel_IsToldToTheMembersHere_OneLineEachAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var a = (await Server.EnterGameAsync("linhaa", "Linhaa", ct)).Bot;
        await using var b = (await Server.EnterGameAsync("linhab", "Linhab", ct)).Bot;
        var (pa, pb) = ((PlayerEntity)Server.Player("Linhaa"), (PlayerEntity)Server.Player("Linhab"));
        using (var scope = Server.Services.CreateScope())
        {
            var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
            var id = (await guilds.CreateGuildAsync("Linha", pa.Player.Id, ct)).Id;
            await guilds.AddMemberAsync(id, pb.Player.Id, 3, ct);
        }

        await Server.OnTheTickAsync(async () =>
        {
            await pa.RefreshGuildAsync();
            await pb.RefreshGuildAsync();
        });

        // a level given, one more given as points, one gained by experience: the line of him alone, once each, to each member
        await ToldAsync(() => pb.SetPoint(EPoint.LEVEL, 2), m => m.Level == 2);
        await ToldAsync(() => pb.AddPoint(EPoint.LEVEL, 1), m => m.Level == 3);
        await ToldAsync(() => pb.SetPoint(EPoint.EXPERIENCE, pb.GetPoint(EPoint.NEEDED_EXPERIENCE)), m => m.Level == 4);

        // a leader mark given after the entry stays in the line of a later level
        await a.SendAsync(new GuildMemberMakeLeaderPacket { PlayerId = pb.Player.Id, IsLeader = true }, ct);
        await a.WaitForAsync<GuildMemberLeaderChangePacket>(p => p.PlayerId == pb.Player.Id, Timeout, ct);
        await ToldAsync(() => pb.SetPoint(EPoint.LEVEL, 5), m => m.Level == 5 && m.IsGeneral);

        async Task ToldAsync(Action change, Func<GuildMember, bool> line)
        {
            await a.SyncAsync(ct);
            await b.SyncAsync(ct);
            var (markA, markB) = (a.PacketLog.Count, b.PacketLog.Count);
            await Server.OnTheTickAsync(change);
            foreach (var (bot, from) in new[] { (a, markA), (b, markB) })
            {
                await bot.WaitForAsync<GuildMemberPacket>(p => p.Members is [var m] && m.PlayerId == pb.Player.Id && line(m), Timeout, ct);
                await bot.SyncAsync(ct);
                Since(bot, from).OfType<GuildMemberPacket>().Should().ContainSingle();
            }
        }
    }

    [Fact]
    public async Task AHiddenStaffMembersLevel_IsToldToTheOthersWhenHeComesOutAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var a = (await Server.EnterGameAsync("ocultoa", "Ocultoa", ct)).Bot;
        await using var b = (await Server.EnterGameAsync("ocultob", "Ocultob", ct)).Bot;
        var (pa, pb) = ((PlayerEntity)Server.Player("Ocultoa"), (PlayerEntity)Server.Player("Ocultob"));
        using (var scope = Server.Services.CreateScope())
        {
            var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
            var id = (await guilds.CreateGuildAsync("Oculta", pa.Player.Id, ct)).Id;
            await guilds.AddMemberAsync(id, pb.Player.Id, 3, ct);
        }

        await Server.OnTheTickAsync(async () =>
        {
            await pa.RefreshGuildAsync();
            await pb.RefreshGuildAsync();
        });
        await a.SyncAsync(ct);
        var mark = a.PacketLog.Count;

        // hidden, he is given a level: the line is for him alone
        await Server.OnTheTickAsync(() =>
        {
            pb.ToggleWatching();
            pb.SetPoint(EPoint.LEVEL, 3);
        });
        await a.SyncAsync(ct);
        Since(a, mark).OfType<GuildMemberPacket>().Should().BeEmpty();

        // he comes out: the others get it then
        await Server.OnTheTickAsync(() => pb.ToggleWatching());
        await a.WaitForAsync<GuildMemberPacket>(p => p.Members is [var m] && m.PlayerId == pb.Player.Id && m.Level == 3, Timeout, ct);
    }

    [Fact]
    public async Task TheGuildWindow_IsSentOnceAtTheEntry_AndNotAgainWhenMembersMeetAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var a = (await Server.EnterGameAsync("painela", "Painela", ct)).Bot;
        var b = (await Server.EnterGameAsync("painelb", "Painelb", ct)).Bot;
        var (pa, pb) = (Server.Player("Painela"), Server.Player("Painelb"));
        using (var scope = Server.Services.CreateScope())
        {
            var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
            var id = (await guilds.CreateGuildAsync("Painel", pa.Player.Id, ct)).Id;
            await guilds.AddMemberAsync(id, pb.Player.Id, 3, ct);
        }

        await Server.OnTheTickAsync(async () =>
        {
            await pa.RefreshGuildAsync();
            await pb.RefreshGuildAsync();
        });
        var (x, y) = (pa.PositionX, pa.PositionY);

        // each in turn walks out of the other's view and back: the one who stayed is sent no window, and nobody is said to be offline
        foreach (var (stays, goes, player) in new[] { (a, b, pb), (b, a, pa) })
        {
            await stays.SyncAsync(ct);
            var mark = stays.PacketLog.Count;
            await Server.OnTheTickAsync(() => Server.Player(player.Name).Move(x + 20_000, y));
            await stays.WaitForAsync<RemoveCharacter>(r => r.Vid == player.Vid, Timeout, ct);
            await Server.OnTheTickAsync(() => Server.Player(player.Name).Move(x, y));
            await stays.WaitForAsync<SpawnCharacter>(s => s.Vid == player.Vid, Timeout, ct);
            await stays.SyncAsync(ct);
            await goes.SyncAsync(ct);
            ShouldHavePanels(Since(stays, mark), 0);
            Since(stays, mark).OfType<GuildMemberOfflinePacket>().Should().BeEmpty("out of view is not offline");
        }

        // far from each other: what follows cannot come from being seen
        await Server.OnTheTickAsync(() => pa.Move(x + 20_000, y));
        await a.SyncAsync(ct);
        var left = a.PacketLog.Count;
        await b.DisposeAsync();
        await a.WaitForAsync<GuildMemberOfflinePacket>(p => p.PlayerId == pb.Player.Id, Timeout, ct);

        await using var again = (await Server.EnterGameAsync("painelb", "Painelb", ct)).Bot;
        await a.WaitForAsync<GuildMemberOnlinePacket>(p => p.PlayerId == pb.Player.Id, Timeout, ct);
        await again.SyncAsync(ct);
        await a.SyncAsync(ct);
        ShouldHavePanels(Since(again, 0), 1);
        Since(again, 0).OfType<GuildMemberOnlinePacket>().Select(p => p.PlayerId).Should().Contain(pa.Player.Id);
        ShouldHavePanels(Since(a, left), 0);
        await a.DisposeAsync();
    }
}

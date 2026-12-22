using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Guild;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A server where a war starts at once, and which remembers what the guild handlers told the other processes</summary>
public sealed class GuildMembersServer : IAsyncLifetime
{
    public TestServer Server { get; private set; } = null!;
    public System.Collections.ObjectModel.Collection<(uint Guild, uint Player)> Announced { get; } = [];

    public async ValueTask InitializeAsync()
    {
        Server = new TestServer
        {
            GameSettings = o =>
            {
                o.Guild.WarMinMembers = 1;
                o.Guild.WarStartSeconds = 1;
                o.Guild.WarSeconds = 300;
            },
            ReplaceServices = services => services.AddSingleton<IGuildSync>(new Recorder(Announced))
        };
        await Server.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await Server.DisposeAsync();

    private sealed class Recorder(System.Collections.ObjectModel.Collection<(uint Guild, uint Player)> announced) : IGuildSync
    {
        public Task AnnounceRemovedAsync(uint guildId) => AnnounceChangedAsync(guildId, 0);

        public Task AnnounceChangedAsync(uint guildId, uint playerId)
        {
            lock (announced) announced.Add((guildId, playerId));
            return Task.CompletedTask;
        }
    }
}

/// <summary>Expelling and leaving: who may, who cannot be, the waiting time, a guild at war, and the other processes told</summary>
public sealed class GuildMembersTests(GuildMembersServer fixture) : IClassFixture<GuildMembersServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private TestServer Server => fixture.Server;

    private static string Pt(Text text, params object[] args) => args.Length switch
    {
        0 => text.Format(Language.Pt),
        1 => text.Format(Language.Pt, args[0]),
        _ => text.Format(Language.Pt, args[0], args[1]),
    };

    /// <summary>A guild led by <paramref name="leader"/> with these members (rank 2 may expel, rank 3 may not)</summary>
    private async Task<uint> FoundAsync(string leader, string name, params (string Member, byte Rank)[] members)
    {
        uint id;
        using (var scope = Server.Services.CreateScope())
        {
            var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
            id = (await guilds.CreateGuildAsync(name, Server.Player(leader).Player.Id)).Id;
            await guilds.ChangePermissionAsync(id, 2, GuildRankPermissions.REMOVE_MEMBER);
            foreach (var (member, rank) in members) await guilds.AddMemberAsync(id, Server.Player(member).Player.Id, rank);
        }

        foreach (var name_ in members.Select(m => m.Member).Prepend(leader))
        {
            var player = Server.Player(name_);
            await Server.OnTheTickAsync(async () => await player.RefreshGuildAsync());
        }

        return id;
    }

    private async Task<HeadlessClient> EnterAsync(string name, CancellationToken ct) => (await Server.EnterGameAsync(name.ToLowerInvariant(), name, ct)).Item1;

    private async Task<(bool Member, bool Penalty)> StateAsync(string name)
    {
        using var scope = Server.Services.CreateScope();
        var id = Server.Player(name).Player.Id;
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var penalty = await scope.ServiceProvider.GetRequiredService<IGuildManager>().GetJoinPenaltyAsync(id);
        return (await db.GuildMembers.AnyAsync(x => x.PlayerId == id), penalty.WithdrawDays > 0);
    }

    [Fact]
    public async Task Expel_AndLeave_FollowTheRulesAndTellTheOtherProcessesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ana = await EnterAsync("Membros1", ct);
        await using var ben = await EnterAsync("Membros2", ct);
        await using var cris = await EnterAsync("Membros3", ct);
        await using var dan = await EnterAsync("Membros4", ct);
        await using var eva = await EnterAsync("Membros5", ct);
        _ = eva;
        var guild = await FoundAsync("Membros1", "MembrosA", ("Membros2", 2), ("Membros3", 3), ("Membros4", 3), ("Membros5", 3));
        uint Id(string n) => Server.Player(n).Player.Id;

        // a rank without the right to expel is refused, and nothing changes
        await cris.SendAsync(new GuildRemoveMemberRequest { PlayerId = Id("Membros4") }, ct);
        await cris.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.ExpelNoRight), Timeout, ct);
        (await StateAsync("Membros4")).Should().Be((true, false));

        // the owner is never expelled, nobody expels themself, and a stranger is not a member
        await ben.SendAsync(new GuildRemoveMemberRequest { PlayerId = Id("Membros1") }, ct);
        await ben.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.ExpelOwner), Timeout, ct);
        await ana.SendAsync(new GuildRemoveMemberRequest { PlayerId = Id("Membros1") }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.ExpelSelf), Timeout, ct);
        await ana.SendAsync(new GuildRemoveMemberRequest { PlayerId = 424_242 }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.ExpelNotMember), Timeout, ct);

        // a rank with the right expels: the member is told, the row is gone, the waiting time runs, the others are told
        await ben.SendAsync(new GuildRemoveMemberRequest { PlayerId = Id("Membros3") }, ct);
        await ben.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.ExpelDone, "Membros3"), Timeout, ct);
        await cris.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.Expelled, "MembrosA", 1), Timeout, ct);
        Server.Player("Membros3").Player.GuildId.Should().BeNull();
        (await StateAsync("Membros3")).Should().Be((false, true));
        lock (fixture.Announced) fixture.Announced.Should().Contain((guild, 0u));

        // leaving: the same waiting time; the owner cannot
        await dan.ChatAsync("/guild_leave", ct);
        await dan.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.Left, "MembrosA", 1), Timeout, ct);
        (await StateAsync("Membros4")).Should().Be((false, true));
        await ana.ChatAsync("/guild_leave", ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.LeaveOwner), Timeout, ct);
        (await StateAsync("Membros1")).Member.Should().BeTrue();

        (await StateAsync("Membros5")).Member.Should().BeTrue(); // nobody else was touched
    }

    [Fact]
    public async Task AGuildAtWar_KeepsItsMembers_WhoLeaveOrAreExpelledAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ana = await EnterAsync("Guerreiro1", ct);
        await using var ben = await EnterAsync("Guerreiro2", ct);
        await using var cris = await EnterAsync("Guerreiro3", ct);
        await FoundAsync("Guerreiro1", "GuerreiroA", ("Guerreiro2", 3));
        await FoundAsync("Guerreiro3", "GuerreiroB");

        await ana.ChatAsync("/war GuerreiroB 0", ct);
        await cris.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare, Timeout, ct);
        await cris.ChatAsync("/war GuerreiroA", ct);
        await ana.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.OnWar, Timeout, ct);

        await ben.ChatAsync("/guild_leave", ct);
        await ben.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.LeaveAtWar), Timeout, ct);
        await ana.SendAsync(new GuildRemoveMemberRequest { PlayerId = Server.Player("Guerreiro2").Player.Id }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.ExpelAtWar), Timeout, ct);
        (await StateAsync("Guerreiro2")).Should().Be((true, false));
    }
}

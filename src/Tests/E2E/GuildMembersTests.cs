using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types;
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

    internal HeldRead Read { get; } = new();

    public async ValueTask InitializeAsync()
    {
        Server = new TestServer
        {
            GameSettings = o =>
            {
                o.Guild.WarMinMembers = 1;
                o.Guild.WarStartSeconds = 1;
                o.Guild.WarSeconds = 300;
                o.Guild.MembershipCommandSeconds = 0; // the scenarios send several commands in a row; one test sets it
            },
            ReplaceServices = services => services.AddSingleton<IGuildSync>(new Recorder(Announced)).AddSingleton<IInterceptor>(Read)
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

    /// <summary>Members nobody plays, written straight into the database, until the guild has <paramref name="total"/></summary>
    private async Task FillAsync(uint guild, int total)
    {
        using var scope = Server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        for (var i = await db.GuildMembers.CountAsync(x => x.GuildId == guild); i < total; i++)
        {
            var player = new Pallasite.Game.Persistence.Entities.Player
            {
                Id = 900_000u + guild * 100 + (uint)i, AccountId = Guid.NewGuid(), Name = $"N{guild}x{i}", Empire = EEmpire.SHINSOO,
                CreatedAt = default, UpdatedAt = default, PlayerClass = 0, SkillGroup = 0, PlayTime = 0, Level = 1,
                Experience = 0, Gold = 0, St = 0, Ht = 0, Dx = 0, Iq = 0, PositionX = 0, PositionY = 0, Health = 1,
                Mana = 1, Stamina = 0, BodyPart = 0, HairPart = 0, GivenStatusPoints = 0, AvailableStatusPoints = 0,
                AvailableSkillPoints = 0
            };
            db.Players.Add(player);
            db.GuildMembers.Add(new Pallasite.Game.Persistence.Entities.Guilds.GuildMember
                { Player = player, GuildId = guild, RankPosition = GuildConstants.DEFAULT_JOIN_RANK });
        }

        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Expel_ByOneWhoLosesTheGuildWhileHisRightIsRead_RemovesNobodyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var leader = await EnterAsync("Espera1", ct);
        await using var officer = await EnterAsync("Espera2", ct);
        await using var member = await EnterAsync("Espera3", ct);
        await FoundAsync("Espera1", "EsperaA", ("Espera2", 2), ("Espera3", 3));
        var actor = Server.Player("Espera2");
        var target = Server.Player("Espera3").Player.Id;

        fixture.Read.Hold(sql => sql.Contains("Permissions", StringComparison.Ordinal) && !sql.Contains("\"Name\"", StringComparison.Ordinal));
        await officer.SendAsync(new GuildRemoveMemberRequest { PlayerId = target }, ct);
        await fixture.Read.ReachedAsync(ct);
        await Server.OnTheTickAsync(() => { actor.Player.GuildId = null; });
        fixture.Read.Release();

        await officer.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.ExpelNoRight), Timeout, ct);
        (await StateAsync("Espera3")).Member.Should().BeTrue();
    }

    [Fact]
    public async Task MemberLimit_InTheWindowAndOnInviting_FollowsTheGuildLevelAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var leader = await EnterAsync("Limite1", ct);
        await using var guest = await EnterAsync("Limite2", ct);
        var guild = await FoundAsync("Limite1", "LimiteA");
        var guestVid = Server.Player("Limite2").Vid;

        // an invitation with one place left, which another takes before the answer
        await FillAsync(guild, 31);
        await leader.SendAsync(new GuildInviteIncoming { InvitedPlayerId = guestVid }, ct);
        await guest.WaitForAsync<GuildInviteOutgoing>(p => p.GuildId == guild, Timeout, ct);
        await FillAsync(guild, 32);
        await guest.SendAsync(new GuildInviteResponse { GuildId = guild, WantsToJoin = true }, ct);
        await guest.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.Full), Timeout, ct);

        // full at level 1: not even invited
        await leader.SendAsync(new GuildInviteIncoming { InvitedPlayerId = guestVid }, ct);
        await leader.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.Full), Timeout, ct);

        // level 2 takes two more, and the window says 34
        using (var scope = Server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.Where(x => x.Id == guild)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.Level, (byte)2), ct);
        }

        await leader.SendAsync(new GuildInviteIncoming { InvitedPlayerId = guestVid }, ct);
        await guest.WaitForAsync<GuildInviteOutgoing>(p => p.GuildId == guild, Timeout, ct);
        await guest.SendAsync(new GuildInviteResponse { GuildId = guild, WantsToJoin = true }, ct);
        var window = await guest.WaitForAsync<GuildInfo>(p => p.GuildId == guild, Timeout, ct);
        (window.MaxMemberCount, window.MemberCount).Should().Be(((ushort)34, (ushort)33));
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

    private async Task<byte> RankAsync(string name)
    {
        using var scope = Server.Services.CreateScope();
        var id = Server.Player(name).Player.Id;
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildMembers.AsNoTracking().Where(x => x.PlayerId == id).Select(x => x.RankPosition).SingleAsync();
    }

    [Fact]
    public async Task ChangeRank_FollowsTheRules_TellsTheGuildAndTheOtherProcessesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ana = await EnterAsync("Cargo1", ct); // owner
        await using var ben = await EnterAsync("Cargo2", ct); // general, rank 4
        await using var cris = await EnterAsync("Cargo3", ct); // rank 4, no mark
        await using var dan = await EnterAsync("Cargo4", ct); // rank 8
        var guild = await FoundAsync("Cargo1", "CargoA", ("Cargo2", 4), ("Cargo3", 4), ("Cargo4", 8));
        using (var scope = Server.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<IGuildManager>().SetLeaderAsync(guild, Server.Player("Cargo2").Player.Id, true, ct);
        uint Id(string n) => Server.Player(n).Player.Id;
        async Task AskAsync(HeadlessClient who, string target, byte grade) => await who.SendAsync(new GuildChangeMemberGrade { PlayerId = Id(target), Grade = grade }, ct);

        // a member who is not a leader cannot
        await AskAsync(cris, "Cargo4", 9);
        await cris.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.GradeNoRight), Timeout, ct);
        // nor can a general: the mark gives no right by itself
        await AskAsync(ben, "Cargo4", 9);
        await ben.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.GradeNoRight), Timeout, ct);
        (await RankAsync("Cargo4")).Should().Be(8);

        // the owner can: the guild is told, the rank is in the database, the other processes are told
        await AskAsync(ana, "Cargo4", 9);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.GradeDone, "Cargo4", 9), Timeout, ct);
        var told = await cris.WaitForAsync<GuildMemberGradePacket>(p => p.PlayerId == Id("Cargo4"), Timeout, ct);
        told.Grade.Should().Be(9);
        (await RankAsync("Cargo4")).Should().Be(9);
        lock (fixture.Announced) fixture.Announced.Should().Contain((guild, Id("Cargo4")));

        // the owner may give any rank from 2 down; rank 1 is the owner's
        await AskAsync(ana, "Cargo3", 2);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.GradeDone, "Cargo3", 2), Timeout, ct);
        foreach (var grade in new byte[] { 0, 1, 16, 255 }) await AskAsync(ana, "Cargo3", grade);
        await ana.SyncAsync(ct);
        (await RankAsync("Cargo3")).Should().Be(2);
    }

    [Fact]
    public async Task Expel_OfTheOwnRankOrAbove_IsRefused_BelowIsAllowedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ana = await EnterAsync("Rango1", ct); // owner
        await using var ben = await EnterAsync("Rango2", ct); // rank 2: may expel
        await using var cris = await EnterAsync("Rango3", ct); // rank 2: a peer
        await using var dan = await EnterAsync("Rango4", ct); // rank 3
        _ = (cris, dan);
        await FoundAsync("Rango1", "RangoA", ("Rango2", 2), ("Rango3", 2), ("Rango4", 3));
        uint Id(string n) => Server.Player(n).Player.Id;

        await ben.SendAsync(new GuildRemoveMemberRequest { PlayerId = Id("Rango3") }, ct);
        await ben.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.ExpelAbove), Timeout, ct);
        (await StateAsync("Rango3")).Member.Should().BeTrue("a peer is not expelled");

        await ben.SendAsync(new GuildRemoveMemberRequest { PlayerId = Id("Rango4") }, ct);
        await ben.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.ExpelDone, "Rango4"), Timeout, ct);

        await ana.SendAsync(new GuildRemoveMemberRequest { PlayerId = Id("Rango3") }, ct); // the owner expels any rank
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.ExpelDone, "Rango3"), Timeout, ct);
    }

    [Fact]
    public async Task TheGuildCommands_OfOnePlayer_GoAFewSecondsApartAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = Server.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Pallasite.Game.Extensions.GameOptions>>().Value.Guild;
        await using var ana = await EnterAsync("Ritmo1", ct);
        await using var ben = await EnterAsync("Ritmo2", ct);
        await using var cris = await EnterAsync("Ritmo3", ct);
        _ = (ben, cris);
        await FoundAsync("Ritmo1", "RitmoA", ("Ritmo2", 3), ("Ritmo3", 3));
        options.MembershipCommandSeconds = 30;
        try
        {
            await ana.SendAsync(new GuildRemoveMemberRequest { PlayerId = Server.Player("Ritmo2").Player.Id }, ct);
            await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.ExpelDone, "Ritmo2"), Timeout, ct);
            await ana.SendAsync(new GuildRemoveMemberRequest { PlayerId = Server.Player("Ritmo3").Player.Id }, ct);
            await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Guild.TooFast), Timeout, ct);
            (await StateAsync("Ritmo3")).Member.Should().BeTrue("the second command did nothing");
        }
        finally
        {
            options.MembershipCommandSeconds = 0;
        }
    }
}

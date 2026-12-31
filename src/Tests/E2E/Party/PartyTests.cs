using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.Game;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>S1-10: the party of the original, with three bots</summary>
public sealed class PartyTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task ThreeJoin_OneDisconnects_OneLeaves_TheLeaderDisbandsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, _) = await server.EnterGameAsync("grupo1", "Grupo1", ct);
        await using var _ = leader;
        var (first, _) = await server.EnterGameAsync("grupo2", "Grupo2", ct);
        await using var __ = first;
        var (second, _) = await server.EnterGameAsync("grupo3", "Grupo3", ct);
        await using var ___ = second;
        IPlayerEntity lead = server.Player("Grupo1"), one = server.Player("Grupo2"), two = server.Player("Grupo3");

        await JoinAsync(leader, lead, first, one, ct);
        await JoinAsync(leader, lead, second, two, ct);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Party.Joined.Format(Language.Pt, "Grupo3"), Timeout, ct);
        await second.WaitForAsync<PartyLink>(p => p.Pid == one.Player.Id && p.Vid == one.Vid, Timeout, ct);
        await first.WaitForAsync<PartyLink>(p => p.Pid == two.Player.Id && p.Vid == two.Vid, Timeout, ct);

        // Logging out unlinks: still a member, shown offline to the others
        var firstPid = one.Player.Id;
        await first.DisposeAsync();
        await leader.WaitForAsync<PartyUnlink>(p => p.Pid == firstPid, Timeout, ct);
        await second.WaitForAsync<PartyUnlink>(p => p.Pid == firstPid, Timeout, ct);

        // 3 -> 2 keeps the party (the leader and the offline member)
        await second.SendAsync(new PartyLeave { Pid = 0 }, ct);
        await second.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Party.YouLeft.Format(Language.Pt), Timeout, ct);
        await leader.WaitForAsync<PartyRemove>(p => p.Pid == two.Player.Id, Timeout, ct);
        lead.Party.Should().NotBeNull();

        // The leader leaving ends it
        await leader.SendAsync(new PartyLeave { Pid = 0 }, ct);
        await leader.WaitForAsync<PartyRemove>(p => p.Pid == lead.Player.Id, Timeout, ct);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Party.Disbanded.Format(Language.Pt), Timeout, ct);
        lead.Party.Should().BeNull();
    }

    [Fact]
    public async Task UnansweredInvite_After10Seconds_TheLeaderIsToldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, _) = await server.EnterGameAsync("grupo4", "Grupo4", ct);
        await using var _ = leader;
        var (guest, _) = await server.EnterGameAsync("grupo5", "Grupo5", ct);
        await using var __ = guest;
        var lead = server.Player("Grupo4");

        await leader.SendAsync(new PartyInviteRequest { Vid = server.Player("Grupo5").Vid }, ct);
        await guest.WaitForAsync<PartyInvite>(p => p.LeaderVid == lead.Vid, Timeout, ct);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Party.NoAnswer.Format(Language.Pt, "Grupo5"),
            Timeout + TimeSpan.FromSeconds(5), ct);

        await guest.SendAsync(new PartyInviteAnswer { LeaderVid = lead.Vid, Accept = 1 }, ct);
        await guest.SyncAsync(ct);
        lead.Party.Should().BeNull("the invite had expired");
    }

    [Fact]
    public async Task ANewParty_ShowsEachMemberOnceToEachSideAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, _) = await server.EnterGameAsync("grupo6", "Grupo6", ct);
        await using var _ = leader;
        var (guest, _) = await server.EnterGameAsync("grupo7", "Grupo7", ct);
        await using var __ = guest;
        IPlayerEntity lead = server.Player("Grupo6"), other = server.Player("Grupo7");

        await leader.SendAsync(new PartyInviteRequest { Vid = other.Vid }, ct);
        await guest.WaitForAsync<PartyInvite>(p => p.LeaderVid == lead.Vid, Timeout, ct);
        await guest.SendAsync(new PartyInviteAnswer { LeaderVid = lead.Vid, Accept = 1 }, ct);
        await guest.SyncAsync(ct);
        await leader.SyncAsync(ct);

        foreach (var (client, peer) in new[] { (leader, other), (guest, lead) })
        {
            Count<PartyAdd>(client, p => p.Pid == lead.Player.Id).Should().Be(1);
            Count<PartyAdd>(client, p => p.Pid == other.Player.Id).Should().Be(1);
            Count<PartyLink>(client, p => p.Pid == peer.Player.Id && p.Vid == peer.Vid).Should().Be(1);
            Count<PartyParameterOut>(client, _ => true).Should().Be(1);
        }

        static int Count<T>(HeadlessClient client, Func<T, bool> which)
        {
            var count = 0;
            while (client.TryTake(which, out var taken)) count += taken is null ? 0 : 1;
            return count;
        }
    }

    private static async Task JoinAsync(HeadlessClient leader, IPlayerEntity lead, HeadlessClient guest,
        IPlayerEntity guestPlayer, CancellationToken ct)
    {
        await leader.SendAsync(new PartyInviteRequest { Vid = guestPlayer.Vid }, ct);
        await guest.WaitForAsync<PartyInvite>(p => p.LeaderVid == lead.Vid, Timeout, ct);
        await guest.SendAsync(new PartyInviteAnswer { LeaderVid = lead.Vid, Accept = 1 }, ct);
        await guest.WaitForAsync<PartyAdd>(p => p.Pid == lead.Player.Id, Timeout, ct);
        await leader.WaitForAsync<PartyLink>(p => p.Pid == guestPlayer.Player.Id, Timeout, ct);
    }
}

using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>BAL-13: the leader gives roles; only the attacker has an effect (docs/design/game-loop-and-balance.md section 4.5)</summary>
public sealed class PartyRolesTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private const byte Attacker = 2;

    private static async Task JoinAsync(HeadlessClient leader, IPlayerEntity lead, HeadlessClient guest, IPlayerEntity guestPlayer,
        CancellationToken ct)
    {
        await leader.SendAsync(new PartyInviteRequest { Vid = guestPlayer.Vid }, ct);
        await guest.WaitForAsync<PartyInvite>(p => p.LeaderVid == lead.Vid, Timeout, ct);
        await guest.SendAsync(new PartyInviteAnswer { LeaderVid = lead.Vid, Accept = 1 }, ct);
        await guest.WaitForAsync<PartyAdd>(p => p.Pid == lead.Player.Id, Timeout, ct);
        await leader.WaitForAsync<PartyLink>(p => p.Pid == guestPlayer.Player.Id, Timeout, ct);
    }

    [Fact]
    public async Task TheLeaderGivesAttackers_UpToTwo_TheOthersAreRefused_AndTheBonusFollowsTheLeadersSkillAndDistanceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, _) = await server.EnterGameAsync("papel1", "Papel1", ct);
        await using var _ = leader;
        var (one, _) = await server.EnterGameAsync("papel2", "Papel2", ct);
        await using var __ = one;
        var (two, _) = await server.EnterGameAsync("papel3", "Papel3", ct);
        await using var ___ = two;
        var (three, _) = await server.EnterGameAsync("papel4", "Papel4", ct);
        await using var ____ = three;
        IPlayerEntity lead = server.Player("Papel1"), p1 = server.Player("Papel2"), p2 = server.Player("Papel3"), p3 = server.Player("Papel4");
        foreach (var (bot, member) in new[] { (one, p1), (two, p2), (three, p3) }) await JoinAsync(leader, lead, bot, member, ct);

        // a member cannot give roles
        await one.SendAsync(new PartySetState { Vid = p2.Vid, State = Attacker, Flag = 1 }, ct);
        await one.SyncAsync(ct);
        lead.Party!.Attackers.Should().BeEmpty();

        // the leader gives two; the third is refused with the limit
        await leader.SendAsync(new PartySetState { Vid = p1.Vid, State = Attacker, Flag = 1 }, ct);
        await leader.WaitForAsync<PartyUpdate>(u => u.Pid == p1.Player.Id && u.State == Attacker, Timeout, ct);
        await leader.SendAsync(new PartySetState { Vid = p2.Vid, State = Attacker, Flag = 1 }, ct);
        await leader.WaitForAsync<PartyUpdate>(u => u.Pid == p2.Player.Id && u.State == Attacker, Timeout, ct);
        await leader.SendAsync(new PartySetState { Vid = p3.Vid, State = Attacker, Flag = 1 }, ct);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.PartyRole.AttackersFull.Format(Language.Pt, 2), Timeout, ct);
        lead.Party!.Attackers.Should().Equal(p1.Player.Id, p2.Player.Id);
        await three.SyncAsync(ct);

        // the other roles are not available yet; the numbers 0 and 1 are not roles to ask for
        await leader.SendAsync(new PartySetState { Vid = p3.Vid, State = 3, Flag = 1 }, ct);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.PartyRole.NotAvailable.Format(Language.Pt), Timeout, ct);
        await leader.SendAsync(new PartySetState { Vid = p3.Vid, State = 1, Flag = 1 }, ct);
        await leader.SyncAsync(ct);
        lead.Party!.Attackers.Should().Equal(p1.Player.Id, p2.Player.Id);

        // the bonus: the leader's leadership M1 gives 35 to an attacker near the leader, nothing to the rest
        await server.OnTheTickAsync(() => lead.Skills.SetLevel(ESkill.LEADERSHIP, ESkillLevel.MASTER_M1));
        var attacker = (PlayerEntity)p1;
        var plain = (PlayerEntity)p3;
        await server.OnTheTickAsync(() =>
        {
            ((PlayerEntity)lead).PositionX = attacker.PositionX + 4_999;
            ((PlayerEntity)lead).PositionY = attacker.PositionY;
        });
        attacker.PartyBonus.Should().Be(35);
        plain.PartyBonus.Should().Be(0, "no role");
        ((PlayerEntity)lead).PartyBonus.Should().Be(0, "the leader has none");
        await server.OnTheTickAsync(() => ((PlayerEntity)lead).PositionX = attacker.PositionX + 5_000);
        attacker.PartyBonus.Should().Be(0, "at exactly 5,000 it does not count");

        // taking the role away does nothing to a member who has none, and clears the one who has it
        await server.OnTheTickAsync(() => ((PlayerEntity)lead).PositionX = attacker.PositionX);
        await leader.SendAsync(new PartySetState { Vid = p3.Vid, State = Attacker, Flag = 0 }, ct);
        await leader.SendAsync(new PartySetState { Vid = p1.Vid, State = Attacker, Flag = 0 }, ct);
        await leader.SyncAsync(ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(lead.Party!.Attackers.Count == 1), "the role of the first is taken away", ct);
        lead.Party!.Attackers.Should().Equal(p2.Player.Id);
        attacker.PartyBonus.Should().Be(0);

        // the role goes with the member who leaves
        await two.SendAsync(new PartyLeave { Pid = 0 }, ct);
        await two.WaitForAsync<PartyRemove>(p => p.Pid == p2.Player.Id, Timeout, ct);
        lead.Party!.Attackers.Should().BeEmpty();
    }
}

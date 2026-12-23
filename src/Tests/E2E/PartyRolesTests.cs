using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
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
        lead.Party!.RoleChangeIntervalMs = 0; // this test changes roles one after the other: the one-a-second limit has its own test

        // a member cannot give roles
        await one.SendAsync(new PartySetState { Vid = p2.Player.Id, State = Attacker, Flag = 1 }, ct);
        await one.SyncAsync(ct);
        lead.Party!.Attackers.Should().BeEmpty();

        // the leader gives two; the third is refused with the limit
        await leader.SendAsync(new PartySetState { Vid = p1.Player.Id, State = Attacker, Flag = 1 }, ct);
        await leader.WaitForAsync<PartyUpdate>(u => u.Pid == p1.Player.Id && u.State == Attacker, Timeout, ct);
        await leader.SendAsync(new PartySetState { Vid = p2.Player.Id, State = Attacker, Flag = 1 }, ct);
        await leader.WaitForAsync<PartyUpdate>(u => u.Pid == p2.Player.Id && u.State == Attacker, Timeout, ct);
        await leader.SendAsync(new PartySetState { Vid = p3.Player.Id, State = Attacker, Flag = 1 }, ct);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.PartyRole.AttackersFull.Format(Language.Pt, 2), Timeout, ct);
        lead.Party!.Attackers.Should().Equal(p1.Player.Id, p2.Player.Id);
        await three.SyncAsync(ct);

        // the other roles are not available yet; the numbers 0 and 1 are not roles to ask for
        await leader.SendAsync(new PartySetState { Vid = p3.Player.Id, State = 3, Flag = 1 }, ct);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.PartyRole.NotAvailable.Format(Language.Pt), Timeout, ct);
        await leader.SendAsync(new PartySetState { Vid = p3.Player.Id, State = 1, Flag = 1 }, ct);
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
        // the bonus is in every hit, so in the attack the window shows: the points go out when it comes and when it goes
        var withBonus = attacker.GetPoint(EPoint.MIN_ATTACK_DAMAGE);
        await one.WaitForAsync<CharacterPoints>(p => p.Points[(int)EPoint.MIN_ATTACK_DAMAGE] == withBonus, Timeout, ct);
        plain.PartyBonus.Should().Be(0, "no role");
        ((PlayerEntity)lead).PartyBonus.Should().Be(0, "the leader has none");
        await server.OnTheTickAsync(() => ((PlayerEntity)lead).PositionX = attacker.PositionX + 5_000);
        attacker.PartyBonus.Should().Be(0, "at exactly 5,000 it does not count");
        var without = attacker.GetPoint(EPoint.MIN_ATTACK_DAMAGE);
        without.Should().Be(withBonus - 35);
        await one.WaitForAsync<CharacterPoints>(p => p.Points[(int)EPoint.MIN_ATTACK_DAMAGE] == without, Timeout, ct);

        // taking the role away does nothing to a member who has none, and clears the one who has it
        await server.OnTheTickAsync(() => ((PlayerEntity)lead).PositionX = attacker.PositionX);
        await leader.SendAsync(new PartySetState { Vid = p3.Player.Id, State = Attacker, Flag = 0 }, ct);
        await leader.SendAsync(new PartySetState { Vid = p1.Player.Id, State = Attacker, Flag = 0 }, ct);
        await leader.SyncAsync(ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(lead.Party!.Attackers.Count == 1), "the role of the first is taken away", ct);
        lead.Party!.Attackers.Should().Equal(p2.Player.Id);
        attacker.PartyBonus.Should().Be(0);

        // the role goes with the member who leaves
        await two.SendAsync(new PartyLeave { Pid = 0 }, ct);
        await two.WaitForAsync<PartyRemove>(p => p.Pid == p2.Player.Id, Timeout, ct);
        lead.Party!.Attackers.Should().BeEmpty();
    }

    /// <summary>
    /// The role is the member's, not the session's: it stays while the member is offline (as the leader's role does) and every
    /// update the server sends when somebody enters, comes back or changes map (all go through the login of the world) carries it
    /// </summary>
    [Fact]
    public async Task TheRole_StaysWhileOffline_AndEveryUpdateOnTheWayBackCarriesItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, _) = await server.EnterGameAsync("papelb1", "PapelB1", ct);
        await using var _ = leader;
        var (one, _) = await server.EnterGameAsync("papelb2", "PapelB2", ct);
        var (two, _) = await server.EnterGameAsync("papelb3", "PapelB3", ct);
        await using var __ = two;
        IPlayerEntity lead = server.Player("PapelB1"), p1 = server.Player("PapelB2"), p2 = server.Player("PapelB3");
        await JoinAsync(leader, lead, one, p1, ct);
        await JoinAsync(leader, lead, two, p2, ct);
        await leader.SendAsync(new PartySetState { Vid = p1.Player.Id, State = Attacker, Flag = 1 }, ct);
        await leader.WaitForAsync<PartyUpdate>(u => u.Pid == p1.Player.Id && u.State == Attacker, Timeout, ct);
        var attackerId = p1.Player.Id;

        // offline: the party and the role stay
        await one.DisposeAsync();
        await leader.WaitForAsync<PartyUnlink>(p => p.Pid == attackerId, Timeout, ct);
        lead.Party!.Attackers.Should().Equal(attackerId);

        // back: the others see the attacker's icon again, and the one who comes back sees the roles of the others
        var (back, _) = await server.EnterGameAsync("papelb2", "PapelB2", ct);
        await using var ___ = back;
        await leader.WaitForAsync<PartyUpdate>(u => u.Pid == attackerId && u.State == Attacker, Timeout, ct);
        await two.WaitForAsync<PartyUpdate>(u => u.Pid == attackerId && u.State == Attacker, Timeout, ct);
        await back.WaitForAsync<PartyUpdate>(u => u.Pid == lead.Player.Id && u.State == 1, Timeout, ct);
        await back.WaitForAsync<PartyUpdate>(u => u.Pid == p2.Player.Id && u.State == 0, Timeout, ct);
    }

    [Fact]
    public void TheUpdate_AlwaysCarriesTheRole()
    {
        var party = new Pallasite.API.Game.Party.PartyData { LeaderId = 1, Attackers = [3] };

        PartyRules.Update(party, 1, 100).State.Should().Be(1, "the leader");
        PartyRules.Update(party, 3, 50).State.Should().Be(2, "an attacker");
        PartyRules.Update(party, 2, 255).State.Should().Be(0, "no role, also offline");
        PartyRules.Update(party, 3, 255).PercentHp.Should().Be(255);
    }

    /// <summary>One change a second for a leader (each writes to the whole party), counted for the ones that changed something</summary>
    [Fact]
    public async Task TheLeader_ChangesOneRoleASecondAtMostAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, _) = await server.EnterGameAsync("papelc1", "PapelC1", ct);
        await using var _ = leader;
        var (one, _) = await server.EnterGameAsync("papelc2", "PapelC2", ct);
        await using var __ = one;
        var (two, _) = await server.EnterGameAsync("papelc3", "PapelC3", ct);
        await using var ___ = two;
        IPlayerEntity lead = server.Player("PapelC1"), p1 = server.Player("PapelC2"), p2 = server.Player("PapelC3");
        await JoinAsync(leader, lead, one, p1, ct);
        await JoinAsync(leader, lead, two, p2, ct);

        await leader.SendAsync(new PartySetState { Vid = p1.Player.Id, State = Attacker, Flag = 1 }, ct);
        await leader.WaitForAsync<PartyUpdate>(u => u.Pid == p1.Player.Id && u.State == Attacker, Timeout, ct);
        await leader.SendAsync(new PartySetState { Vid = p2.Player.Id, State = Attacker, Flag = 1 }, ct);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.PartyRole.TooFast.Format(Language.Pt), Timeout, ct);
        lead.Party!.Attackers.Should().Equal(p1.Player.Id);

        await Task.Delay(1_100, ct);
        await leader.SendAsync(new PartySetState { Vid = p2.Player.Id, State = Attacker, Flag = 1 }, ct);
        await leader.WaitForAsync<PartyUpdate>(u => u.Pid == p2.Player.Id && u.State == Attacker, Timeout, ct);
        lead.Party!.Attackers.Should().Equal(p1.Player.Id, p2.Player.Id);
    }

    /// <summary>The leader's leadership falls from P to M1: the third attacker keeps the role, the bonus is the first two's only</summary>
    [Fact]
    public async Task TheThirdAttacker_KeepsTheRole_ButNotTheBonus_WhenLeadershipFallsBelowPAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (leader, _) = await server.EnterGameAsync("papeld1", "PapelD1", ct);
        await using var _ = leader;
        var members = new List<(HeadlessClient Bot, IPlayerEntity Player)>();
        for (var i = 2; i <= 4; i++)
        {
            var (bot, _) = await server.EnterGameAsync("papeld" + i, "PapelD" + i, ct);
            members.Add((bot, server.Player("PapelD" + i)));
        }

        try
        {
            IPlayerEntity lead = server.Player("PapelD1");
            foreach (var (bot, player) in members) await JoinAsync(leader, lead, bot, player, ct);
            lead.Party!.RoleChangeIntervalMs = 0;
            await server.OnTheTickAsync(() => lead.Skills.SetLevel(ESkill.LEADERSHIP, ESkillLevel.PERFECT_MASTER_P));
            foreach (var (_, player) in members)
            {
                await leader.SendAsync(new PartySetState { Vid = player.Player.Id, State = Attacker, Flag = 1 }, ct);
                await leader.WaitForAsync<PartyUpdate>(u => u.Pid == player.Player.Id && u.State == Attacker, Timeout, ct);
            }

            await server.OnTheTickAsync(() =>
            {
                foreach (var (_, player) in members)
                {
                    ((PlayerEntity)player).PositionX = ((PlayerEntity)lead).PositionX;
                    ((PlayerEntity)player).PositionY = ((PlayerEntity)lead).PositionY;
                }
            });
            members.Select(m => ((PlayerEntity)m.Player).PartyBonus).Should().Equal(72, 72, 72);

            await server.OnTheTickAsync(() => lead.Skills.SetLevel(ESkill.LEADERSHIP, ESkillLevel.MASTER_M1));

            members.Select(m => ((PlayerEntity)m.Player).PartyBonus).Should().Equal(35, 35, 0);
            lead.Party!.Attackers.Should().HaveCount(3, "the role stays");
        }
        finally
        {
            foreach (var (bot, _) in members) await bot.DisposeAsync();
        }
    }
}

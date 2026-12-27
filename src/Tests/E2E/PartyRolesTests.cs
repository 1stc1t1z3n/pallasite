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

/// <summary>CG-19: the leader gives roles; six roles, their limits and bonuses (docs/design/party-roles.md)</summary>
public sealed class PartyRolesTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private const byte Attacker = 2;
    private const byte Tank = 3;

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
    public async Task TheLeaderGivesRoles_TheLimitsAreChecked_AndTheBonusFollowsTheLeadersSkillAndDistanceAsync()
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
        await server.OnTheTickAsync(() => lead.Skills.SetLevel(ESkill.LEADERSHIP, (ESkillLevel)20));

        // a member cannot give roles
        await one.SendAsync(new PartySetState { Vid = p2.Player.Id, State = Attacker, Flag = 1 }, ct);
        await one.SyncAsync(ct);
        lead.Party!.Roles.Should().BeEmpty();

        // the leader gives an attacker and a blade fighter; a second attacker, and the defender (opens at 40), are refused with the reason
        await leader.SendAsync(new PartySetState { Vid = p1.Player.Id, State = Attacker, Flag = 1 }, ct);
        await leader.WaitForAsync<PartyUpdate>(u => u.Pid == p1.Player.Id && u.State == Attacker, Timeout, ct);
        await leader.SendAsync(new PartySetState { Vid = p2.Player.Id, State = Tank, Flag = 1 }, ct);
        await leader.WaitForAsync<PartyUpdate>(u => u.Pid == p2.Player.Id && u.State == Tank, Timeout, ct);
        await leader.SendAsync(new PartySetState { Vid = p3.Player.Id, State = Attacker, Flag = 1 }, ct);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.PartyRole.Full.Format(Language.Pt, 1, Texts.PartyRole.NameOf(Attacker).Format(Language.Pt)), Timeout, ct);
        await leader.SendAsync(new PartySetState { Vid = p3.Player.Id, State = 7, Flag = 1 }, ct);
        await leader.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.PartyRole.Locked.Format(Language.Pt, 40, Texts.PartyRole.NameOf(7).Format(Language.Pt)), Timeout, ct);
        await leader.SendAsync(new PartySetState { Vid = p3.Player.Id, State = 1, Flag = 1 }, ct); // 1 is the leader's state: not a role to ask for
        await leader.SyncAsync(ct);
        lead.Party!.Roles.Should().Equal(new Pallasite.API.Game.Party.PartyRoleHolder(p1.Player.Id, Attacker), new Pallasite.API.Game.Party.PartyRoleHolder(p2.Player.Id, Tank));

        // the bonus: near the leader at Leadership 20 the attacker gets 35 and the blade fighter 654 life; nothing for the rest
        var attacker = (PlayerEntity)p1;
        var tank = (PlayerEntity)p2;
        var plain = (PlayerEntity)p3;
        await server.OnTheTickAsync(() =>
        {
            ((PlayerEntity)lead).PositionX = attacker.PositionX + 4_999;
            ((PlayerEntity)lead).PositionY = attacker.PositionY;
            tank.PositionX = attacker.PositionX;
            tank.PositionY = attacker.PositionY;
            attacker.RoleChanged();
            tank.RoleChanged();
        });
        attacker.PartyBonus.Should().Be(35);
        tank.RoleMaxHp.Should().Be(654);
        plain.PartyBonus.Should().Be(0, "no role");
        ((PlayerEntity)lead).PartyBonus.Should().Be(0, "the leader has none");
        // the points go out when it comes: the window shows the attack with the bonus
        var withBonus = await server.ReadAsync(() => attacker.GetPoint(EPoint.MIN_ATTACK_DAMAGE));
        await one.WaitForAsync<CharacterPoints>(p => p.Points[(int)EPoint.MIN_ATTACK_DAMAGE] == withBonus, Timeout, ct);

        // far from the leader (at exactly 5,000 it does not count) the bonus goes at the next look, the role stays
        await server.OnTheTickAsync(() => ((PlayerEntity)lead).PositionX = attacker.PositionX + 5_000);
        await TestServer.WaitUntilAsync(() => Task.FromResult(attacker.PartyBonus == 0), "the look finds him far", ct);
        lead.Party!.Roles.Should().HaveCount(2);
        await server.OnTheTickAsync(() => ((PlayerEntity)lead).PositionX = attacker.PositionX);
        await TestServer.WaitUntilAsync(() => Task.FromResult(attacker.PartyBonus == 35), "and it comes back by itself", ct);

        // taking away frees the role the member really has, whichever one the packet names
        await leader.SendAsync(new PartySetState { Vid = p2.Player.Id, State = Attacker, Flag = 0 }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(lead.Party!.Roles.Count == 1), "the blade fighter's place is freed", ct);
        lead.Party!.Roles.Single().Role.Should().Be(Attacker, "the attacker was not touched");
        tank.RoleMaxHp.Should().Be(0);

        // the role goes with the member who leaves
        await one.SendAsync(new PartyLeave { Pid = 0 }, ct);
        await one.WaitForAsync<PartyRemove>(p => p.Pid == p1.Player.Id, Timeout, ct);
        lead.Party!.Roles.Should().BeEmpty();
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
        await server.OnTheTickAsync(() => lead.Skills.SetLevel(ESkill.LEADERSHIP, (ESkillLevel)10));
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
        var party = new Pallasite.API.Game.Party.PartyData { LeaderId = 1, Roles = [new Pallasite.API.Game.Party.PartyRoleHolder(3, 2)] };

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

        await server.OnTheTickAsync(() => lead.Skills.SetLevel(ESkill.LEADERSHIP, (ESkillLevel)40));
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
}

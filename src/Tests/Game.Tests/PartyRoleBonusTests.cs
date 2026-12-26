using AwesomeAssertions;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>CG-19: what a role gives a member on the tick: near, far, the leader away and back, a leader whose Leadership fell (docs/design/party-roles.md)</summary>
public class PartyRoleBonusTests
{
    private sealed class Setup : IDisposable
    {
        public TickWorld World { get; } = new(mobs: 0, players: 2, firstPlayerId: 7);
        public PlayerEntity Leader => World.Players[0];
        public PlayerEntity Member => World.Players[1];
        public PartyData Party { get; private set; } = new();

        public Setup(byte role, int leadership)
        {
            // the passives are given when the skills are loaded from the database, which this world has not
            typeof(Pallasite.Game.Skills.PlayerSkills).GetMethod("AssignDefaultPassiveSkills", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(Leader.Skills, null);
            Leader.Skills.SetLevel(ESkill.LEADERSHIP, (ESkillLevel)leadership);
            Member.PositionX = Leader.PositionX;
            Member.PositionY = Leader.PositionY;
            Party = World.Get<IPartyManager>().Join(Leader.Player.Id, Leader.Name, Member.Player.Id, Member.Name, out _)!;
            if (role != 0) World.Get<IPartyManager>().SetRole(Party, Member.Player.Id, role, true, 40, out _);
            Leader.SetParty(Party);
            Member.SetParty(Party);
        }

        /// <summary>Three seconds and a bit of ticks: every look has happened since</summary>
        public void Look()
        {
            for (var i = 0; i < 32; i++) World.Tick(100);
        }

        public void Dispose() => World.Dispose();
    }

    // what the member has of each thing a role can add: attack, life, spirit, defence, attack speed, the blocker's seconds
    private static (int Attack, uint Hp, uint Sp, uint Defence, int Speed, int Seconds) Of(PlayerEntity p) =>
        (p.PartyBonus, p.GetPoint(EPoint.MAX_HP), p.GetPoint(EPoint.MAX_SP), p.GetPoint(EPoint.DEFENCE_GRADE), p.AttackSpeed, p.RoleSkillSeconds);

    [Theory]
    //          role level power
    [InlineData(2, 40, 85)]
    [InlineData(3, 40, 1862)]
    [InlineData(4, 40, 61)]
    [InlineData(5, 40, 775)]
    [InlineData(6, 40, 7)]
    [InlineData(7, 40, 42)]
    public void ARole_GivesItsNumber_ToItsOwnThingAndNothingElse(byte role, int level, int power)
    {
        using var setup = new Setup(0, level);
        var before = Of(setup.Member);

        setup.Member.Party!.Roles = [new PartyRoleHolder(setup.Member.Player.Id, role)];
        setup.Member.RoleChanged();

        var after = Of(setup.Member);
        var expected = role switch
        {
            2 => before with { Attack = before.Attack + power },
            3 => before with { Hp = before.Hp + (uint)power },
            4 => before with { Seconds = before.Seconds + power },
            5 => before with { Sp = before.Sp + (uint)power },
            6 => before with { Speed = before.Speed + power },
            _ => before with { Defence = before.Defence + (uint)power },
        };
        after.Should().Be(expected);
        setup.Leader.RoleInUse.Should().Be(0, "the leader has none");
    }

    [Fact]
    public void FarFromTheLeader_TheBonusGoesAtTheNextLook_TheRoleStays_AndItComesBack()
    {
        using var setup = new Setup(3, 40);
        setup.Look();
        var near = Of(setup.Member);
        near.Hp.Should().BeGreaterThan(0);

        setup.Leader.PositionX = setup.Member.PositionX + 6_000;
        setup.Look();
        Of(setup.Member).Hp.Should().Be(near.Hp - 1862);
        setup.Party.Roles.Should().Equal(new PartyRoleHolder(setup.Member.Player.Id, 3)); // the role stays

        setup.Leader.PositionX = setup.Member.PositionX + 4_999;
        setup.Look();
        Of(setup.Member).Should().Be(near, "and it comes back by itself");
    }

    [Fact]
    public void ARoleJustGiven_CountsAtOnce_EvenFarAway_UntilTheNextLook()
    {
        using var setup = new Setup(0, 40);
        setup.Leader.PositionX = setup.Member.PositionX + 9_000;
        setup.Look();
        var without = Of(setup.Member);

        setup.Party.Roles = [new PartyRoleHolder(setup.Member.Player.Id, 7)];
        setup.Member.RoleChanged();
        Of(setup.Member).Defence.Should().Be(without.Defence + 42);

        setup.Look();
        Of(setup.Member).Should().Be(without, "the next look sees him far");
    }

    [Fact]
    public void WhenTheLeaderLogsOut_EveryBonusGoesAtOnce_AndComesBackWithHim()
    {
        using var setup = new Setup(3, 40);
        var with = Of(setup.Member);

        PartyRules.OnLogout(setup.Leader, setup.World.Get<IPartyManager>(), setup.World.World);

        setup.Member.RoleInUse.Should().Be(0);
        Of(setup.Member).Hp.Should().Be(with.Hp - 1862);
        setup.Party.Roles.Should().HaveCount(1, "the role stays");

        setup.Leader.SetParty(setup.Party);
        setup.Member.RoleChanged();
        Of(setup.Member).Should().Be(with);
    }

    [Fact]
    public void TheLeadersDeath_DoesNotStopTheBonus()
    {
        using var setup = new Setup(7, 40);
        var with = Of(setup.Member);

        setup.Leader.Health = 0;
        setup.Leader.Dead.Should().BeFalse("the test cannot kill him: it is the bonus that is asked about");
        setup.Look();

        Of(setup.Member).Should().Be(with);
    }

    [Fact]
    public void WhenTheLeadershipFalls_TheRoleStays_WithTheSmallerNumber()
    {
        using var setup = new Setup(2, 40);
        setup.Member.PartyBonus.Should().Be(85);

        setup.Leader.Skills.SetLevel(ESkill.LEADERSHIP, (ESkillLevel)20);
        setup.Look();

        setup.Member.PartyBonus.Should().Be(40);
        setup.Party.Roles.Should().HaveCount(1);
    }

    [Fact]
    public void TheMemberWhoLeaves_LosesTheBonusAtOnce()
    {
        using var setup = new Setup(5, 40);
        setup.Member.RoleInUse.Should().Be(5);

        setup.Party.Roles = [];
        setup.Member.SetParty(null);

        setup.Member.RoleInUse.Should().Be(0);
    }
}

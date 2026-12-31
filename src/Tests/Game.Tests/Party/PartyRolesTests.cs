using AwesomeAssertions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>CG-19: the roles of a party, their power and limits, and the attack bonus (docs/design/social/party-roles.md)</summary>
public class PartyRolesTests
{
    // What a role gives is base + factor x k, k being OUR class-skill table at the leader's level (CG-19: the table is our own choice, not a copy)
    // What a role gives is base + factor x k, k being the Leadership's own small table (the known points: 5, 10, 20, 30 and 40; the rest on the lines between)
    [Theory]
    //          role level power
    [InlineData(2, 5, 15)] [InlineData(2, 10, 20)] [InlineData(2, 20, 35)] [InlineData(2, 30, 50)] [InlineData(2, 40, 72)] [InlineData(2, 99, 72)] // attacker: the public numbers
    [InlineData(2, 0, 10)] [InlineData(2, 15, 27)] [InlineData(2, 35, 61)] // attacker: on the lines between
    [InlineData(3, 20, 654)] [InlineData(3, 30, 1016)] [InlineData(3, 40, 1548)] // blade fighter: maximum life
    [InlineData(4, 25, 29)] [InlineData(4, 40, 51)] // blocker: seconds
    [InlineData(5, 35, 535)] [InlineData(5, 40, 645)] // skill master: maximum spirit
    [InlineData(6, 20, 3)] [InlineData(6, 40, 6)] // berserker: attack speed
    [InlineData(7, 40, 36)] // defender: defence
    [InlineData(0, 40, 0)] [InlineData(1, 40, 0)] [InlineData(8, 40, 0)] // not a role a member can have
    public void ThePower_IsTheBaseAndTheFactorTimesTheLeadershipsOwnTable(byte role, int level, int power) =>
        PartyRoles.Power(role, level).Should().Be(power);

    [Fact]
    public void TheTable_GrowsWithTheLevel_FromZero()
    {
        PartyRoles.K(0).Should().Be(0);
        Enumerable.Range(1, 40).Select(PartyRoles.K).Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
    }

    [Theory]
    //          role opens
    [InlineData(2, 10)] [InlineData(3, 20)] [InlineData(4, 25)] [InlineData(5, 35)] [InlineData(6, 20)] [InlineData(7, 40)]
    public void EachRole_OpensAtItsLeadership_WithNoPlaceBefore(byte role, int opens)
    {
        PartyRoles.OpensAt(role).Should().Be(opens);
        PartyRoles.Places(role, opens - 1).Should().Be(0);
        PartyRoles.Places(role, opens).Should().Be(1);
    }

    [Theory]
    [InlineData(9, 0)] [InlineData(10, 1)] [InlineData(19, 1)] [InlineData(20, 3)] [InlineData(25, 4)] [InlineData(35, 5)] [InlineData(39, 5)] [InlineData(40, 7)]
    public void TheRolesInAll_GrowWithTheLeadership(int level, int total) => PartyRoles.TotalPlaces(level).Should().Be(total);

    [Theory]
    [InlineData(10, 1)] [InlineData(39, 1)] [InlineData(40, 2)]
    public void TheAttackers_AreOne_AndTwoFrom40(int level, int places) => PartyRoles.Places(2, level).Should().Be(places);

    [Fact]
    public void TheRoleNumbers_AreTheClientsOnes()
    {
        PartyRoles.AttackerState.Should().Be(2);
        (PartyRoles.TankState, PartyRoles.BlockerState, PartyRoles.SkillMasterState, PartyRoles.BerserkerState, PartyRoles.DefenderState)
            .Should().Be(((byte)3, (byte)4, (byte)5, (byte)6, (byte)7));
        PartyRoles.LastRole.Should().Be(7);
    }

    // ---- the rules of giving a role

    private static (PartyManager Manager, PartyData Party) Party(int members = 8)
    {
        var manager = new PartyManager(TimeProvider.System);
        PartyData? party = null;
        for (uint i = 2; i < 2 + members - 1; i++) party = manager.Join(1, "Leader", i, "M" + i, out _);
        return (manager, party!);
    }

    [Fact]
    public void Give_UpToTheLimit_ThenFull_AndTakingAwayMakesRoom()
    {
        var (manager, party) = Party();

        manager.SetRole(party, 2, 2, true, 10, out _).Should().Be(PartyRoleResult.Changed);
        manager.SetRole(party, 3, 2, true, 10, out _).Should().Be(PartyRoleResult.Full, "one attacker until 40");
        manager.SetRole(party, 2, 2, true, 10, out _).Should().Be(PartyRoleResult.Same);
        manager.SetRole(party, 3, 2, true, 40, out _).Should().Be(PartyRoleResult.Changed, "the leader is at 40");
        manager.SetRole(party, 4, 2, true, 40, out _).Should().Be(PartyRoleResult.Full);
        manager.SetRole(party, 2, 2, false, 40, out var freed).Should().Be(PartyRoleResult.Changed);
        freed.Should().Be(2);
        manager.SetRole(party, 2, 2, false, 40, out _).Should().Be(PartyRoleResult.Same, "taking what the member does not have does nothing");
        manager.SetRole(party, 4, 2, true, 40, out _).Should().Be(PartyRoleResult.Changed);
        party.Attackers.Should().Equal(3u, 4u);
    }

    [Fact]
    public void ARoleNotYetOpen_IsLocked()
    {
        var (manager, party) = Party();

        manager.SetRole(party, 2, 3, true, 19, out _).Should().Be(PartyRoleResult.Locked);
        manager.SetRole(party, 2, 7, true, 39, out _).Should().Be(PartyRoleResult.Locked);
        manager.SetRole(party, 2, 3, true, 20, out _).Should().Be(PartyRoleResult.Changed);
        party.Roles.Should().Equal(new PartyRoleHolder(2, 3));
    }

    [Fact]
    public void AMember_HasOneRole_AndMustHaveItTakenFirst()
    {
        var (manager, party) = Party();
        manager.SetRole(party, 2, 2, true, 40, out _);

        manager.SetRole(party, 2, 7, true, 40, out _).Should().Be(PartyRoleResult.HasRole);
        manager.SetRole(party, 2, 2, false, 40, out _);
        manager.SetRole(party, 2, 7, true, 40, out _).Should().Be(PartyRoleResult.Changed);
    }

    [Fact]
    public void TakingAway_FreesTheRoleTheMemberReallyHas_NotTheOneThePacketNames()
    {
        var (manager, party) = Party();
        manager.SetRole(party, 2, 3, true, 40, out _); // member 2 is the blade fighter
        manager.SetRole(party, 3, 2, true, 40, out _); // member 3 is an attacker

        // the packet says "take the attacker role from member 2": he has none, so the place of the attacker is not freed, and his own is
        manager.SetRole(party, 2, 2, false, 40, out var freed).Should().Be(PartyRoleResult.Changed);

        freed.Should().Be(3, "the blade fighter's place is the one that is freed");
        party.Roles.Should().Equal(new PartyRoleHolder(3, 2));
        manager.SetRole(party, 4, 3, true, 40, out _).Should().Be(PartyRoleResult.Changed, "that place is free now");
        manager.SetRole(party, 5, 2, true, 40, out _).Should().Be(PartyRoleResult.Changed, "the second attacker place was never taken by the false request");
        manager.SetRole(party, 6, 2, true, 40, out _).Should().Be(PartyRoleResult.Full);
    }

    [Fact]
    public void WhenTheLeadershipFell_TheRolesStay_AndOnlyNewOnesAreRefused()
    {
        var (manager, party) = Party();
        manager.SetRole(party, 2, 2, true, 40, out _);
        manager.SetRole(party, 3, 2, true, 40, out _);
        manager.SetRole(party, 4, 7, true, 40, out _);

        // the leader's level is 20 now: three roles in all, and he holds three
        manager.SetRole(party, 5, 3, true, 20, out _).Should().Be(PartyRoleResult.TotalFull);
        party.Roles.Should().HaveCount(3);
        PartyRoles.Power(2, 20).Should().Be(35, "the attackers keep the role, with the smaller number");
        manager.SetRole(party, 2, 2, false, 20, out _).Should().Be(PartyRoleResult.Changed);
        manager.SetRole(party, 5, 3, true, 20, out _).Should().Be(PartyRoleResult.Changed);
    }

    [Fact]
    public void TheLeaderAndStrangers_CannotHoldARole()
    {
        var (manager, party) = Party();

        manager.SetRole(party, 1, 2, true, 40, out _).Should().Be(PartyRoleResult.NotAMember);
        manager.SetRole(party, 99, 2, true, 40, out _).Should().Be(PartyRoleResult.NotAMember);
        manager.SetRole(party, 2, 1, true, 40, out _).Should().Be(PartyRoleResult.NotAMember, "1 is the leader's state, not a role to give");
        manager.SetRole(party, 2, 8, true, 40, out _).Should().Be(PartyRoleResult.NotAMember);
        party.Roles.Should().BeEmpty();
    }

    [Fact]
    public void TheRole_GoesWhenTheMemberLeaves_AndThePlaceIsFree()
    {
        var (manager, party) = Party();
        manager.SetRole(party, 2, 2, true, 10, out _);

        manager.RemoveMember(party, 2);

        party.Attackers.Should().BeEmpty();
        manager.SetRole(party, 3, 2, true, 10, out _).Should().Be(PartyRoleResult.Changed);
    }

    // ---- where the bonus comes in: the worked examples of section 4.5 (no race, class or element bonus; victim defense bonus 0)

    [Theory]
    //   level dx vdx grade draw upg  atk% def  bonus  hit  without
    [InlineData(30, 40, 20, 120, 45, 10, 0, 50, 30, 163, 133)]
    [InlineData(30, 40, 20, 120, 45, 10, 0, 50, 35, 168, 133)]
    [InlineData(50, 60, 40, 220, 80, 15, 20, 120, 50, 326, 266)]
    [InlineData(50, 60, 40, 220, 80, 15, 20, 120, 0, 266, 266)]
    [InlineData(75, 45, 60, 330, 110, 38, 0, 230, 72, 320, 248)]
    [InlineData(75, 90, 60, 290, 95, 27, 35, 230, 40, 423, 369)]
    [InlineData(90, 60, 90, 360, 140, 50, 10, 300, 15, 344, 328)]
    [InlineData(90, 60, 90, 360, 140, 50, 10, 300, 0, 328, 328)]
    public void TheHit_WithAndWithoutTheRole_IsTheWorkedExample(uint level, uint dx, uint victimDx, uint grade, int draw,
        int upgrade, uint attackBonus, uint defence, int bonus, int hit, int without)
    {
        foreach (var (party, expected) in new[] { (bonus, hit), (0, without) })
        {
            var attacker = new Fighter(1)
            {
                [EPoint.LEVEL] = level, [EPoint.DX] = dx, [EPoint.ATTACK_GRADE] = grade, [EPoint.ATTACK_BONUS] = attackBonus,
                MinDamage = draw, MaxDamage = draw, Upgrade = upgrade, Bonus = party,
            };
            var victim = new Fighter(2) { [EPoint.LEVEL] = level, [EPoint.DX] = victimDx, [EPoint.DEFENCE_GRADE] = defence };

            attacker.Attack(victim);

            victim.LastBase.Should().Be(expected);
        }
    }

    private sealed class Fighter(uint vid) : Entity(Substitute.For<IAnimationManager>(), vid)
    {
        private readonly Dictionary<EPoint, uint> _points = [];

        public int MinDamage { get; init; }
        public int MaxDamage { get; init; }
        public int Upgrade { get; init; }
        public int Bonus { get; init; }
        public int LastBase { get; private set; }

        public uint this[EPoint point]
        {
            get => GetPoint(point);
            set => _points[point] = value;
        }

        protected override int PartyAttackBonus() => Bonus;
        public override EEntityType Type => EEntityType.MONSTER;
        public override byte HealthPercentage => 100;
        public override EBattleType GetBattleType() => EBattleType.MELEE;
        public override int GetMinDamage() => MinDamage;
        public override int GetMaxDamage() => MaxDamage;
        public override int GetBonusDamage() => Upgrade;
        public override uint GetPoint(EPoint point) => _points.GetValueOrDefault(point);
        public override void SetPoint(EPoint point, uint value) => _points[point] = value;
        public override void AddPoint(EPoint point, int value) => _points[point] = (uint)(GetPoint(point) + value);

        public override int Damage(IEntity? attacker, EDamageType damageType, int damage)
        {
            Health = int.MaxValue;
            LastBase = damage;
            return base.Damage(attacker, damageType, damage);
        }

        protected override void OnNewNearbyEntity(IEntity entity) { }
        protected override void OnRemoveNearbyEntity(IEntity entity) { }
        public override void OnDespawn() { }
        public override void ShowEntity(IConnection connection) { }
        public override void HideEntity(IConnection connection) { }
    }

    [Theory]
    [InlineData(double.NegativeInfinity, 0.0, false)] // never changed one
    [InlineData(5_000.0, 5_999.9, true)]
    [InlineData(5_000.0, 6_000.0, false)] // a second is enough
    [InlineData(5_000.0, 5_000.0, true)]
    public void TheLeader_ChangesOneRoleASecondAtMost(double last, double now, bool tooSoon)
    {
        var party = new PartyData { LeaderId = 1, RoleChangedAtMs = last };

        PartyRoles.TooSoon(party, now).Should().Be(tooSoon);
    }
}

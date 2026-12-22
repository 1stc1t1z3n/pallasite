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

/// <summary>BAL-13: the roles of a party and the attack bonus (docs/design/game-loop-and-balance.md section 4.5)</summary>
public class PartyRolesTests
{
    [Theory]
    [InlineData(0, 0)] [InlineData(4, 0)] [InlineData(5, 15)] [InlineData(6, 17)] [InlineData(7, 18)] [InlineData(8, 19)]
    [InlineData(9, 20)] [InlineData(10, 20)] [InlineData(11, 21)] [InlineData(12, 22)] [InlineData(13, 24)] [InlineData(14, 25)]
    [InlineData(15, 25)] [InlineData(16, 27)] [InlineData(17, 28)] [InlineData(18, 28)] [InlineData(19, 30)]
    [InlineData(20, 35)] [InlineData(21, 35)] [InlineData(22, 37)] [InlineData(23, 38)] [InlineData(24, 38)] [InlineData(25, 40)]
    [InlineData(26, 41)] [InlineData(27, 43)] [InlineData(28, 44)] [InlineData(29, 46)]
    [InlineData(30, 50)] [InlineData(31, 52)] [InlineData(32, 53)] [InlineData(33, 55)] [InlineData(34, 56)] [InlineData(35, 59)]
    [InlineData(36, 60)] [InlineData(37, 62)] [InlineData(38, 65)] [InlineData(39, 67)] [InlineData(40, 72)]
    public void TheBonus_IsTheTableOfTheLeadersLevel(int level, int bonus) =>
        PartyRoles.AttackBonus((ESkillLevel)level).Should().Be(bonus);

    [Theory]
    [InlineData(0, 2)] [InlineData(19, 2)] [InlineData(39, 2)] [InlineData(40, 3)]
    public void TheAttackers_AreTwo_AndThreeAtP(int level, int max) =>
        PartyRoles.MaxAttackers((ESkillLevel)level).Should().Be(max);

    [Fact]
    public void TheRoleNumbers_AreTheClientsOnes()
    {
        PartyRoles.AttackerState.Should().Be(2);
        PartyRoles.LastRole.Should().Be(7);
    }

    // ---- the rules of giving a role

    private static (PartyManager Manager, PartyData Party) Party(int members = 5)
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

        manager.SetAttacker(party, 2, true, 2).Should().Be(PartyRoleResult.Changed);
        manager.SetAttacker(party, 3, true, 2).Should().Be(PartyRoleResult.Changed);
        manager.SetAttacker(party, 4, true, 2).Should().Be(PartyRoleResult.Full);
        manager.SetAttacker(party, 3, true, 2).Should().Be(PartyRoleResult.Same);
        manager.SetAttacker(party, 4, true, 3).Should().Be(PartyRoleResult.Changed, "the leader is at P");
        manager.SetAttacker(party, 2, false, 3).Should().Be(PartyRoleResult.Changed);
        manager.SetAttacker(party, 2, false, 3).Should().Be(PartyRoleResult.Same, "taking what the member does not have does nothing");
        party.Attackers.Should().Equal(3u, 4u);
    }

    [Fact]
    public void TheLeaderAndStrangers_CannotHoldARole()
    {
        var (manager, party) = Party();

        manager.SetAttacker(party, 1, true, 2).Should().Be(PartyRoleResult.NotAMember);
        manager.SetAttacker(party, 99, true, 2).Should().Be(PartyRoleResult.NotAMember);
        party.Attackers.Should().BeEmpty();
    }

    [Fact]
    public void TheRole_GoesWhenTheMemberLeaves()
    {
        var (manager, party) = Party();
        manager.SetAttacker(party, 2, true, 2);

        manager.RemoveMember(party, 2);

        party.Attackers.Should().BeEmpty();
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

        public override int Damage(IEntity attacker, EDamageType damageType, int damage)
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

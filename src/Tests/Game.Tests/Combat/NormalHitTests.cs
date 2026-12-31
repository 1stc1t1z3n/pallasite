using AwesomeAssertions;
using CsCheck;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Game.Tests;

/// <summary>
/// BAL-06: normal hits as the original (attack rating, melee damage and damage).
/// The expected values are worked out by hand from the original's formulas, step by step in each test.
/// </summary>
public class NormalHitTests
{
    /// <summary>
    /// Level 10, DX 30, attack grade 100, weapon 50-50 (the roll is always 50, × 2 = 100). Hit rate: both ratings are
    /// min(90, (30 × 4 + 10 × 2) / 6) = 23, so (23 + 210) / 300 − (2 × 23 + 5) / (23 + 95) × 0.3 = 0.6470.
    /// Attack: (100 + 100 − 20) × 0.6470 = 116.46 → 116, + 2 × 10 = 136.
    /// </summary>
    private const int BASE_HIT = 136;

    private static Fighter Attacker(uint attackBonus = 0, uint critical = 0) => new(1)
    {
        [EPoint.LEVEL] = 10, [EPoint.DX] = 30, [EPoint.ATTACK_GRADE] = 100,
        [EPoint.ATTACK_BONUS] = attackBonus, [EPoint.CRITICAL_PERCENTAGE] = critical,
        MinDamage = 50, MaxDamage = 50,
    };

    private static Fighter Victim(uint level = 10) => new(2) { [EPoint.LEVEL] = level, [EPoint.DX] = 30 };

    [Fact]
    public void AttackBonus_BelowHundredPercent_Counts()
    {
        var victim = Victim();

        Attacker(attackBonus: 30).Attack(victim);

        victim.LastBase.Should().Be(176, "136 × (100 + 30) / 100 = 176.8 → 176");
    }

    [Fact]
    public void HitRate_UsesTheAttackersLevelForTheVictimLikeTheOriginal()
    {
        // With the victim's own level (90) its rating would be min(90, (120 + 180) / 6) = 50 and the hit 120
        var victim = Victim(level: 90);

        Attacker().Attack(victim);

        victim.LastBase.Should().Be(BASE_HIT);
    }

    [Fact]
    public void Critical_OnNormalHits_IsTheRawPercentage()
    {
        // 100 % raw: every normal hit is critical (the skills' soft cap would make it 5 + 90 / 4 = 27 %)
        var attacker = Attacker(critical: 100);
        var victim = Victim();

        for (var i = 0; i < 30; i++)
        {
            attacker.Attack(victim);
            victim.LastDealt.Should().Be(2 * BASE_HIT);
        }
    }

    [Fact]
    public void Critical_LessTheVictimsResistance()
    {
        var attacker = Attacker(critical: 30);
        var victim = Victim();
        victim[EPoint.RESIST_CRITICAL] = 30;

        for (var i = 0; i < 30; i++)
        {
            attacker.Attack(victim);
            victim.LastDealt.Should().Be(BASE_HIT);
        }
    }

    [Fact]
    public void Damage_IsNeverNegative_AndACriticalAtMostDoubles()
    {
        Gen.UInt[0, 150].Array[10].Sample(s =>
        {
            var attacker = new Fighter(1)
            {
                [EPoint.LEVEL] = s[0] + 1, [EPoint.DX] = s[1], [EPoint.ATTACK_GRADE] = s[2],
                [EPoint.ATTACK_BONUS] = s[3], [EPoint.CRITICAL_PERCENTAGE] = s[4] % 101,
                MinDamage = (int)s[5], MaxDamage = (int)(s[5] + s[6]),
            };
            var victim = new Fighter(2)
            {
                [EPoint.LEVEL] = s[7] + 1, [EPoint.DX] = s[8], [EPoint.DEFENCE_GRADE] = s[9] * 4,
            };

            attacker.Attack(victim);

            victim.LastBase.Should().BePositive();
            victim.LastDealt.Should().BeOneOf(victim.LastBase, 2 * victim.LastBase);
        });
    }

    /// <summary>BAL-14: the victim's resistance (items and the passive are one point) lowers the chance of a penetrating hit</summary>
    [Theory]
    [InlineData(30u, 0u, false, 30u)] // normal hit: the raw percentage
    [InlineData(30u, 10u, false, 20u)]
    [InlineData(30u, 30u, false, 0u)]
    [InlineData(30u, 40u, false, 0u)] // never below zero
    [InlineData(100u, 0u, false, 100u)]
    [InlineData(30u, 5u, true, 5u)] // skill: the soft cap first (30 gives 10), then the resistance
    [InlineData(30u, 10u, true, 0u)]
    [InlineData(30u, 0u, true, 10u)]
    [InlineData(10u, 0u, true, 5u)]
    [InlineData(0u, 0u, false, 0u)]
    public void PenetrateChance_IsThePercentageLessTheResistance(uint percentage, uint resist, bool skill, uint expected) =>
        Entity.PenetrateChance(percentage, resist, skill).Should().Be(expected);

    [Fact]
    public void Penetration_OnNormalHits_FallsWithTheVictimsResistance()
    {
        var attacker = Attacker();
        attacker[EPoint.PENETRATE_PERCENTAGE] = 100;
        var victim = Victim();
        victim[EPoint.DEFENCE_GRADE] = 50;

        attacker.Attack(victim);
        (victim.LastDealt - victim.LastBase).Should().Be(50, "no resistance: the defence is added back every time");

        victim[EPoint.RESIST_PENETRATE] = 100;
        for (var i = 0; i < 30; i++)
        {
            attacker.Attack(victim);
            victim.LastDealt.Should().Be(victim.LastBase, "a resistance of 100 % never lets a normal hit through");
        }
    }

    /// <summary>
    /// BAL-13: the hit rate step truncates toward zero, as the original. With the same ratings as
    /// <see cref="BASE_HIT"/> (rate 0.6470): (grade + 2 × weapon − 20) × 0.6470, then + 20. Before, Math.Floor gave
    /// one less whenever the first part was negative.
    /// </summary>
    [Theory]
    [InlineData(0, 0, 8)] // −20 × 0.647 = −12.94 → −12 (floor −13 gave 7)
    [InlineData(0, 5, 14)] // −10 × 0.647 = −6.47 → −6 (floor −7 gave 13)
    [InlineData(10, 2, 17)] // −6 × 0.647 = −3.88 → −3 (floor −4 gave 16)
    [InlineData(20, 0, 20)] // 0
    [InlineData(100, 50, BASE_HIT)] // 180 × 0.647 = 116.46 → 116, the same either way
    public void HitRate_TruncatesTowardZero(uint grade, int weapon, int expected)
    {
        var attacker = new Fighter(1)
        {
            [EPoint.LEVEL] = 10, [EPoint.DX] = 30, [EPoint.ATTACK_GRADE] = grade,
            MinDamage = weapon, MaxDamage = weapon,
        };
        var victim = Victim();

        attacker.Attack(victim);

        victim.LastBase.Should().Be(expected);
    }

    /// <summary>A melee entity with settable points that records the last hit it took</summary>
    private sealed class Fighter(uint vid) : Entity(Substitute.For<IAnimationManager>(), vid)
    {
        private readonly Dictionary<EPoint, uint> _points = [];

        public int MinDamage { get; init; }
        public int MaxDamage { get; init; }
        public int LastBase { get; private set; }
        public int LastDealt { get; private set; }

        public uint this[EPoint point]
        {
            get => GetPoint(point);
            set => _points[point] = value;
        }

        public override EEntityType Type => EEntityType.MONSTER;
        public override byte HealthPercentage => 100;
        public override EBattleType GetBattleType() => EBattleType.MELEE;
        public override int GetMinDamage() => MinDamage;
        public override int GetMaxDamage() => MaxDamage;
        public override int GetBonusDamage() => 0;
        public override uint GetPoint(EPoint point) => _points.GetValueOrDefault(point);
        public override void SetPoint(EPoint point, uint value) => _points[point] = value;
        public override void AddPoint(EPoint point, int value) => _points[point] = (uint)(GetPoint(point) + value);

        public override int Damage(IEntity? attacker, EDamageType damageType, int damage)
        {
            Health = int.MaxValue; // never dies: every test hits again
            LastBase = damage;
            LastDealt = base.Damage(attacker, damageType, damage);
            return LastDealt;
        }

        protected override void OnNewNearbyEntity(IEntity entity)
        {
        }

        protected override void OnRemoveNearbyEntity(IEntity entity)
        {
        }

        public override void OnDespawn()
        {
        }

        public override void ShowEntity(IConnection connection)
        {
        }

        public override void HideEntity(IConnection connection)
        {
        }
    }
}

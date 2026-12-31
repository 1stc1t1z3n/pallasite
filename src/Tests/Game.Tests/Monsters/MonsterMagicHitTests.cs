using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// The magic hit of a monster (battle type MAGIC): the value of the melee hit, less the defence in full, under 3 turned into 1 to 5, then the
/// victim's resistance to magic; it goes as a skill's hit, so block and dodge do not stop it and the defence against skills counts
/// </summary>
public class MonsterMagicHitTests
{
    private static MonsterEntity Mob(EBattleType type, Action<MonsterData>? shape = null, Action<IServiceCollection>? services = null)
    {
        var data = new MonsterData
        {
            Id = 101, BattleType = type, Level = 10, Hp = 1000, Defence = 10, St = 10, Dx = 10, Ht = 10, DamageRange = [10, 20], AttackRange = 600,
            DamageMultiply = 1, Resists = new byte[11], Enchantments = new byte[6],
        };
        shape?.Invoke(data);
        var monsters = Substitute.For<IMonsterManager>();
        monsters.GetMonster(101).Returns(data);
        var collection = new ServiceCollection().AddLogging().AddSingleton(monsters).AddSingleton(Substitute.For<IDropProvider>())
            .AddSingleton(Substitute.For<IAnimationManager>()).AddSingleton(Substitute.For<IWorld>());
        services?.Invoke(collection);
        var provider = collection.BuildServiceProvider();
        return new MonsterEntity(monsters, Substitute.For<IDropProvider>(), Substitute.For<IAnimationManager>(), provider, Substitute.For<IMap>(),
            NullLogger.Instance, 101, 0, 0) { Random = FixedRandom.Lowest };
    }

    private static Victim Target(Action<Victim>? shape = null)
    {
        var victim = new Victim { Random = FixedRandom.Lowest };
        victim[EPoint.DEFENCE_GRADE] = 0;
        shape?.Invoke(victim);
        return victim;
    }

    /// <summary>What a hit of this kind of monster does to this victim: the type and the value that reached it, and what it took off</summary>
    private static (EDamageType? Type, int Sent, long Lost) Hit(MonsterEntity mob, Victim victim)
    {
        victim.Health = 1_000_000;
        mob.Attack(victim);
        return (victim.LastType, victim.LastSent, 1_000_000 - victim.Health);
    }

    [Fact]
    public void ABoltWhoseDamageFails_LeavesNoMarkOnTheMonster()
    {
        var mob = Mob(EBattleType.MAGIC);

        var hit = () => mob.Attack(Target(v => v.Throws = true));

        hit.Should().Throw<InvalidOperationException>();
        mob.Bolting.Should().BeFalse("its skills and its poison would count as plain hits");
    }

    [Fact]
    public void ItDoesDamage_AsTheMeleeHitLessTheDefenceIs()
    {
        var melee = Hit(Mob(EBattleType.MELEE), Target(v => v[EPoint.DEFENCE_GRADE] = 0));
        var magic = Hit(Mob(EBattleType.MAGIC), Target(v => v[EPoint.DEFENCE_GRADE] = 0));

        melee.Sent.Should().BeGreaterThan(3);
        magic.Type.Should().Be(EDamageType.MAGIC);
        magic.Sent.Should().Be(melee.Sent, "the same value: the same two draws, the same levels");
        magic.Lost.Should().Be(magic.Sent);
    }

    [Fact]
    public void MoreDefence_LowersIt_OneForOne_AndTheFloorIsOneToFive()
    {
        var none = Hit(Mob(EBattleType.MAGIC), Target());
        var some = Hit(Mob(EBattleType.MAGIC), Target(v => v[EPoint.DEFENCE_GRADE] = 10));
        var bonus = Hit(Mob(EBattleType.MAGIC), Target(v => { v[EPoint.DEFENCE_GRADE] = 10; v[EPoint.DEFENCE_BONUS] = 100; }));
        var walled = Hit(Mob(EBattleType.MAGIC), Target(v => v[EPoint.DEFENCE_GRADE] = 100_000));

        some.Sent.Should().Be(none.Sent - 10, "the defence takes off in full");
        bonus.Sent.Should().Be(none.Sent - 20, "with its bonus");
        walled.Sent.Should().Be(1, "under 3 becomes 1 to 5: the lowest draw");

        var top = Mob(EBattleType.MAGIC);
        top.Random = FixedRandom.Highest;
        Hit(top, Target(v => v[EPoint.DEFENCE_GRADE] = 100_000)).Sent.Should().Be(5, "and the highest");
    }

    [Theory]
    [InlineData(0, 1.0)]
    [InlineData(50, 0.5)]
    [InlineData(100, 0.0)]
    [InlineData(120, 0.0)] // never a heal
    public void TheResistanceToMagic_TakesItsShareOff(uint resist, double kept)
    {
        var plain = Hit(Mob(EBattleType.MAGIC), Target()).Sent;
        plain.Should().BeGreaterThan(3, "there is a hit to take a share of");
        var hit = Hit(Mob(EBattleType.MAGIC), Target(v => v[EPoint.RESIST_MAGIC] = resist));

        hit.Sent.Should().Be((int)(plain * kept));
        hit.Lost.Should().BeGreaterThanOrEqualTo(0, "a heal never");
    }

    [Fact]
    public void TheResistanceToSwordsOrArrows_PlaysNoPart()
    {
        var plain = Hit(Mob(EBattleType.MAGIC), Target()).Sent;
        Hit(Mob(EBattleType.MAGIC), Target(v =>
        {
            foreach (var p in new[] { EPoint.RESIST_SWORD, EPoint.RESIST_TWO_HANDED, EPoint.RESIST_DAGGER, EPoint.RESIST_BELL, EPoint.RESIST_FAN, EPoint.RESIST_BOW }) v[p] = 90;
        })).Sent.Should().Be(plain);
    }

    [Fact]
    public void AHundredOfBlockAndDodge_StopAMeleeHit_ButNotThisOne()
    {
        void Guarded(Victim v) { v[EPoint.BLOCK] = 100; v[EPoint.DODGE] = 100; }

        Hit(Mob(EBattleType.MELEE), Target(Guarded)).Lost.Should().Be(0, "blocked");
        Hit(Mob(EBattleType.MAGIC), Target(Guarded)).Lost.Should().BeGreaterThan(0, "a skill's hit has neither");
    }

    [Theory]
    [InlineData(0, 1.0)]
    [InlineData(50, 0.5)]
    [InlineData(100, 0.01)] // 99 % at most
    public void TheDefenceAgainstSkills_Counts(uint defend, double kept)
    {
        var plain = Hit(Mob(EBattleType.MAGIC), Target()).Lost;
        Hit(Mob(EBattleType.MAGIC), Target(v => v[EPoint.SKILL_DEFEND_BONUS] = defend)).Lost.Should().Be((long)(plain * kept));
    }

    [Fact]
    public void TheElement_TheEventRate_AndTheMultiplier_EachCountOnce()
    {
        var plain = Hit(Mob(EBattleType.MAGIC), Target()).Sent;

        var fire = Hit(Mob(EBattleType.MAGIC, d => d.RaceFlag = (uint)ERaceFlags.ATTACK_FIRE), Target(v => v[EPoint.RESIST_FIRE] = 50)).Sent;
        fire.Should().BeLessThan(plain, "the element the victim resists");

        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Game:Battle:MobDamageRate"] = "200" }).Build();
        var event2 = Hit(Mob(EBattleType.MAGIC, services: s => s.AddSingleton<IConfiguration>(config).AddGameOptions()), Target()).Sent;
        event2.Should().BeGreaterThan(plain, "the event rate");

        var twice = Hit(Mob(EBattleType.MAGIC, d => d.DamageMultiply = 2), Target()).Sent;
        twice.Should().BeGreaterThan(plain, "the monster's multiplier");

        // and each one is what the melee hit takes from it
        Hit(Mob(EBattleType.MELEE, d => d.RaceFlag = (uint)ERaceFlags.ATTACK_FIRE), Target(v => v[EPoint.RESIST_FIRE] = 50)).Sent.Should().Be(fire);
        Hit(Mob(EBattleType.MELEE, d => d.DamageMultiply = 2), Target()).Sent.Should().Be(twice);
    }

    [Fact]
    public void NothingOnTheDead()
    {
        var victim = Target();
        victim.Health = 1_000_000;
        victim.Die();
        Mob(EBattleType.MAGIC).Attack(victim);
        victim.LastType.Should().BeNull();
    }

    /// <summary>The battle types of the data: each does its damage (the others are the melee, the arrow and the bolt)</summary>
    [Theory]
    [InlineData(EBattleType.MELEE)]
    [InlineData(EBattleType.RANGE)]
    [InlineData(EBattleType.MAGIC)]
    [InlineData(EBattleType.POWER)]
    [InlineData(EBattleType.TANKER)]
    [InlineData(EBattleType.SUPER_POWER)]
    [InlineData(EBattleType.SUPER_TANKER)]
    public void EveryBattleType_DoesDamage(EBattleType type) =>
        Hit(Mob(type), Target()).Lost.Should().BeGreaterThan(0);

    /// <summary>Its hit allocates no more than the archer's</summary>
    [Fact]
    public void ItAllocatesNoMoreThanTheArcher()
    {
        long Bytes(EBattleType type)
        {
            var mob = Mob(type);
            var victim = Target();
            victim.Health = long.MaxValue / 2;
            for (var i = 0; i < 100; i++) mob.Attack(victim);
            return AllocationProbe.Bytes(() => { for (var i = 0; i < 1000; i++) mob.Attack(victim); });
        }

        var magic = Bytes(EBattleType.MAGIC);
        magic.Should().BeGreaterThan(0, "the packet is made, as the archer's");
        magic.Should().BeLessThanOrEqualTo(Bytes(EBattleType.RANGE));
    }

    private static (TickWorld World, MonsterEntity Mob, PlayerEntity Player) Fight(int distance, Func<Coordinates, EMapAttributes>? ground = null)
    {
        var world = new TickWorld(mobs: 1, players: 1, spreadMobs: true, dice: new Random(1), ground: ground);
        var (mob, player) = (world.Monsters[0], world.Players[0]);
        mob.Proto.BattleType = EBattleType.MAGIC;
        mob.Proto.AttackRange = 600;
        player.Health = int.MaxValue;
        player.Move(mob.PositionX + distance, mob.PositionY);
        world.Tick(10);
        world.Connections[0].Packets = [];
        mob.Target = player;
        return (world, mob, player);
    }

    [Theory]
    [InlineData(650, true)] // 600 × 115 % = 690: it hits from where it stands
    [InlineData(690, true)]
    [InlineData(750, false)] // past it: it walks in first
    public void ItHitsUpToAFifthOverItsRange_WithoutWalkingIn(int distance, bool hitsAtOnce)
    {
        var (world, mob, player) = Fight(distance);
        using var _w = world;
        var (x, y, life) = (mob.PositionX, mob.PositionY, player.Health);

        world.Tick(10);

        (player.Health < life).Should().Be(hitsAtOnce);
        if (hitsAtOnce)
        {
            (mob.PositionX, mob.PositionY).Should().Be((x, y), "it did not walk");
            world.Connections[0].Packets!.Should().Contain(p => p is ProjectilePacket).And.Contain(p => p is DamageInfo);
        }
    }

    [Fact]
    public void NothingInASafeZone()
    {
        var line = int.MaxValue; // the zone starts under the player's feet, once the monster is in
        var (world, mob, player) = Fight(100, c => c.X >= line ? EMapAttributes.NON_PVP : EMapAttributes.NONE);
        using var _w = world;
        line = player.PositionX - 50;
        var life = player.Health;

        for (var i = 0; i < 50; i++) world.Tick(100);

        player.Health.Should().Be(life);
        line = int.MaxValue;
        for (var i = 0; i < 50; i++) world.Tick(100);
        player.Health.Should().BeLessThan(life, "it was the zone that held it");
    }

    [Fact]
    public void ADeathByIt_IsOneByAMonster_AndItCountsAsTakingPart()
    {
        var (world, mob, player) = Fight(100);
        using var _w = world;
        player.Health = 1;
        mob.Proto.DamageRange[0] = 100;
        mob.Proto.DamageRange[1] = 100;

        for (var i = 0; i < 20 && !player.Dead; i++) world.Tick(100);

        player.Dead.Should().BeTrue();
        typeof(PlayerEntity).GetField("_lossDue", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(player)
            .Should().Be(true, "a monster killed him: the experience is lost as any monster's death");
        player.IsTakingPart.Should().BeTrue();
    }

    private sealed class Victim : Entity
    {
        private readonly Dictionary<EPoint, uint> _points = [];

        public Victim() : base(Substitute.For<IAnimationManager>(), 7)
        {
        }

        public EDamageType? LastType { get; private set; }
        public int LastSent { get; private set; }
        public bool Throws { get; set; }

        public uint this[EPoint point]
        {
            get => GetPoint(point);
            set => _points[point] = value;
        }

        public override EPlayerClass? Job => EPlayerClass.WARRIOR;
        public override EEntityType Type => EEntityType.PLAYER;
        public override byte HealthPercentage => 100;
        public override EBattleType GetBattleType() => EBattleType.MELEE;
        public override int GetMinDamage() => 0;
        public override int GetMaxDamage() => 0;
        public override int GetBonusDamage() => 0;
        public override uint GetPoint(EPoint point) => _points.GetValueOrDefault(point);
        public override void SetPoint(EPoint point, uint value) => _points[point] = value;
        public override void AddPoint(EPoint point, int value) => _points[point] = (uint)(GetPoint(point) + value);

        public override int Damage(IEntity? attacker, EDamageType damageType, int damage)
        {
            (LastType, LastSent) = (damageType, damage);
            if (Throws) throw new InvalidOperationException("the damage fails");
            return base.Damage(attacker, damageType, damage);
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

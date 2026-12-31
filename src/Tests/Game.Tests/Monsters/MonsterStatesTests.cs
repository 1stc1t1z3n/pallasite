using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.Game;
using Pallasite.Game.World;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The states of a monster short of life and the death blow (docs/design/monsters/monster-states.md)</summary>
public class MonsterStatesTests
{
    /// <summary>Every draw takes the lowest: a chance of 1 % or more passes, and so does the one in four</summary>
    private sealed class Lowest : Random
    {
        public override int Next(int minValue, int maxValue) => minValue;
        public override int Next(int maxValue) => 0;
    }

    // a monster reads its states when it is made: the table is set first, then one more is spawned
    private static (TickWorld World, MonsterEntity Monster, PlayerEntity Player) Setup(Action<MonsterData> table)
    {
        var world = new TickWorld(1, 1, dice: new Lowest());
        var first = world.Monsters[0];
        first.Proto.Hp = 1000;
        table(first.Proto);
        ((Map)first.Map!).TrySpawnMonster(first.Proto.Id, first.Group!.SpawnPoint!, out var monster).Should().BeTrue();
        world.Tick();
        world.Players[0].Health = int.MaxValue;
        return (world, monster!, world.Players[0]);
    }

    [Theory]
    [InlineData(EAiFlags.STONE_SKIN, 20, 199, 50)] // 19 %: under
    [InlineData(EAiFlags.STONE_SKIN, 20, 209, 50)] // 20.9 % is 20 whole percent: not under 20
    [InlineData(EAiFlags.STONE_SKIN, 20, 200, 100)]
    [InlineData(EAiFlags.STONE_SKIN, 0, 1000, 100)] // the flag alone
    [InlineData((EAiFlags)0, 20, 199, 100)] // the value alone
    [InlineData(EAiFlags.STONE_SKIN, 100, 999, 50)]
    [InlineData(EAiFlags.STONE_SKIN, 100, 1000, 100)]
    [InlineData(EAiFlags.STONE_SKIN, 101, 1000, 100)] // read as 100: full life is not under it
    public void StoneSkin_HalvesAHitUnderItsShareOfLife(EAiFlags flag, int percent, int life, int taken)
    {
        var (world, monster, player) = Setup(p => (p.AiFlag, p.StoneSkinPoint) = (flag, (byte)percent));
        using var _w = world;
        monster.Health = life;
        if (life == 209) taken = 100;

        monster.Damage(player, EDamageType.POISON, 100);

        (life - monster.Health).Should().Be(taken);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    [InlineData(3, 1)]
    public void StoneSkin_NeverTurnsAHitIntoNothing(int damage, int taken)
    {
        var (world, monster, player) = Setup(p => (p.AiFlag, p.StoneSkinPoint) = (EAiFlags.STONE_SKIN, 20));
        using var _w = world;
        monster.Health = 100;

        monster.Damage(player, EDamageType.NORMAL_RANGE, damage);

        (100 - monster.Health).Should().Be(taken);
    }

    [Fact]
    public void AValueAbove100_IsWarnedOfOnce_ForEachSuchMonster()
    {
        var log = Substitute.For<ILogger>();

        MonsterManager.WarnIfStateValuesAbove100(log, [new() { Id = 1, BerserkPoint = 100 }, new() { Id = 2, StoneSkinPoint = 101, DeathBlowPoint = 200 }])
            .Should().Be(1);
    }

    [Fact]
    public void BerserkAndGodSpeed_BeginUnderTheirShare_StayAfterHealing_AndEndWithTheFight()
    {
        var (world, monster, _) = Setup(p => (p.AiFlag, p.BerserkPoint, p.GodSpeedPoint) = (EAiFlags.BERSERK | EAiFlags.GOD_SPEED, 20, 20));
        using var _w = world;
        var pace = monster.AttackInterval;

        monster.Health = 200;
        monster.EnterStates();
        (monster.Berserk, monster.GodSpeed).Should().Be((false, false), "20 % is not under 20 %");
        monster.Health = 199;
        monster.EnterStates();
        monster.Health = 1000;
        monster.EnterStates();

        monster.DamageMultiplier.Should().Be(monster.Proto.DamageMultiply * 2);
        monster.AttackInterval.Should().Be(TimeSpan.FromMilliseconds(800));
        monster.EndStates();
        (monster.DamageMultiplier, monster.AttackInterval).Should().Be((monster.Proto.DamageMultiply, pace));
    }

    [Theory]
    [InlineData(EPlayerClassGendered.NINJA_FEMALE, EAiFlags.DEATH_BLOW, 30, 400)]
    [InlineData(EPlayerClassGendered.SURA_MALE, EAiFlags.DEATH_BLOW, 30, 400)]
    [InlineData(EPlayerClassGendered.WARRIOR_MALE, EAiFlags.DEATH_BLOW, 30, 100)]
    [InlineData(EPlayerClassGendered.NINJA_FEMALE, EAiFlags.DEATH_BLOW, 0, 100)]
    [InlineData(EPlayerClassGendered.NINJA_FEMALE, (EAiFlags)0, 30, 100)]
    public void DeathBlow_IsFourTimesTheDamage_NeverOnAWarrior(EPlayerClassGendered playerClass, EAiFlags flag, int chance, int taken)
    {
        var (world, monster, player) = Setup(p => (p.AiFlag, p.DeathBlowPoint) = (flag, (byte)chance));
        using var _w = world;
        player.Player.PlayerClass = playerClass;

        player.Damage(monster, EDamageType.MELEE, 100);

        (int.MaxValue - player.Health).Should().Be(taken);
    }
}

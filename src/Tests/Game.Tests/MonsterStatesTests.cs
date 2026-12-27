using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The states of a monster short of life and the death blow (docs/design/monster-states.md)</summary>
public class MonsterStatesTests
{
    /// <summary>Every draw takes the lowest: a chance of 1 % or more passes, and so does the one in four</summary>
    private sealed class Lowest : Random
    {
        public override int Next(int minValue, int maxValue) => minValue;
        public override int Next(int maxValue) => 0;
    }

    private static (TickWorld World, MonsterEntity Monster, PlayerEntity Player) Setup()
    {
        var world = new TickWorld(1, 1, dice: new Lowest());
        var monster = world.Monsters[0];
        monster.Proto.Hp = 1000;
        monster.Health = 1000;
        world.Players[0].Health = int.MaxValue;
        return (world, monster, world.Players[0]);
    }

    [Theory]
    [InlineData(EAiFlags.STONE_SKIN, 20, 199, 50)] // 19 %: under
    [InlineData(EAiFlags.STONE_SKIN, 20, 209, 50)] // 20.9 % is 20 whole percent: not under 20
    [InlineData(EAiFlags.STONE_SKIN, 20, 200, 100)]
    [InlineData(EAiFlags.STONE_SKIN, 0, 1000, 100)] // the flag alone
    [InlineData((EAiFlags)0, 20, 199, 100)] // the value alone
    public void StoneSkin_HalvesAHitUnderItsShareOfLife(EAiFlags flag, int percent, int life, int taken)
    {
        var (world, monster, player) = Setup();
        using var _w = world;
        (monster.Proto.AiFlag, monster.Proto.StoneSkinPoint, monster.Health) = (flag, (byte)percent, life);
        if (life == 209) taken = 100;

        monster.Damage(player, EDamageType.POISON, 100);

        (life - monster.Health).Should().Be(taken);
    }

    [Fact]
    public void BerserkAndGodSpeed_BeginUnderTheirShare_StayAfterHealing_AndEndWithTheFight()
    {
        var (world, monster, _) = Setup();
        using var _w = world;
        (monster.Proto.AiFlag, monster.Proto.BerserkPoint, monster.Proto.GodSpeedPoint) = (EAiFlags.BERSERK | EAiFlags.GOD_SPEED, 20, 20);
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
        var (world, monster, player) = Setup();
        using var _w = world;
        player.Player.PlayerClass = playerClass;
        (monster.Proto.AiFlag, monster.Proto.DeathBlowPoint) = (flag, (byte)chance);

        player.Damage(monster, EDamageType.MELEE, 100);

        (int.MaxValue - player.Health).Should().Be(taken);
    }
}

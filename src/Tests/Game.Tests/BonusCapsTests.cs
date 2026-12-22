using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.World.Entities;

namespace Game.Tests;

/// <summary>BAL-15: the case table of the cap of 30 % on the bonuses against humans and classes and the resistances to classes</summary>
public class BonusCapsTests
{
    [Theory]
    [InlineData(EPoint.ATTACK_BONUS_HUMAN, 0, 0u)]
    [InlineData(EPoint.ATTACK_BONUS_HUMAN, 29, 29u)]
    [InlineData(EPoint.ATTACK_BONUS_HUMAN, 30, 30u)]
    [InlineData(EPoint.ATTACK_BONUS_HUMAN, 31, 30u)]
    [InlineData(EPoint.ATTACK_BONUS_HUMAN, 50, 30u)]
    [InlineData(EPoint.ATTACK_BONUS_HUMAN, -10, 0u)] // never below zero
    [InlineData(EPoint.ATTACK_BONUS_WARRIOR, 100, 30u)]
    [InlineData(EPoint.ATTACK_BONUS_ASSASSIN, 100, 30u)]
    [InlineData(EPoint.ATTACK_BONUS_SURA, 100, 30u)]
    [InlineData(EPoint.ATTACK_BONUS_SHAMAN, 100, 30u)]
    [InlineData(EPoint.RESIST_WARRIOR, 31, 30u)]
    [InlineData(EPoint.RESIST_ASSASSIN, 31, 30u)]
    [InlineData(EPoint.RESIST_SURA, 31, 30u)]
    [InlineData(EPoint.RESIST_SHAMAN, 31, 30u)]
    [InlineData(EPoint.RESIST_SHAMAN, 12, 12u)]
    [InlineData(EPoint.BLOCK, 49, 49u)] // block and dodge: 50
    [InlineData(EPoint.BLOCK, 50, 50u)]
    [InlineData(EPoint.BLOCK, 100, 50u)]
    [InlineData(EPoint.DODGE, 51, 50u)]
    [InlineData(EPoint.DODGE, 15, 15u)]
    // not in the cap: races, monsters, stones, bosses, elements, penetration, critical
    [InlineData(EPoint.ATTACK_BONUS_ANIMAL, 80, 80u)]
    [InlineData(EPoint.ATTACK_BONUS_MONSTER, 80, 80u)]
    [InlineData(EPoint.ATTACK_BONUS_STONE, 80, 80u)]
    [InlineData(EPoint.ATTACK_BONUS_BOSS, 80, 80u)]
    [InlineData(EPoint.RESIST_PENETRATE, 80, 80u)]
    [InlineData(EPoint.CRITICAL_PERCENTAGE, 80, 80u)]
    public void Read_LimitsTheSum(EPoint point, int sum, uint expected) => BonusCaps.Read(point, sum).Should().Be(expected);
}

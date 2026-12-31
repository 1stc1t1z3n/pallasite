using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>A skill reset gives back every point the levels gave, one a level from the first; it subtracted the free ones</summary>
public class ClearSkillsTests
{
    [Theory]
    [InlineData(30, 0, 29)] // all spent
    [InlineData(30, 10, 29)]
    [InlineData(30, 29, 29)] // none spent
    [InlineData(30, 200, 29)] // more free than the levels gave (a plugin's): it went below zero
    [InlineData(1, 0, 0)]
    public void AReset_LeavesLevelLessOnePoints(byte level, byte free, uint expected)
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        var player = world.Players[0];
        player.Player.Level = level;
        player.Player.AvailableSkillPoints = free;

        player.Skills.ClearSkills();

        player.GetPoint(EPoint.SKILL).Should().Be(expected);
    }
}

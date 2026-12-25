using AwesomeAssertions;
using Pallasite.Game.PacketHandlers.Game;
using Xunit;

namespace Game.Tests;

/// <summary>The rotation byte of a movement packet is a fifth of an angle; what the server keeps (and sends in the spawn of the character) is 0 to below 360</summary>
public sealed class MoveRotationTests
{
    [Fact]
    public void ALegalByte_IsAFifthOfTheAngle_AsItWas()
    {
        for (var b = 0; b <= 71; b++) CharacterMoveHandler.AngleOf((byte)b).Should().Be(b * 5);
    }

    [Theory]
    [InlineData(72, 0)]
    [InlineData(200, 280)]
    [InlineData(255, 195)]
    public void AByteAbove71_IsBroughtIntoTheCircle(byte rotation, float expected)
    {
        CharacterMoveHandler.AngleOf(rotation).Should().Be(expected);
        CharacterMoveHandler.AngleOf(rotation).Should().BeInRange(0, 359);
    }
}

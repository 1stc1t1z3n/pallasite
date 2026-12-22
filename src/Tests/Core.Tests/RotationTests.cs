using AwesomeAssertions;
using Pallasite.Core.Utils;
using Xunit;

namespace Core.Tests;

/// <summary>The facing between two points; the same point gave NaN, which a monster kept as its rotation</summary>
public class RotationTests
{
    [Fact]
    public void TheSamePoint_FacesNorth_NotNaN()
    {
        MathUtils.Rotation(0, 0).Should().Be(0);
    }

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(1, 0, 90)]
    [InlineData(0, -1, 180)]
    [InlineData(-1, 0, 270)]
    public void ADirection_KeepsItsDegrees(double x, double y, double degrees)
    {
        MathUtils.Rotation(x, y).Should().BeApproximately(degrees, 1e-9);
    }
}

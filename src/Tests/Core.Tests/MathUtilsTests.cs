using Pallasite.Core.Utils;
using Xunit;

namespace Core.Tests;

public class MathUtilsTests
{
    [Theory]
    [InlineData(0, 0, 3, 4, 5)]
    // the squares of these no longer fit an int: a player moved to the other end of a map
    [InlineData(474_400, 965_500, 444_400, 925_500, 50_000)]
    [InlineData(0, 0, 50_000, 0, 50_000)]
    [InlineData(int.MinValue, 0, int.MaxValue, 0, 4_294_967_295)]
    public void Distance_IsRight_AlsoAcrossAWholeMap(int x1, int y1, int x2, int y2, double expected)
    {
        Assert.Equal(expected, MathUtils.Distance(x1, y1, x2, y2), 0.01);
    }
}

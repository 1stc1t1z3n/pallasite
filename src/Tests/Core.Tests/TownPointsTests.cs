using AwesomeAssertions;
using Pallasite.API;
using Pallasite.Game.Services;
using Xunit;

namespace Core.Tests;

public class TownPointsTests
{
    /// <summary>The data has the four lines of a Town.txt as common, Shinsoo, Chunjo, Jinno</summary>
    [Fact]
    public void TheFourLinesOfATownFile_AreCommonShinsooChunjoJinno()
    {
        var town = AtlasProvider.FromLines([new Coordinates(11, 1), new Coordinates(22, 2), new Coordinates(33, 3), new Coordinates(44, 4)]);

        town.Common.Should().Be(new Coordinates(11, 1));
        town.Shinsoo.Should().Be(new Coordinates(22, 2));
        town.Chunjo.Should().Be(new Coordinates(33, 3));
        town.Jinno.Should().Be(new Coordinates(44, 4), "a Jinno player who restarts in town lands on the last line");
    }
}

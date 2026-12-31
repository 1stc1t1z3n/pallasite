using AwesomeAssertions;
using Pallasite.Game.Lands;
using Xunit;

namespace Game.Tests;

/// <summary>What <c>lands.json</c> is refused for without a world (docs/guide/configuration/guild-land.md)</summary>
public class LandFileTests
{
    private static string Plot(uint id, int x, string more = "", string price = "100", int level = 10, string map = "a") =>
        $$"""{ "id": {{id}}, "map": "{{map}}", "x": {{x}}, "y": 10, "width": 20, "height": 20, "price": {{price}}, "guildLevel": {{level}}{{more}} }""";

    private static string File(params string[] plots) => $$"""{ "agent": 5, "lands": [ {{string.Join(",", plots)}} ] }""";

    [Fact]
    public void PlotsSideBySide_OrOnOtherMaps_AreRead()
    {
        LandFile.TryParse(File(Plot(1, 0), Plot(2, 20), Plot(3, 0, map: "b")), out var file, out var error).Should().BeTrue(error);

        file.Lands.Should().HaveCount(3);
        file.Lands![0]!.Agent.Should().Be((10, 20), "the middle when the file says nothing");
    }

    public static TheoryData<string, string> Bad => new()
    {
        { """{ "lands": [] }""", "agent" },
        { File(), "no plot" },
        { File(Plot(0, 0)), "id above 0" },
        { File(Plot(1, 0), Plot(1, 40)), "twice" },
        { File(Plot(1, 0), Plot(2, 19)), "lies over plot 1" },
        { File(Plot(1, -1)), "0 or more" },
        { File(Plot(1, 0, price: "3000000000")), "price" },
        { File(Plot(1, 0, price: "2147483648")), "price" },
        { File(Plot(1, 0, price: "0")), "price" },
        { File(Plot(1, 0).Replace("\"price\": 100, ", "", StringComparison.Ordinal)), "price" },
        { File([.. Enumerable.Range(0, LandFile.MostPlotsOnAMap + 1).Select(i => Plot((uint)i + 1, i * 20))]), "more than 2730 plots" },
        { File(Plot(1, 0, level: 21)), "guildLevel" },
        { File(Plot(1, 0, more: ", \"agentX\": 20")), "outside the plot" },
        { File(Plot(1, 0, more: ", \"owner\": 1")), "owner" },
    };

    [Fact]
    public void TheHighestPriceAndTheMostPlotsOfAMap_AreAccepted()
    {
        LandFile.TryParse(File(Plot(1, 0, price: "2147483647")), out var file, out var error).Should().BeTrue(error);
        file.Lands![0]!.Price.Should().Be(int.MaxValue);
        LandFile.TryParse(File([.. Enumerable.Range(0, LandFile.MostPlotsOnAMap).Select(i => Plot((uint)i + 1, i * 20))]), out _, out error)
            .Should().BeTrue(error);
    }

    [Theory]
    [MemberData(nameof(Bad))]
    public void AFileThatIsWrong_IsRefusedWithItsReason(string text, string reason)
    {
        LandFile.TryParse(text, out _, out var error).Should().BeFalse();

        error.Should().Contain(reason);
    }
}

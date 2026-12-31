using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pallasite.API.Game.Types;
using Pallasite.Game;
using Pallasite.Game.Teleporters;

namespace Game.Tests;

/// <summary>The file of a teleporter (docs/design/world/teleporters.md): what is read, what stops the start. The numbers are made up</summary>
public sealed class TeleporterFileTests
{
    private const string Good = """
        { "id": "guide", "npc": 9001,
          "destinations": [
            { "id": "home", "name": { "pt": "Casa", "en": "Home" }, "map": "map_a", "x": 10, "y": 20, "price": 0,
              "from": ["map_b"], "byKingdom": { "chunjo": { "map": "map_c", "x": 30, "y": 40 } } },
            { "id": "field", "name": { "pt": "Campo", "en": "Field" }, "map": "map_b", "x": 50, "y": 60, "minLevel": 20, "maxLevel": 60,
              "priceByLevel": [ { "fromLevel": 20, "price": 100 }, { "fromLevel": 40, "price": 250 } ] }
          ] }
        """;

    [Fact]
    public void AGoodFile_IsRead()
    {
        var file = TeleporterFile.Parse("guide.json", Good);

        file.Npc.Should().Be(9001u);
        file.OnlyFor.Should().Be(EEmpire.NEUTRAL);
        file.Destinations.Should().HaveCount(2);
        file.Destinations[0].Lowest.Should().Be(0, "none is allowed");
        file.Destinations[0].PriceFor(5).Should().Be(0u, "the way home is free");
        file.Destinations[0].From.Should().Equal("map_b");
    }

    [Fact]
    public void ThePriceIsOfTheBandOfTheLevel()
    {
        var field = TeleporterFile.Parse("guide.json", Good).Destinations[1];

        field.PriceFor(20).Should().Be(100u);
        field.PriceFor(39).Should().Be(100u);
        field.PriceFor(40).Should().Be(250u);
        field.PriceFor(60).Should().Be(250u);
    }

    [Fact]
    public void AKingdomWithItsOwnArrival_ArrivesThere_TheOthersAtTheDefault()
    {
        var home = TeleporterFile.Parse("guide.json", Good).Destinations[0];

        home.PointFor(EEmpire.CHUNJO).Should().Be(new TeleporterPoint("map_c", 30, 40));
        home.PointFor(EEmpire.JINNO).Should().Be(new TeleporterPoint("map_a", 10, 20));
    }

    [Theory]
    [InlineData("\"npc\": 9001", "\"npc\": 0", "npc")]
    [InlineData("\"npc\": 9001", "\"npc\": 9001, \"colour\": 1", "colour")]
    [InlineData("\"id\": \"guide\"", "\"id\": \"Guide!\"", "id")]
    [InlineData("\"pt\": \"Casa\"", "\"pt\": \"\"", "pt and en")]
    [InlineData("\"pt\": \"Casa\"", "\"pt\": \"a;b\"", "; or |")]
    [InlineData("\"minLevel\": 20", "\"minLevel\": 300", "minLevel")]
    [InlineData("\"maxLevel\": 60", "\"maxLevel\": 10", "maxLevel")]
    [InlineData("\"price\": 0", "\"price\": 5, \"priceByLevel\": [ { \"fromLevel\": 1, \"price\": 1 } ]", "not both")]
    [InlineData("\"fromLevel\": 20", "\"fromLevel\": 25", "no price")]
    [InlineData("\"fromLevel\": 40", "\"fromLevel\": 20", "go up")]
    [InlineData("\"price\": 0", "\"price\": 999999999", "at most")]
    [InlineData("\"chunjo\"", "\"nobody\"", "byKingdom")]
    [InlineData("\"from\": [\"map_b\"]", "\"from\": []", "from")]
    [InlineData("\"id\": \"field\"", "\"id\": \"home\"", "twice")]
    [InlineData("\"from\": [\"map_b\"]", "\"notFrom\": []", "notFrom")]
    public void AWrongFile_StopsTheStart_NamingTheFile(string find, string replace, string reason)
    {
        var act = () => TeleporterFile.Parse("guide.json", Good.Replace(find, replace));

        act.Should().Throw<FatalLoadException>().Where(e => e.Message.StartsWith("teleporters/guide.json") && e.Message.Contains(reason));
    }

    [Fact]
    public void ADestinationIsOfferedWhereItSaysAndNotWhereItDoesNot()
    {
        var file = TeleporterFile.Parse("g.json", """
            { "id": "g", "npc": 1, "destinations": [
              { "id": "a", "name": { "pt": "A", "en": "A" }, "map": "m", "x": 1, "y": 1, "from": ["m1", "m2"] },
              { "id": "b", "name": { "pt": "B", "en": "B" }, "map": "m", "x": 1, "y": 1, "notFrom": ["m1"] },
              { "id": "c", "name": { "pt": "C", "en": "C" }, "map": "m", "x": 1, "y": 1 } ] }
            """);

        file.Destinations.Select(d => d.OfferedOn("m1")).Should().Equal(true, false, true);
        file.Destinations.Select(d => d.OfferedOn("m3")).Should().Equal(false, true, true);
    }

    [Fact]
    public async Task AFileThatCannotBeRead_StopsTheStart_NamingTheFileAsync()
    {
        var info = Substitute.For<IFileInfo>();
        info.Name.Returns("locked.json");
        info.IsDirectory.Returns(false);
        info.CreateReadStream().Throws(new IOException("in use"));
        var folder = Substitute.For<IDirectoryContents>();
        folder.Exists.Returns(true);
        folder.GetEnumerator().Returns(_ => new List<IFileInfo> { info }.GetEnumerator());
        var files = Substitute.For<IFileProvider>();
        files.GetDirectoryContents("teleporters").Returns(folder);
        var manager = new TeleporterManager(Microsoft.Extensions.Logging.Abstractions.NullLogger<TeleporterManager>.Instance, files);

        var act = () => manager.LoadAsync(TestContext.Current.CancellationToken);

        (await act.Should().ThrowAsync<FatalLoadException>()).Where(e => e.Message.StartsWith("teleporters/locked.json", StringComparison.Ordinal));
    }

    [Fact]
    public void AGuideWithOneFreeDestinationAndOnlyALevel_IsAFile()
    {
        var file = TeleporterFile.Parse("g.json", """
            { "id": "g", "npc": 1, "destinations": [ { "id": "d", "name": { "pt": "A", "en": "A" }, "map": "m", "x": 1, "y": 1, "minLevel": 5 } ] }
            """);

        file.Destinations[0].PriceFor(7).Should().Be(0u);
        file.Destinations[0].Lowest.Should().Be(5);
    }
}

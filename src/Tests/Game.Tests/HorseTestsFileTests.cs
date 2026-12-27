using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.Game.Horse;
using Xunit;

namespace Game.Tests;

/// <summary>The operator's file of the horse's tests: what it accepts and what stops the start</summary>
public class HorseTestsFileTests
{
    private const string Good = """
        { "rides": [ { "levels": [2, 3], "map": "metin2_map_a1", "ordered": true, "radius": 600, "points": [ { "x": 1, "y": 2 } ] } ],
          "hunts": [ { "level": 12, "monster": 101, "count": 5 } ],
          "tests": [ { "level": 11, "monsters": [2105], "count": 100, "minutes": 30, "price": 500000, "riderLevel": 35 } ] }
        """;

    [Fact]
    public void AGoodFile_IsAccepted_AndAnswersForTheLevelsItNames()
    {
        HorseTestsFile.TryParse(Good, out var file, out var error).Should().BeTrue(error);
        file.HasTestFor(3).Should().BeTrue();
        file.HasTestFor(4).Should().BeFalse();
        file.HasTestFor(12).Should().BeTrue();
        file.BigTestOf(11).Count.Should().Be(100);
        file.BigTestOf(21).Count.Should().Be(300, "the level the file does not name has the built-in numbers");
    }

    [Theory]
    [InlineData("""{ "rides": [ { "levels": [11], "map": "a", "points": [ { "x": 1, "y": 1 } ] } ] }""")]
    [InlineData("""{ "rides": [ { "levels": [2], "map": "", "points": [ { "x": 1, "y": 1 } ] } ] }""")]
    [InlineData("""{ "rides": [ { "levels": [2], "map": "a", "points": [] } ] }""")]
    [InlineData("""{ "hunts": [ { "level": 11, "monster": 1, "count": 5 } ] }""")]
    [InlineData("""{ "hunts": [ { "level": 12, "monster": 1, "count": 0 } ] }""")]
    [InlineData("""{ "hunts": [ { "level": 12, "monster": 1, "count": 1 }, { "level": 12, "monster": 2, "count": 1 } ] }""")]
    [InlineData("""{ "tests": [ { "level": 12, "monsters": [1], "count": 1 } ] }""")]
    [InlineData("""{ "tests": [ { "level": 11, "monsters": [], "count": 1 } ] }""")]
    [InlineData("""{ "unknown": 1 }""")]
    public void ABadFile_IsRefused_WithALine(string text)
    {
        HorseTestsFile.TryParse(text, out _, out var error).Should().BeFalse();
        error.Should().NotBeNullOrEmpty();
    }

    /// <summary>The files of the start are read side by side: the monsters may not be there yet when this file asks for them</summary>
    [Fact]
    public async Task TheFile_WaitsForTheMonsters_BeforeItLooksForThemAsync()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "horse_tests.json"), Good, TestContext.Current.CancellationToken);
            using var files = new PhysicalFileProvider(folder.FullName);
            var loaded = false;
            var monsters = Substitute.For<IMonsterManager>();
            monsters.LoadAsync(Arg.Any<CancellationToken>()).Returns(async _ =>
            {
                await Task.Yield();
                loaded = true;
            });
            monsters.GetMonster(Arg.Any<uint>()).Returns(_ => loaded ? new MonsterData() : null);

            var service = new HorseTestsService(NullLogger<HorseTestsService>.Instance, files, monsters);
            await service.LoadAsync(TestContext.Current.CancellationToken);

            service.File.Hunts.Should().ContainSingle();
        }
        finally
        {
            folder.Delete(true);
        }
    }
}

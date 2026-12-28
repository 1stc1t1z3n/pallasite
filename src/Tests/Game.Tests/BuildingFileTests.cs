using AwesomeAssertions;
using Pallasite.Game.Lands;
using Xunit;

namespace Game.Tests;

// buildings.json: what stops the start, and the ground a building covers when it is turned
public class BuildingFileTests
{
    private static string Building(uint number, string more = "", string ground = """{ "left": 100, "back": 100, "right": 100, "front": 100 }""") =>
        $$"""{ "number": {{number}}, "ground": {{ground}}, "yang": 5{{more}} }""";

    private static string File(params string[] buildings) => $$"""{ "buildings": [{{string.Join(",", buildings)}}] }""";

    public static TheoryData<string, string> Bad => new()
    {
        { File(), "no building" },
        { File(Building(0)), "number" },
        { File(Building(70000)), "number" },
        { File(Building(1), Building(1)), "twice" },
        { File(Building(1, ground: """{ "left": 0, "back": 1, "right": 0, "front": 1 }""")), "ground" },
        { File(Building(1, ground: """{ "left": -1, "back": 1, "right": 5, "front": 1 }""")), "ground" },
        { File(Building(1).Replace("\"yang\": 5", "\"yang\": 3000000000", StringComparison.Ordinal)), "yang" },
        { File(Building(1, ", \"materials\": [{ \"item\": 1, \"count\": 0 }]")), "material" },
        { File(Building(1, ", \"materials\": [{ \"item\": 1, \"count\": 1 }, { \"item\": 1, \"count\": 2 }]")), "twice" },
        { File(Building(1, ", \"needsGroup\": \"house\"")), "which no building has" },
        { File(Building(1, ", \"turnX\": 400")), "turn" },
        { File(Building(1, ", \"walls\": [{ \"left\": 101, \"back\": 1, \"right\": 1, \"front\": 1 }]")), "wall" },
        { File(Building(1, ", \"walls\": [{ \"left\": -50, \"back\": 1, \"right\": 50, \"front\": 1 }]")), "wall" },
        { File(Building(1, ", \"walls\": [{ \"left\": 50, \"back\": 50, \"right\": 49, \"front\": 50 }]")), "100" },
        { File(Building(1, ", \"walls\": [{ \"left\": 50, \"back\": 99, \"right\": 50, \"front\": 0 }]")), "100" },
        { File(Building(1, ", \"altarLevel\": 4")), "altar level" },
        { File(Building(1, ", \"price\": 1")), "price" },
        { File(Building(1, ", \"kind\": \"smith-weapon\"")), "npc" },
        { File(Building(1, ", \"npc\": 20044")), "npc" },
        { File(Building(1, ", \"kind\": \"smith-shoes\", \"npc\": 20044")), "smith-jewel" },
        { File(Building(1, ", \"kind\": \"alchemist\", \"group\": \"a\"")), "npc" },
        { File(Furnace(1, 20000).Replace(", \"group\": \"a\"", "", StringComparison.Ordinal)), "one group" },
        { File(Furnace(1, 20000), Furnace(2, 20000)), "npc of its own" },
        { File(Furnace(1, 20000), Furnace(2, 20001).Replace("\"left\": 100", "\"left\": 200", StringComparison.Ordinal)), "same ground" },
    };

    private static string Furnace(uint number, uint npc) => Building(number, $", \"kind\": \"alchemist\", \"group\": \"a\", \"npc\": {npc}");

    [Theory]
    [MemberData(nameof(Bad))]
    public void AFileThatIsWrong_IsRefusedWithItsReason(string text, string reason)
    {
        BuildingFile.TryParse(text, out _, out var error).Should().BeFalse();

        error.Should().Contain(reason);
    }

    [Fact]
    public void AGoodFile_IsRead()
    {
        BuildingFile.TryParse(File(Building(1, ", \"group\": \"house\", \"players\": true"), Building(2, ", \"needsGroup\": \"house\"")), out var file, out var error)
            .Should().BeTrue(error);
        file.Buildings!.Should().HaveCount(2);
    }

    [Fact]
    public void TheGround_TurnsWithTheBuilding()
    {
        // 4 m deep to the front, 1 m to every other side
        var shape = new Ground(100, 100, 100, 400);
        var south = new Footprint(0, 0, shape, 0);
        var east = new Footprint(0, 0, shape, 90); // the front goes from +y to +x

        south.Holds(0, 400).Should().BeTrue();
        south.Holds(400, 0).Should().BeFalse();
        east.Holds(400, 0).Should().BeTrue();
        east.Holds(0, 400).Should().BeFalse();
        east.Points(100).Should().Contain((400, -100)).And.OnlyContain(p => east.Holds(p.X, p.Y));
    }

    [Fact]
    public void TwoGrounds_OverlapOnlyWhenTheyShareSomeGround()
    {
        var shape = new Ground(100, 100, 100, 100);
        var one = new Footprint(0, 0, shape, 0);

        one.Overlaps(new Footprint(150, 0, shape, 0)).Should().BeTrue();
        one.Overlaps(new Footprint(200, 0, shape, 0)).Should().BeFalse("the edges only touch");
        one.Overlaps(new Footprint(220, 0, shape, 45)).Should().BeTrue("a turned corner reaches in");
        one.Overlaps(new Footprint(230, 230, shape, 45)).Should().BeFalse("apart along the turned side only");
    }
}

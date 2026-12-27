using AwesomeAssertions;
using Pallasite;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game;
using Pallasite.Game.Content;
using Pallasite.Game.Dungeons;

namespace Game.Tests;

/// <summary>The smith on a rest floor: the file, and who stands there while the rest lasts</summary>
public sealed partial class DungeonPhaseTests
{
    private const string Smiths = """
        { "at": { "x": 500, "y": 500 }, "restSeconds": 60, "goOn": { "x": 510, "y": 500 },
          "smiths": { "drawnFrom": [ { "npc": 42, "takes": "weapon" }, { "npc": 43, "takes": "armor" } ], "chancePlus": 10 } }
        """;

    [Fact]
    public void ASmith_IsDrawnFromTheList_AndStandsWhileTheRestLasts()
    {
        var seen = new HashSet<uint>();
        for (var seed = 1; seed <= 20; seed++)
        {
            var (run, copy) = Make(File($$""" "timeLimitSeconds": 600, "phases": [ {{Smiths}}, {{Floor()}} ] """), seed);
            var player = Player(copy);
            Step(run);
            var npc = run.GoOnNpc!;
            seen.Add(npc.Proto.Id);
            var smith = run.SmithAt(npc);
            smith.Should().NotBeNull();

            run.SaidGoOn(player);
            Step(run);

            (run.SmithAt(npc), smith!.Gone).Should().Be((null, true));
        }

        seen.Should().BeEquivalentTo(new uint[] { 42, 43 });
    }

    [Fact]
    public void TwoSmithFloors_ShareTheTries()
    {
        var (run, copy) = Make(File($$""" "timeLimitSeconds": 600, "phases": [ {{Smiths}}, {{Smiths}}, {{Floor()}} ] """), 1);
        var player = Player(copy);
        var sword = new ItemData { Id = 1, Type = (byte)EItemType.WEAPON };
        var armor = new ItemData { Id = 2, Type = (byte)EItemType.ARMOR, WearFlags = (uint)EWearFlags.BODY };
        Step(run);
        var first = run.SmithAt(run.GoOnNpc!)!;
        first.Spend(player.Player.Id);

        run.SaidGoOn(player);
        Step(run);
        Step(run);
        var second = run.SmithAt(run.GoOnNpc!)!;

        second.Should().NotBeSameAs(first);
        second.Refuses(player.Player.Id, run.GoOnNpc!.Proto.Id == 42 ? sword : armor).Should().Be(Texts.Dungeons.SmithNoTry);
    }

    [Theory]
    [InlineData("false", "false", 1)]
    [InlineData("false", "true", 0)]
    [InlineData("true", "false", 0)]
    public void ASmithWhoAsksNothing_IsAWarning_NotARefusal(string materials, string yang, int warnings)
    {
        var json = File($$""" "name": { "pt": "A", "en": "A" }, "timeLimitSeconds": 600, "phases": [ {{Smiths.Replace("\"chancePlus\": 10", $"\"materials\": {materials}, \"yang\": {yang}")}}, {{Floor()}} ] """);
        var report = new ContentReport();

        var good = DungeonCheck.Run([("cave.json", System.Text.Encoding.UTF8.GetBytes(json))], new DungeonLimits(), report);

        good.Should().ContainSingle();
        report.Faults.Count(f => f.Pointer == "/phases/0/smiths" && f.Severity == ContentFault.Warning).Should().Be(warnings);
    }

    [Fact]
    public void Smiths_AreRead_AndWrongOnesStopTheStart()
    {
        var good = DungeonFile.Parse("cave.json", File($$""" "timeLimitSeconds": 600, "phases": [ {{Smiths}}, {{Floor()}} ] """));
        var rules = good.PhaseList[0].Smiths!;
        (rules.TriesEach, rules.ChancePlus, rules.Materials, rules.Yang).Should().Be((1, 10, true, true));

        const string Rest = """ "at": { "x": 1, "y": 1 }, "restSeconds": 60, """;
        const string One = """ "drawnFrom": [ { "npc": 42, "takes": "weapon" } ] """;
        foreach (var bad in new[]
                 {
                     $$"""{ {{Rest}} "goOn": { "npc": 42, "x": 1, "y": 1 }, "smiths": { {{One}} } }""",
                     $$"""{ {{Rest}} "goOn": { "x": 1, "y": 1 }, "smiths": { "drawnFrom": [] } }""",
                     $$"""{ {{Rest}} "goOn": { "x": 1, "y": 1 }, "smiths": { "drawnFrom": [ { "npc": 42, "takes": "rings" } ] } }""",
                     $$"""{ {{Rest}} "goOn": { "x": 1, "y": 1 }, "smiths": { {{One}}, "triesEach": 0 } }""",
                     $$"""{ {{Rest}} "goOn": { "x": 1, "y": 1 }, "smiths": { {{One}}, "chancePlus": 101 } }""",
                     $$"""{ "at": { "x": 1, "y": 1 }, "spawn": [ {{Spawn(1)}} ], "until": { "killed": "all" }, "smiths": { {{One}} } }""",
                 })
        {
            var act = () => DungeonFile.Parse("cave.json", File($$""" "timeLimitSeconds": 600, "phases": [ {{bad}}, {{Floor()}} ] """));
            act.Should().Throw<FatalLoadException>(bad).Which.Message.Should().Contain("phases[0]");
        }
    }
}

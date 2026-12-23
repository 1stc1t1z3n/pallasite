using System.Text;
using AwesomeAssertions;
using Pallasite.Game.Quest.Files;

namespace Game.Tests;

/// <summary>The reader of <c>&lt;id&gt;.quest.json</c>: every fault at once, a stable code each, and nothing runs with an error</summary>
public class QuestDefinitionReaderTests
{
    private const string Good = """
        { "format": 1, "id": "q_one", "npcs": { "boss": 20355 },
          "start": { "npc": "boss", "level": { "min": 5, "tooLow": "low" }, "pages": [["a", "b"], "c"] },
          "steps": [{ "id": "run", "kind": "all", "turnIn": { "npc": "boss" },
            "steps": [{ "id": "wolves", "kind": "kill", "monsters": [106, 107], "count": 20, "shows": { "text": "w.step", "kind": "monster" } }] }],
          "reward": { "xp": { "amount": 100 }, "yang": 50, "items": [{ "item": 70038, "count": 5 }], "full": "full", "busy": "busy" } }
        """;

    private static (QuestDefinition? Definition, List<QuestFault> Faults) Read(string json, string file = "q_one.quest.json")
    {
        var faults = new List<QuestFault>();
        return (QuestDefinitionReader.Read(file, Encoding.UTF8.GetBytes(json), faults), faults);
    }

    [Fact]
    public void AGoodFile_IsReadWhole()
    {
        var (d, faults) = Read(Good);

        faults.Should().BeEmpty();
        d!.Id.Should().Be("q_one");
        d.Steps.Single().Steps.Single().Monsters.Should().Equal(106u, 107u);
        d.KillIds.Should().BeEquivalentTo([106u, 107u]);
        d.Start.Pages.Select(p => p.Length).Should().Equal(2, 1);
        d.Reward!.Items.Single().Should().Be(new ItemDef(70038, 5));
        d.TextKeys.Should().Contain(["a", "b", "c", "low", "w.step", "full", "busy"]);
        d.Hash.Should().MatchRegex("^[0-9a-f]{12}$");
    }

    [Fact]
    public void EveryFaultComesAtOnce_EachWithItsPointerAndCode()
    {
        var bad = Good
            .Replace("\"yang\": 50", "\"yang\": 50, \"gold\": 1")
            .Replace("\"count\": 20", "\"count\": 5000")
            .Replace("\"id\": \"wolves\"", "\"id\": \"paid_wolves\"")
            .Replace("\"npc\": \"boss\" }],", "\"npc\": \"nobody\" }],");

        var (d, faults) = Read(bad);

        d.Should().BeNull("nothing runs with an error");
        faults.Select(f => (f.Code, f.Pointer)).Should().Contain([
            ("unknown_field", "/reward/gold"),
            ("over_limit", "/steps/0/steps/0/count"),
            ("bad_value", "/steps/0/steps/0/id"),
        ]);
        faults.Should().OnlyContain(f => f.Severity == "error" && f.File == "q_one.quest.json" && f.Message.Length > 0);
    }

    [Theory]
    [InlineData("{ not json", "invalid_json")]
    [InlineData("[]", "bad_value")]
    [InlineData("{}", "missing_field")]
    public void ABrokenFile_SaysWhy(string json, string code)
    {
        var (d, faults) = Read(json);

        d.Should().BeNull();
        faults.Should().Contain(f => f.Code == code);
    }

    [Fact]
    public void TheIdMustBeTheNameOfTheFile_AndANameIsOneThingInTheFile()
    {
        Read(Good, "other.quest.json").Faults.Should().Contain(f => f.Pointer == "/id");
        Read(Good.Replace("\"id\": \"wolves\"", "\"id\": \"boss\"")).Faults.Should().Contain(f => f.Code == "duplicate_id");
    }

    [Fact]
    public void AFileOverTheSizeIsNotRead_AndEnabledFalseIsStillSeenInABrokenOne()
    {
        var (d, faults) = Read(new string(' ', QuestDefinitionReader.MaxBytes + 1));

        d.Should().BeNull();
        faults.Should().ContainSingle(f => f.Code == "over_limit");
        QuestDefinitionReader.SaysDisabled(Encoding.UTF8.GetBytes("{ \"enabled\": false, \"nonsense\": 1 }")).Should().BeTrue();
        QuestDefinitionReader.SaysDisabled(Encoding.UTF8.GetBytes("{ \"enabled\": true }")).Should().BeFalse();
    }

    [Fact]
    public void EveryDefinitionOfTheContentFolder_IsReadWithoutAFault()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "content", "quests"))) dir = dir.Parent;
        var folder = Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("content/quests"), "content", "quests");
        var files = Directory.GetFiles(folder, "*.quest.json");

        files.Should().NotBeEmpty();
        foreach (var path in files)
        {
            var faults = new List<QuestFault>();
            QuestDefinitionReader.Read(Path.GetFileName(path), File.ReadAllBytes(path), faults).Should().NotBeNull(string.Join("; ", faults.Select(f => f.Pointer + " " + f.Message)));
        }
    }
}

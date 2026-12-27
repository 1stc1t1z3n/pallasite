using Pallasite.Game.Content;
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
          "steps": [{ "id": "run", "kind": "all", "turnIn": { "npc": "boss", "text": "back" },
            "steps": [{ "id": "wolves", "kind": "kill", "monsters": [106, 107], "count": 20, "shows": { "text": "w.step", "kind": "monster" } }] }],
          "reward": { "xp": { "amount": 100 }, "yang": 50, "items": [{ "item": 70038, "count": 5 }], "full": "full", "busy": "busy" } }
        """;

    private static (QuestDefinition? Definition, List<ContentFault> Faults) Read(string json, string file = "q_one.quest.json")
    {
        var report = new ContentReport();
        return (QuestDefinitionReader.Read(file, Encoding.UTF8.GetBytes(json), report), [.. report.Faults]);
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
        d.Reward!.Items.Single().Should().BeEquivalentTo(new ItemDef(70038, 5, [], []));
        d.TextKeys.Should().Contain(["a", "b", "c", "low", "w.step", "full", "busy"]);
        d.Hash.Should().MatchRegex("^[0-9a-f]{12}$");
    }

    private const string Stone = """
        { "format": 1, "id": "q_stone", "npcs": { "boss": 20355 },
          "start": { "npc": "boss", "pages": [["a"]] },
          "steps": [
            { "id": "stone", "kind": "partyKill", "monsters": [8002], "members": 3, "auto": true, "shows": { "text": "s.step", "kind": "monster" }, "turnIn": { "npc": "boss", "text": "back" }, "where": ["r1", "r2"] },
            { "id": "fell", "kind": "talk", "shows": { "text": "f.step", "kind": "person" }, "turnIn": { "npc": "boss", "text": "back" } }],
          "reward": { "xp": { "amount": 100 }, "full": "full", "busy": "busy" } }
        """;

    [Fact]
    public void APartyKillThenATalk_AreReadWithTheirMembersAutoAndWhere()
    {
        var (d, faults) = Read(Stone, "q_stone.quest.json");

        faults.Should().BeEmpty();
        var stone = d!.Steps[0];
        (stone.Kind, stone.Members, stone.Auto).Should().Be((StepKind.PartyKill, 3, true));
        stone.Monsters.Should().Equal(8002u);
        stone.Where.Should().Equal("r1", "r2");
        d.Steps[1].Kind.Should().Be(StepKind.Talk);
        d.KillIds.Should().BeEquivalentTo([8002u]);
        d.TextKeys.Should().Contain(["r1", "r2"]);
    }

    [Fact]
    public void TheLastStepCannotBeAuto_ItIsTurnedInForTheReward()
    {
        var (d, faults) = Read(Stone.Replace("\"kind\": \"talk\"", "\"kind\": \"talk\", \"auto\": true"), "q_stone.quest.json");

        d.Should().BeNull();
        faults.Should().Contain(f => f.Code == "bad_value" && f.Pointer == "/steps/1/auto");
    }

    private const string Helmet = """
        { "format": 1, "id": "q_helmet", "npcs": { "boss": 9002 },
          "start": { "npc": "boss", "pages": [["a"]] },
          "steps": [
            { "id": "buy", "kind": "buy", "item": 27001, "auto": true, "tell": "t", "shows": { "text": "b.step", "kind": "item" }, "turnIn": { "npc": "boss", "text": "back" } },
            { "id": "equip", "kind": "equip", "flag": "again", "gives": [{ "item": 12200, "classes": ["warrior"] }], "pages": [["p"]], "missing": "wear", "lost": "buy",
              "full": "full", "busy": "busy", "shows": { "text": "e.step", "kind": "item" }, "turnIn": { "npc": "boss", "text": "back" } },
            { "id": "report", "kind": "talk", "shows": { "text": "r.step", "kind": "person" }, "turnIn": { "npc": "boss" } }],
          "reward": { "xp": { "amount": 100 }, "late": { "below": 5, "text": "late" }, "full": "full", "busy": "busy" } }
        """;

    [Fact]
    public void ABuyAndAnEquipStep_AreReadWithTheirItemTellAndLostLines()
    {
        var (d, faults) = Read(Helmet, "q_helmet.quest.json");

        faults.Should().BeEmpty();
        d!.Steps[0].Item.Should().Be(27001u);
        d.Steps[0].Tell.Should().Be("t");
        (d.Steps[1].Kind, d.Steps[1].Lost, d.Steps[1].Missing).Should().Be((StepKind.Equip, "buy", "wear"));
        d.Steps[1].Gives.Single().Item.Should().Be(12200u);
        d.Reward!.LateBelow.Should().Be(5);
        d.TextKeys.Should().Contain(["t", "wear", "buy", "late"]);
    }

    [Fact]
    public void AnEquipWithNoItem_IsRefused()
    {
        var (d, faults) = Read(Helmet.Replace("\"gives\": [{ \"item\": 12200, \"classes\": [\"warrior\"] }], ", ""), "q_helmet.quest.json");

        d.Should().BeNull();
        faults.Should().Contain(f => f.Code == "missing_field" && f.Pointer == "/steps/1/gives");
    }

    [Fact]
    public void AnEquipInsideAll_IsRefused()
    {
        var inside = Good.Replace("""{ "id": "wolves", "kind": "kill", "monsters": [106, 107], "count": 20, "shows": { "text": "w.step", "kind": "monster" } }""",
            """{ "id": "helmet", "kind": "equip", "flag": "again", "gives": [{ "item": 12200, "classes": ["warrior"] }], "pages": [["p"]], "missing": "wear", "lost": "buy", "full": "full", "busy": "busy", "shows": { "text": "e.step", "kind": "item" } }""");

        var (d, faults) = Read(inside);

        d.Should().BeNull();
        faults.Should().Contain(f => f.Code == "bad_value" && f.Pointer == "/steps/0/steps/0");
    }

    private const string ChooseFile = """
        { "format": 1, "id": "q_path", "npcs": { "boss": 9006 },
          "start": { "npc": "boss", "pages": [["a"]] },
          "steps": [
            { "id": "path", "kind": "choose", "pages": [["ask"]], "unsure": "u", "confirm": "c", "sure": "s", "think": "t", "wait": "w", "busy": "b",
              "options": { "warrior": ["w1", "w2"], "ninja": ["n1", "n2"], "sura": ["s1", "s2"], "shaman": ["m1", "m2"] },
              "shows": { "text": "p.step", "kind": "person" }, "turnIn": { "npc": "boss", "text": "back" } },
            { "id": "skill", "kind": "skillUp", "auto": true, "where": ["k1"], "shows": { "text": "k.step", "kind": "item" }, "turnIn": { "npc": "boss", "text": "back" } },
            { "id": "hunt", "kind": "kill", "monsters": [102], "count": 15, "shows": { "text": "h.step", "kind": "monster" }, "turnIn": { "npc": "boss", "text": "back" } }],
          "reward": { "xp": { "amount": 100 }, "full": "full", "busy": "busy" } }
        """;

    [Fact]
    public void AChooseAndASkillUp_AreReadWithTheOptionsOfEachClass()
    {
        var (d, faults) = Read(ChooseFile, "q_path.quest.json");

        faults.Should().BeEmpty();
        d!.Steps.Select(s => s.Kind).Should().Equal(StepKind.Choose, StepKind.SkillUp, StepKind.Kill);
        d.Steps[0].Choose!.Options["sura"].Should().Equal("s1", "s2");
        d.Steps[1].Auto.Should().BeTrue();
    }

    [Theory]
    [InlineData("\"warrior\": [\"w1\", \"w2\"]", "\"monk\": [\"w1\", \"w2\"]", "unknown_field")] // a class that does not exist (and the warrior is then missing)
    [InlineData("\"ninja\": [\"n1\", \"n2\"]", "\"ninja\": [\"n1\"]", "bad_value")] // 2 paths for each class
    [InlineData("\"ninja\": [\"n1\", \"n2\"]", "\"ninja\": [\"n1\", 2]", "bad_value")] // a key is text
    [InlineData("\"shaman\": [\"m1\", \"m2\"]", "\"x\": 1", "missing_field")] // a class with no paths
    [InlineData("\"confirm\": \"c\", ", "", "missing_field")] // a line missing
    [InlineData("\"wait\": \"w\", ", "", "missing_field")]
    public void AChooseThatIsWrong_IsRefusedWithItsPointer(string from, string to, string code)
    {
        var (d, faults) = Read(ChooseFile.Replace(from, to), "q_path.quest.json");

        d.Should().BeNull();
        faults.Should().Contain(f => f.Code == code && f.Pointer.StartsWith("/steps/0", StringComparison.Ordinal));
    }

    [Fact]
    public void AChooseAndASkillUpInsideAll_AreRefused()
    {
        var choose = Good.Replace("""{ "id": "wolves", "kind": "kill", "monsters": [106, 107], "count": 20, "shows": { "text": "w.step", "kind": "monster" } }""",
            """{ "id": "path", "kind": "choose", "unsure": "u", "confirm": "c", "sure": "s", "think": "t", "wait": "w", "options": { "warrior": ["a", "b"], "ninja": ["a", "b"], "sura": ["a", "b"], "shaman": ["a", "b"] }, "shows": { "text": "p.step", "kind": "person" } }""");
        var skill = Good.Replace("""{ "id": "wolves", "kind": "kill", "monsters": [106, 107], "count": 20, "shows": { "text": "w.step", "kind": "monster" } }""",
            """{ "id": "skill", "kind": "skillUp", "shows": { "text": "k.step", "kind": "item" } }""");

        Read(choose).Faults.Should().Contain(f => f.Code == "bad_value" && f.Pointer == "/steps/0/steps/0");
        Read(skill).Faults.Should().Contain(f => f.Code == "bad_value" && f.Pointer == "/steps/0/steps/0");
    }

    [Fact]
    public void AGroupLargerThanAParty_IsNotAGroup()
    {
        Read(Stone.Replace("\"members\": 3", "\"members\": 9"), "q_stone.quest.json").Faults.Should().Contain(f => f.Pointer == "/steps/0/members");
    }

    [Fact]
    public void AGroupOfOne_IsNotAGroup()
    {
        Read(Stone.Replace("\"members\": 3", "\"members\": 1"), "q_stone.quest.json").Faults.Should().Contain(f => f.Pointer == "/steps/0/members");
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
    public void AnIdThatBeginsWithAnUnderscoreBelongsToTheServer_AFileNeverTakesIt()
    {
        var (d, faults) = Read(Good.Replace("\"id\": \"q_one\"", "\"id\": \"_duel_block\""), "_duel_block.quest.json");

        d.Should().BeNull();
        faults.Should().Contain(f => f.Pointer == "/id" && f.Code == "bad_value");
        Read(Good.Replace("\"pages\"", "\"after\": [\"_duel_block\"], \"pages\"")).Faults.Should().Contain(f => f.Pointer == "/start/after");
    }

    /// <summary><c>quests/realm.json</c> holds the realm's own lines for every script</summary>
    [Fact]
    public void TheIdOfTheRealmsTexts_IsNoQuest()
    {
        var (d, faults) = Read(Good.Replace("\"id\": \"q_one\"", "\"id\": \"realm\""), "realm.quest.json");

        d.Should().BeNull();
        faults.Should().ContainSingle(f => f.Pointer == "/id" && f.Code == "bad_value");
    }

    [Fact]
    public void TheIdMustBeTheNameOfTheFile_AndANameIsOneThingInTheFile()
    {
        Read(Good, "other.quest.json").Faults.Should().Contain(f => f.Pointer == "/id");
        Read(Good.Replace("\"id\": \"wolves\"", "\"id\": \"boss\"")).Faults.Should().Contain(f => f.Code == "duplicate_id");
    }

    [Fact]
    public void AFileOverTheSizeIsNotRead_AndAnEnabledFalseFileMustBeRightToo()
    {
        var (d, faults) = Read(new string(' ', QuestDefinitionReader.MaxBytes + 1));

        d.Should().BeNull();
        faults.Should().ContainSingle(f => f.Code == "too_big");
        Read(Good.Replace("\"id\": \"q_one\",", "\"id\": \"q_one\", \"enabled\": false, \"nonsense\": 1,")).Faults.Should().Contain(f => f.Code == "unknown_field");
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
            var report = new ContentReport();
            QuestDefinitionReader.Read(Path.GetFileName(path), File.ReadAllBytes(path), report).Should().NotBeNull(string.Join("; ", report.Faults.Select(f => f.Pointer + " " + f.Message)));
        }
    }

    private const string Gather = """
        { "format": 1, "id": "q_two", "npcs": { "smith": 20016 }, "start": { "npc": "smith", "level": { "min": 6 } },
          "steps": [{ "id": "gather", "kind": "deliver", "flag": "claws", "npc": "smith", "item": 30028, "count": 5, "turnIn": { "npc": "smith" }, "shows": { "text": "c.step", "kind": "item" },
            "drops": [{ "monsters": [103, 104], "item": 30028, "percent": 20, "max": 5 }] }],
          "reward": { "items": [{ "item": 1001, "classes": ["ninja"], "paths": ["a", "none"] }, { "item": 20, "classes": ["warrior", "sura"] }], "full": "f", "busy": "b" } }
        """;

    [Fact]
    public void ADeliverStep_HasItsFlagItsDropsAndItsClassItems()
    {
        var (d, faults) = Read(Gather, "q_two.quest.json");

        faults.Should().BeEmpty();
        var step = d!.Steps.Single();
        (step.Kind, step.Flag, step.Item, step.Count, step.Npc).Should().Be((StepKind.Deliver, "claws", 30028u, 5, "smith"));
        step.Drops.Single().Should().BeEquivalentTo(new DropDef([103, 104], 30028, 20, 5));
        d.Reward!.Items.Select(i => (i.Item, string.Join(",", i.Classes), string.Join(",", i.Paths))).Should().Equal((1001u, "ninja", "a,none"), (20u, "warrior,sura", ""));
    }

    [Theory]
    [InlineData("\"classes\": [\"ninja\"]", "\"classes\": [\"bard\"]")]
    [InlineData("\"percent\": 20", "\"percent\": 200")]
    [InlineData("\"npc\": \"smith\", \"item\"", "\"npc\": \"nobody\", \"item\"")]
    public void ABadDeliverOrDropOrClass_IsAFault(string from, string to)
    {
        var (d, faults) = Read(Gather.Replace(from, to), "q_two.quest.json");

        d.Should().BeNull();
        faults.Should().NotBeEmpty();
    }

    [Fact]
    public void TheStartFlagsTheServerFlagAndTheNotice_AreReadAndTheirKeysAreChecked()
    {
        var json = Good.Replace("\"start\": {", "\"start\": { \"flags\": { \"given\": 1 },", StringComparison.Ordinal)
            .Replace("\"yang\": 50,", "\"yang\": 50, \"serverFlag\": \"bell_{empire}\", \"notice\": { \"text\": \"note\", \"with\": [\"where.{empire}\"] },", StringComparison.Ordinal);

        var (d, faults) = Read(json);

        faults.Should().BeEmpty();
        d!.Start.Flags.Should().Equal(("given", 1));
        d.Reward!.ServerFlag.Should().Be("bell_{empire}");
        d.TextKeys.Should().Contain(["note", "where.1", "where.2", "where.3"]);
    }

    [Theory]
    [InlineData("\"flags\": { \"done\": 1 },", "bad_value")]
    [InlineData("\"flags\": { \"wolves\": 1 },", "duplicate_id")]
    [InlineData("\"flags\": { \"a\": 1, \"b\": 1, \"c\": 1, \"d\": 1, \"e\": 1 },", "over_limit")]
    public void ABadStartFlag_IsAFault(string flags, string code)
    {
        var (_, faults) = Read(Good.Replace("\"start\": {", "\"start\": { " + flags, StringComparison.Ordinal));

        faults.Should().Contain(f => f.Code == code);
    }

    [Theory]
    [InlineData(", \"shows\": { \"text\": \"w.step\", \"kind\": \"monster\" } }]", " }]")] // a step that shows nothing
    [InlineData("\"turnIn\": { \"npc\": \"boss\", \"text\": \"back\" }", "\"turnIn\": { \"npc\": \"boss\" }")] // no way back to the person
    public void ARunningQuestAlwaysHasAStepToShowAndAWayBack_OtherwiseItIsAFault(string from, string to)
    {
        var (d, faults) = Read(Good.Replace(from, to, StringComparison.Ordinal));

        d.Should().BeNull();
        faults.Should().Contain(x => x.Code == "missing_field");
    }

    private const string Talk = """
        { "format": 1, "id": "q_talk", "npcs": { "boss": 20355, "guard": 20354 }, "start": { "npc": "boss", "pages": [["a"]] },
          "steps": [
            { "id": "meet", "kind": "talk", "turnIn": { "npc": "guard" }, "shows": { "text": "g.step", "kind": "person" }, "gives": [{ "item": 27001, "count": 5 }],
              "pages": [["g.1", "where.{map}"]], "full": "full", "busy": "busy" },
            { "id": "hunt", "kind": "kill", "monsters": [101], "count": 3, "turnIn": { "npc": "guard", "text": "g.step" }, "left": "left", "where": "where.{map}",
              "shows": { "text": "w.step", "kind": "monster" } }],
          "reward": { "yang": 5, "full": "full", "busy": "busy" } }
        """;

    [Fact]
    public void ATalkStep_GivesAndSaysWhenTheNpcTakesItIn_AndAMapKeyNeedsOnlyItsPlainText()
    {
        var (d, faults) = Read(Talk, "q_talk.quest.json");

        faults.Should().BeEmpty();
        var meet = d!.Steps[0];
        (meet.Kind, meet.Gives.Single().Item, meet.Gives.Single().Count, meet.Pages.Single().Length).Should().Be((StepKind.Talk, 27001u, (byte)5, 2));
        d.Steps[1].Where.Should().Equal("where.{map}");
        d.TextKeys.Should().Contain(["where", "g.1"]).And.NotContain("where.{map}");
    }

    [Theory]
    [InlineData("\"left\": \"left\", ", "\"left\": \"left\", \"gives\": [{ \"item\": 27001 }], \"full\": \"full\", \"busy\": \"busy\", ")] // the last step gives: the reward does
    [InlineData("[\"g.1\", \"where.{map}\"]], \"full\": \"full\", \"busy\": \"busy\" }", "[\"g.1\", \"where.{map}\"]] }")] // gives without full and busy
    public void ABadTalkOrGives_IsAFault(string from, string to)
    {
        var (d, faults) = Read(Talk.Replace(from, to, StringComparison.Ordinal), "q_talk.quest.json");

        d.Should().BeNull();
        faults.Should().NotBeEmpty();
    }

    [Fact]
    public void AQuestAsksByDefault_AskFalseTurnsItOff_AndItsAnswerTextsNeedAQuestThatAsks()
    {
        Read(Good).Definition!.Start.Ask.Should().BeEquivalentTo(new AskDef(null, null, null));
        Read(Good.Replace("\"start\": {", "\"start\": { \"ask\": false,", StringComparison.Ordinal)).Definition!.Start.Ask.Should().BeNull();

        var (d, faults) = Read(Good.Replace("\"start\": {", "\"start\": { \"ask\": false, \"accept\": \"a\",", StringComparison.Ordinal));

        d.Should().BeNull();
        faults.Should().Contain(x => x.Code == "unknown_field");
    }
}

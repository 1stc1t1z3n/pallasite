using System.Text.Json;
using AwesomeAssertions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Content;
using Pallasite.Game.Extensions;
using Pallasite.Game.Quest.Files;

namespace Game.Tests;

/// <summary><c>--check-quests</c>: every fault at once, in the folder and in its texts, without a server, and the exit code</summary>
public sealed class QuestCheckTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "qcheck-" + Guid.NewGuid().ToString("N"));

    public QuestCheckTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, true);

    private static string Definition(string id, string after = "", int yang = 100, string extra = "") => $$"""
        { "format": 1, "id": "{{id}}", "npcs": { "boss": 20355 },
          "start": { "npc": "boss", "level": { "min": 5, "tooLow": "low" }{{after}}, "pages": [["hello"]] },
          "steps": [{ "id": "run", "kind": "all", "turnIn": { "npc": "boss", "text": "back" },
            "steps": [{ "id": "wolves", "kind": "kill", "monsters": [106], "count": 3, "left": "left", "shows": { "text": "w.step", "kind": "monster" } }] }],
          "reward": { "yang": {{yang}}, "full": "full", "busy": "busy"{{extra}} } }
        """;

    private const string Texts = """
        { "low": { "pt": "Volta com nível 5.", "en": "Come back at level 5." }, "hello": { "pt": "Olá.", "en": "Hello." }, "back": { "pt": "Volta.", "en": "Back." },
          "left": { "pt": "Faltam {0}.", "en": "{0} to go." }, "w.step": { "pt": "Lobos", "en": "Wolves" },
          "full": { "pt": "Sem espaço.", "en": "No room." }, "busy": { "pt": "Tenta já.", "en": "Try now." } }
        """;

    private void Write(string name, string content) => File.WriteAllText(Path.Combine(_folder, name), content);

    private static async Task<(int Code, JsonElement Faults)> RunAsync(string target)
    {
        using var output = new StringWriter();
        var code = await QuestCheck.RunAsync(["--check-quests", target], output, TestContext.Current.CancellationToken);
        return (code!.Value, JsonDocument.Parse(output.ToString()).RootElement.Clone());
    }

    [Fact]
    public async Task AGoodFolder_IsSilent_AndExitsZero()
    {
        Write("q_one.quest.json", Definition("q_one"));
        Write("q_one.json", Texts);

        var (code, faults) = await RunAsync(_folder);

        faults.GetArrayLength().Should().Be(0, faults.ToString());
        code.Should().Be(0);
    }

    /// <summary>A map that a script asks about and the realm does not have: the question would never be true</summary>
    [Fact]
    public async Task AMapTheRealmDoesNotHave_IsAWarning_WithTheData()
    {
        Write("q_map.quest", """
            quest q_map "Mapa" | "Map"
            npc captain = 20355
            start {
                from captain
                offer {
                    if map is village or map is not vilage {
                        captain: "Olá." | "Hello."
                    }
                }
            }
            step talk {
                goal talk captain "Falar" | "Talk"
                on talk captain {
                    finish {
                        yang 1
                    }
                }
            }
            """);
        Write("atlasinfo.txt", "village\t409600\t896000\t4\t5\n");
        using var output = new StringWriter();

        await QuestCheck.RunAsync(["--check-quests", Path.Combine(_folder, "q_map.quest"), "--data", _folder, "--text"], output, TestContext.Current.CancellationToken);

        output.ToString().Should().Contain("'map is vilage' is never true").And.NotContain("'map is village'").And.Contain("line 6");
    }

    /// <summary>The data has one name for all languages: the check says which one an English text shows. It never stops anything</summary>
    [Fact]
    public void ANameOfTheDataInAnEnglishText_IsAWarning_WithTheData()
    {
        const string Quest = """
            // Names with words of their own and without.
            quest q_names "Nomes" | "Names"
            npc captain = 20355
            npc guard = 20354
            item cap = by class {
                warrior 1
                ninja 2
                sura 3
                shaman 4
            }
            monster prey = by level {
                to 9: 101
                above: 102
            }
            start {
                from captain
                offer {
                    say()
                    say()
                    captain: "Fala com o {npc:guard}. Um {item:cap}." | "Talk to the {npc:guard|Guard}. A {item:cap|cap}."
                    captain: "Há {monster:prey}." | "There is {monster:prey}."
                }
            }
            step hunt {
                goal kills: kill 1 prey "Matar" | "Slay"
                on done {
                    finish {
                        yang 1
                    }
                }
            }
            piece say() {
                captain: "Fala com o {npc:guard|Guarda}. Um {item:cap}." | "Talk to the {npc:guard}. A {item:cap}."
            }
            """;
        var monsters = Substitute.For<IMonsterManager>();
        monsters.GetMonster(Arg.Any<uint>()).Returns(c => new MonsterData { Type = c.Arg<uint>() > 20000 ? EEntityType.NPC : EEntityType.MONSTER, TranslatedName = c.Arg<uint>() == 20354 ? "Guarda da Cidade" : "Lobo" });
        var files = new[] { ("q_names.quest", System.Text.Encoding.UTF8.GetBytes(Quest)) };

        var without = new ContentReport();
        QuestCheck.Check(files, null, null, new QuestLimits(), without);
        without.Faults.Should().BeEmpty();

        var report = new ContentReport();
        QuestCheck.Check(files, monsters, null, new QuestLimits(), report);
        var names = report.Faults.Where(f => f.Code == "data_name").ToArray();
        names.Select(f => f.Message).Should().BeEquivalentTo(
            "'{npc:guard}' shows 'Guarda da Cidade' in the English text too. If that is not its English name, write your own words: {npc:guard|...}.",
            "'{monster:prey}' shows 'Lobo' in the English text too. If that is not its English name, write words at the end of each line of its 'by level'.");
        names.Should().OnlyContain(f => f.Severity == "warning");

        var many = Enumerable.Range(0, 80).Select(i => ($"q_{i}.quest", System.Text.Encoding.UTF8.GetBytes(Quest.Replace("q_names", $"q_{i}", StringComparison.Ordinal).Replace("from captain", $"from captain\n    level {i + 1} to {i + 1}", StringComparison.Ordinal)))).ToArray();
        var full = new ContentReport();
        QuestCheck.Check(many, monsters, null, new QuestLimits(), full);
        full.Faults.Should().Contain(f => f.Code == "data_name").And.NotContain(f => f.Code == ContentCodes.TooManyFaults);
    }

    [Fact]
    public async Task EveryFaultComesAtOnce_FromTheFiles_TheTextsAndTheFolder()
    {
        Write("q_one.quest.json", Definition("q_one", after: ", \"after\": [\"q_two\", \"nowhere\"]", yang: 9_999_999));
        Write("q_three.quest.json", Definition("q_three", extra: ", \"gold\": 1"));
        Write("q_one.json", Texts.Replace("\"busy\": { \"pt\": \"Tenta já.\", \"en\": \"Try now.\" }", "\"busy\": { \"pt\": \"/duelo agora\", \"en\": \"Try now.\" }"));
        Write("q_two.quest.json", Definition("q_two", after: ", \"after\": [\"q_one\"]"));
        Write("q_two.json", Texts.Replace("\"hello\"", "\"other\""));

        var (code, faults) = await RunAsync(_folder);

        var codes = faults.EnumerateArray().Select(f => (f.GetProperty("file").GetString(), f.GetProperty("code").GetString())).ToArray();
        codes.Should().Contain([("q_three.quest.json", "unknown_field"), ("q_one.quest.json", "over_limit"), ("q_one.quest.json", "unknown_quest"), ("q_one.quest.json", "circular_after"), ("q_one.json", "bad_text"), ("q_two.quest.json", "unknown_text_key")]);
        code.Should().Be(1);
        faults.EnumerateArray().Should().OnlyContain(f => f.GetProperty("message").GetString()!.Length > 0 && f.GetProperty("severity").GetString() != null);
    }

    /// <summary>A quest begins at every number of its person, so the other quest of the second number is found too</summary>
    [Fact]
    public async Task AQuestOnTheSecondNumberOfAPerson_IsAWarningToo()
    {
        Write("q_one.quest.json", Definition("q_one"));
        Write("q_one.json", Texts);
        Write("q_two.quest", """
            // A test.
            quest q_two "Dois" | "Two"
            npc guardian = 20354, 20355
            start {
                from guardian
                offer {
                    guardian: "Olá." | "Hello."
                }
            }
            step talk {
                goal talk guardian "Falar" | "Talk"
                on talk guardian {
                    finish {
                        yang 1
                    }
                }
            }
            """.ReplaceLineEndings("\n"));

        var (_, faults) = await RunAsync(_folder);

        faults.EnumerateArray().Select(f => f.GetProperty("code").GetString()).Should().Equal("same_npc_overlap");
    }

    [Fact]
    public async Task TwoQuestsOnOnePersonWithTheSameLevels_AreAWarning_NotAnError()
    {
        Write("q_one.quest.json", Definition("q_one"));
        Write("q_one.json", Texts);
        Write("q_two.quest.json", Definition("q_two"));
        Write("q_two.json", Texts);

        var (code, faults) = await RunAsync(_folder);

        faults.EnumerateArray().Select(f => (f.GetProperty("code").GetString(), f.GetProperty("severity").GetString())).Should().Equal(("same_npc_overlap", "warning"));
        code.Should().Be(0);
    }

    [Fact]
    public async Task AFileGiven_ChecksItsFolder_AndReportsThatFilesFaults()
    {
        Write("q_one.quest.json", Definition("q_one", yang: 9_999_999));
        Write("q_one.json", Texts);
        Write("q_two.quest.json", Definition("q_two", yang: 9_999_999));
        Write("q_two.json", Texts);

        var (_, faults) = await RunAsync(Path.Combine(_folder, "q_two.quest.json"));

        faults.EnumerateArray().Select(f => f.GetProperty("file").GetString()).Distinct().Should().Equal("q_two.quest.json");
    }

    [Fact]
    public async Task AFileThatDropsAStepOfTheShippedOne_IsAWarning()
    {
        var shipped = Path.Combine(_folder, "shipped");
        Directory.CreateDirectory(shipped);
        await File.WriteAllTextAsync(Path.Combine(shipped, "q_one.quest.json"), Definition("q_one").Replace("\"id\": \"wolves\"", "\"id\": \"wolves\"").Replace("\"id\": \"run\"", "\"id\": \"first\""), TestContext.Current.CancellationToken);
        Write("q_one.quest.json", Definition("q_one"));
        Write("q_one.json", Texts);
        using var output = new StringWriter();

        var code = await QuestCheck.RunAsync(["--check-quests", _folder, "--shipped", shipped], output, TestContext.Current.CancellationToken);

        var faults = JsonDocument.Parse(output.ToString()).RootElement.EnumerateArray().Select(f => f.GetProperty("code").GetString()).ToArray();
        faults.Should().Contain("step_dropped");
        code.Should().Be(0, "it is a warning");
    }

    /// <summary>A payment is paid once by its name: under a new name it would be paid again to whoever had it</summary>
    [Fact]
    public async Task AScriptThatDropsAPaymentOfTheShippedOne_IsAWarning()
    {
        const string Pays = "            pay toll {\n                yang 5\n            }\n";
        var shipped = Path.Combine(_folder, "shipped");
        Directory.CreateDirectory(shipped);
        var ours = Script.ReplaceLineEndings("\n").Replace("999999999", "1", StringComparison.Ordinal);
        var finish = ours[ours.IndexOf("            finish {", StringComparison.Ordinal)..];
        await File.WriteAllTextAsync(Path.Combine(shipped, "q_script.quest"), ours.Replace(finish, Pays + finish, StringComparison.Ordinal), TestContext.Current.CancellationToken);

        Write("q_script.quest", ours.Replace(finish, Pays.Replace("toll", "gate", StringComparison.Ordinal) + finish, StringComparison.Ordinal));
        (await CommandAsync("--check-quests", _folder, "--shipped", shipped, "--text")).Text.Should().Contain("the payment saved as 'paid_toll'");
        Write("q_script.quest", ours.Replace(finish, Pays.Replace("toll", "gate", StringComparison.Ordinal) + finish, StringComparison.Ordinal));
        await File.WriteAllTextAsync(Path.Combine(shipped, "q_script.quest"), ours.Replace(finish, Pays.Replace("toll", "toll saved as old_mark", StringComparison.Ordinal) + finish, StringComparison.Ordinal), TestContext.Current.CancellationToken);
        (await CommandAsync("--check-quests", _folder, "--shipped", shipped, "--text")).Text.Should().Contain("write 'pay new_name was saved as old_mark {'");
        Write("q_script.quest", ours.Replace(finish, Pays.Replace("toll", "gate was saved as old_mark", StringComparison.Ordinal) + finish, StringComparison.Ordinal));
        (await CommandAsync("--check-quests", _folder, "--shipped", shipped, "--text")).Should().Be((0, ""));
        await File.WriteAllTextAsync(Path.Combine(shipped, "q_script.quest"), ours.Replace(finish, Pays + finish, StringComparison.Ordinal), TestContext.Current.CancellationToken);
        Write("q_script.quest", ours.Replace(finish, Pays.Replace("toll", "gate was toll", StringComparison.Ordinal) + finish, StringComparison.Ordinal));
        (await CommandAsync("--check-quests", _folder, "--shipped", shipped, "--text")).Should().Be((0, ""));
    }

    /// <summary>The key of a text with no name is its place in the file: one line more above it and the words of a realm would be said by another line</summary>
    [Fact]
    public async Task ATextWithNoKey_IsNotReplacedByTheTextsFile()
    {
        var script = Script.ReplaceLineEndings("\n").Replace("999999999", "1", StringComparison.Ordinal).Replace("    back to boss", "    goal talk boss \"Falar\" | \"Talk\"\n    back to boss", StringComparison.Ordinal);
        Write("q_script.quest", script);
        Write("q_script.json", """{ "go": { "pt": "Anda daí.", "en": "Come on." }, "w.step": { "pt": "Cão", "en": "Dog" }, "run.2.step": { "pt": "Fala", "en": "Speak" }, "l21.13": { "pt": "Outra.", "en": "Another." } }""");

        var (code, text) = await CommandAsync("--check-quests", _folder, "--text");

        code.Should().Be(1);
        text.Should().Contain("'l21.13'").And.NotContain("'go'").And.NotContain("'w.step'").And.NotContain("'run.2.step'");
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Should().ContainSingle();
        Pallasite.Game.Quest.Scripts.ScriptCompiler.Read("q_script.quest", System.Text.Encoding.UTF8.GetBytes(script), new Pallasite.Game.Content.ContentReport())!.Script!.Texts.Keys
            .Should().Contain(["w.step", "run.2.step"], "a goal and a talk have names, so their texts are replaced");
    }

    [Fact]
    public async Task TheShippedQuests_PassTheCheck()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "content", "quests"))) dir = dir.Parent;

        var (code, faults) = await RunAsync(Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("content/quests"), "content", "quests"));

        faults.EnumerateArray().Where(f => f.GetProperty("severity").GetString() == "error").Should().BeEmpty();
        code.Should().Be(0);
    }

    [Fact]
    public async Task WithoutTheFlagNothingRuns_AndWithoutAPathItIsAnError()
    {
        using var output = new StringWriter();
        (await QuestCheck.RunAsync(["--other"], output, TestContext.Current.CancellationToken)).Should().BeNull();
        (await QuestCheck.RunAsync(["--check-quests"], output, TestContext.Current.CancellationToken)).Should().Be(1);
    }

    [Fact]
    public async Task TwoQuestsThatSetTheSameServerFlag_AreAWarning_ForTheKingdomsToo()
    {
        Write("q_one.quest.json", Definition("q_one", extra: ", \"serverFlag\": \"bell_{empire}\"").Replace("\"npc\": \"boss\", \"level\"", "\"npc\": \"boss\", \"ask\": false, \"level\""));
        Write("q_one.json", Texts);
        Write("q_two.quest.json", Definition("q_two", after: ", \"after\": [\"q_one\"]", extra: ", \"serverFlag\": \"bell_2\""));
        Write("q_two.json", Texts);

        var (_, faults) = await RunAsync(_folder);

        faults.EnumerateArray().Select(f => (f.GetProperty("code").GetString(), f.GetProperty("pointer").GetString())).Should().Contain(("bad_value", "/reward/serverFlag"));
    }

    private const string Script = """
        // Two hunts and a prize that this realm does not allow.
        quest q_script "Uma" | "One"

        npc boss = 20355
        monster dog = 106

        start {
            from boss
            level 5
            offer {
                boss: @go "Vai." | "Go."
            }
        }

        step run {
            goal w: kill 5 dog "Cães" | "Dogs"
            back to boss "Volta" | "Back"

            on talk boss {
                if done {
                    finish {
                        yang 999999999
                    }
                }
            }
        }

        """;

    private static async Task<(int? Code, string Text)> CommandAsync(params string[] args)
    {
        using var output = new StringWriter();
        var code = await QuestCheck.RunAsync(args, output, TestContext.Current.CancellationToken);
        return (code, output.ToString().ReplaceLineEndings("\n"));
    }

    [Fact]
    public async Task AScript_IsCheckedTidiedAndTold()
    {
        Write("q_script.quest", Script.ReplaceLineEndings("\n"));
        Write("q_script.json", """{ "go": { "pt": "Anda daí.", "en": "Come on." } }""");

        var (code, text) = await CommandAsync("--check-quests", _folder, "--text");
        code.Should().Be(1);
        text.Should().StartWith("q_script.quest, line 21, column 13: The reward gives 999999999 yang");

        (await CommandAsync("--format-quests", _folder, "--verify")).Should().Be((0, ""));
        Write("q_script.quest", Script.ReplaceLineEndings("\n").Replace("    level 5", "  level   5", StringComparison.Ordinal));
        (await CommandAsync("--format-quests", _folder, "--verify")).Code.Should().Be(1);
        (await CommandAsync("--format-quests", _folder)).Should().Be((0, "q_script.quest: written\n"));
        (await File.ReadAllTextAsync(Path.Combine(_folder, "q_script.quest"), TestContext.Current.CancellationToken)).Should().Be(Script.ReplaceLineEndings("\n"));

        (await CommandAsync("--describe-quests", _folder, "--language", "pt")).Text.Should().Be("Uma (q_script)\n  Quem: boss (20355), nível 5+\n  run: matar 5 dog (106). Depois voltar a boss (20355)\n  Prémio: 999999999 yang\n\n");
    }
}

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

    /// <summary>A small quest of the person 20355, for levels from 5: three wolves, back to him, a prize</summary>
    private static string Definition(string id, string after = "", int yang = 100, string top = "", string prize = "") => $$"""
        // A test.
        quest {{id}} "Um" | "One"
        npc boss = 20355
        monster wolf = 106
        {{top}}
        start {
            from boss
            level 5
            {{after}}
            offer {
                boss: @hello "Olá." | "Hello."
            }
        }
        step run {
            goal wolves: kill 3 wolf "Lobos" | "Wolves"
            back to boss "Volta" | "Back"
            on talk boss {
                if done {
                    finish {
                        yang {{yang}}
                        {{prize}}
                    }
                }
            }
        }
        """.ReplaceLineEndings("\n");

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
        Write("q_one.quest", Definition("q_one"));
        Write("q_one.json", """{ "hello": { "pt": "Bom dia.", "en": "Good morning." } }""");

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

    /// <summary>The second sources that the start warns of, from the realm's files alone: the chests and the dungeons of <c>--data</c>, the periods of <c>--config</c></summary>
    [Theory]
    [InlineData("chest", true, true)]
    [InlineData("dungeon", true, true)]
    [InlineData("period", true, true)]
    [InlineData("none", true, false)]
    [InlineData("dungeon", false, false)]
    public async Task AnItemThatBeginsAQuest_AndComesFromElsewhereToo_IsAWarning(string from, bool repeats, bool warned)
    {
        var data = Path.Combine(_folder, "data");
        Directory.CreateDirectory(Path.Combine(data, "dungeons"));
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "item_proto"), Path.Combine(data, "item_proto"));
        using var files = new Microsoft.Extensions.FileProviders.PhysicalFileProvider(data);
        var items = new Pallasite.Game.ItemManager(Microsoft.Extensions.Logging.Abstractions.NullLogger<Pallasite.Game.ItemManager>.Instance, files, Microsoft.Extensions.Options.Options.Create(new GameOptions()));
        await items.LoadAsync(TestContext.Current.CancellationToken);
        var (box, book) = (items.Items[0].Id, items.Items[^1].Id);
        if (from == "chest") await File.WriteAllTextAsync(Path.Combine(data, "special_item_group.txt"), $"Group Box\n{{\n\tVnum\t{box}\n\tType\tspecial\n\t1\t{book}\t1\t100\n}}\n", TestContext.Current.CancellationToken);
        if (from == "dungeon")
            await File.WriteAllTextAsync(Path.Combine(data, "dungeons", "cave.json"), $$"""
                { "id": "cave", "map": "test_map", "entry": { "npc": 9000, "minLevel": 5, "maxLevel": 50, "minPlayers": 1, "maxPlayers": 4, "x": 500, "y": 500 },
                  "exit": { "map": "test_map", "x": 600, "y": 600 }, "timeLimitSeconds": 600,
                  "prize": { "perDay": 1, "experience": 100, "items": [ { "item": {{book}}, "count": 1, "oneIn": 4 } ] },
                  "phases": [ { "at": { "x": 500, "y": 500 }, "spawn": [ { "monster": 42, "x": 500, "y": 500 } ], "until": { "killed": 42 } } ] }
                """, TestContext.Current.CancellationToken);
        var config = Path.Combine(_folder, "realm.config");
        await File.WriteAllTextAsync(config, from == "period" ? $$"""{ "Game": { "Periods": { "Dates": { "halloween": { "Start": "2030-10-25 00:00", "End": "2030-11-02 00:00" } }, "Drops": [ { "Item": {{book}}, "Period": "halloween" } ] } } }""" : "{}", TestContext.Current.CancellationToken);
        Write("q_book.quest", $$"""
            // A letter.
            quest q_book "Carta" | "Letter"
            item old_letter = {{book}}
            monster wolf = 106
            start {
                on use old_letter
                {{(repeats ? "repeats" : "")}}
            }
            step hunt {
                goal wolves: kill 1 wolf "Lobo" | "Wolf"
                on done {
                    finish {
                        yang 5
                    }
                }
            }
            """.ReplaceLineEndings("\n"));
        using var output = new StringWriter();

        await QuestCheck.RunAsync(["--check-quests", Path.Combine(_folder, "q_book.quest"), "--data", data, "--config", config, "--text"], output, TestContext.Current.CancellationToken);

        output.ToString().Split("also comes from a chest").Length.Should().Be(warned ? 2 : 1, output.ToString());
        output.ToString().Should().NotContain("cannot be read");
    }

    /// <summary>The data has one name for all languages: the check says which one an English text shows. It never stops anything</summary>
    [Fact]
    public void ANameOfTheDataInAnEnglishText_IsAWarning_WithTheData()
    {
        var quest = """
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
            """.ReplaceLineEndings("\n");
        var monsters = Substitute.For<IMonsterManager>();
        monsters.GetMonster(Arg.Any<uint>()).Returns(c => new MonsterData { Type = c.Arg<uint>() > 20000 ? EEntityType.NPC : EEntityType.MONSTER, TranslatedName = c.Arg<uint>() == 20354 ? "Guarda da Cidade" : "Lobo" });
        var files = new[] { ("q_names.quest", System.Text.Encoding.UTF8.GetBytes(quest)) };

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

        var many = Enumerable.Range(0, 80).Select(i => ($"q_{i}.quest", System.Text.Encoding.UTF8.GetBytes(quest.Replace("q_names", $"q_{i}", StringComparison.Ordinal).Replace("from captain", $"from captain\n    level {i + 1} to {i + 1}", StringComparison.Ordinal)))).ToArray();
        var full = new ContentReport();
        QuestCheck.Check(many, monsters, null, new QuestLimits(), full);
        full.Faults.Should().Contain(f => f.Code == "data_name").And.NotContain(f => f.Code == ContentCodes.TooManyFaults);
    }

    [Fact]
    public async Task EveryFaultComesAtOnce_FromTheFiles_TheTextsAndTheFolder()
    {
        Write("q_one.quest", Definition("q_one", after: "after q_two, nowhere", yang: 9_999_999));
        Write("q_three.quest", Definition("q_three", top: "gold 1"));
        Write("q_one.json", """{ "hello": { "pt": "/duelo agora", "en": "Try now." } }""");
        Write("q_two.quest", Definition("q_two", after: "after q_one"));
        Write("q_old.quest.json", "{}");
        Write("q_older.quest.json", "not even JSON");

        var (code, faults) = await RunAsync(_folder);

        var codes = faults.EnumerateArray().Select(f => (f.GetProperty("file").GetString(), f.GetProperty("code").GetString())).ToArray();
        codes.Should().Contain([("q_one.quest", "over_limit"), ("q_one.quest", "unknown_quest"), ("q_one.quest", "circular_after"), ("q_one.json", "bad_text"), ("q_old.quest.json", "old_quest_file"), ("q_older.quest.json", "old_quest_file")]);
        codes.Select(c => c.Item1).Should().Contain("q_three.quest");
        faults.EnumerateArray().First(f => f.GetProperty("file").GetString() == "q_old.quest.json").GetProperty("message").GetString().Should().Contain("writing-quests.md").And.EndWith("then take this file away.");
        code.Should().Be(1);
        faults.EnumerateArray().Should().OnlyContain(f => f.GetProperty("message").GetString()!.Length > 0 && f.GetProperty("severity").GetString() != null);
    }

    /// <summary>A quest begins at every number of its person, so the other quest of the second number is found too</summary>
    [Fact]
    public async Task AQuestOnTheSecondNumberOfAPerson_IsAWarningToo()
    {
        Write("q_one.quest", Definition("q_one"));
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
        Write("q_one.quest", Definition("q_one"));
        Write("q_two.quest", Definition("q_two"));

        var (code, faults) = await RunAsync(_folder);

        faults.EnumerateArray().Select(f => (f.GetProperty("code").GetString(), f.GetProperty("severity").GetString())).Should().Equal(("same_npc_overlap", "warning"));
        code.Should().Be(0);
    }

    /// <summary>A quest of one step that drops the claw and takes it back; <paramref name="drop"/> empty: it only asks for it</summary>
    private static string Claws(string id, string start = "", string drop = "drop claw from wolf 50% up to 2", string prize = "") => $$"""
        // A test.
        quest {{id}} "Um" | "One"
        npc boss = 20355
        monster wolf = 106
        item claw = 30028
        start {
            from boss
            level 5
            {{start}}
            offer {
                boss: "Olá." | "Hello."
            }
        }
        step gather {
            goal claws: bring 2 claw to boss "Garras" | "Claws"
            {{drop}}
            on talk boss {
                if done {
                    finish {
                        yang 1
                        {{prize}}
                    }
                }
            }
        }
        """.ReplaceLineEndings("\n");

    /// <summary>Two quests may drop and take the same item only when a piece of one can never be handed in to the other, as at the start of a server</summary>
    [Theory]
    [InlineData("after q_one", "drop claw from wolf 50% up to 2", "", false)]
    [InlineData("", "drop claw from wolf 50% up to 2", "", true)] // open at the same time
    [InlineData("after q_one\n    daily \"Volta.\" | \"Back.\"", "drop claw from wolf 50% up to 2", "", true)] // can be done again
    [InlineData("after q_one", "", "", true)] // the other only takes it
    [InlineData("after q_one", "drop claw from wolf 50% up to 2", "item claw", true)] // the other gives it as a prize
    [InlineData("after q_one", "drop claw from wolf 50% up to 2 tradeable", "", true)]
    public async Task AQuestItemOfTwoQuests_WithTheData(string start, string secondDrop, string prize, bool fault)
    {
        Write("q_one.quest", Claws("q_one"));
        Write("q_two.quest", Claws("q_two", start, secondDrop, prize));

        var faults = await WithDataAsync();

        faults.Any(f => f is ("q_one.quest", "ordinary_item")).Should().Be(fault, string.Join(", ", faults));
    }

    [Theory]
    [InlineData("shop")]
    [InlineData("shipped")]
    public async Task ADropThatTheRealmsOtherFilesName_IsAFault_WithTheData(string where)
    {
        Write("q_one.quest", Claws("q_one"));
        if (where == "shop")
        {
            Write("shops.tsv", "vnum\tname\tnpc_vnum\n1\tstore\t9003\n");
            Write("shop_items.tsv", "shop_vnum\titem_vnum\tcount\n1\t30028\t1\n");
        }
        else
        {
            Directory.CreateDirectory(Path.Combine(_folder, "quests", "shipped"));
            // its texts are beside it, as the server ships them: the check reads those too
            Write(Path.Combine("quests", "shipped", "q_old.quest"), Claws("q_old", drop: "").Replace("boss: \"Olá.\" | \"Hello.\"", "boss: @hello", StringComparison.Ordinal));
            Write(Path.Combine("quests", "shipped", "q_old.json"), """{ "hello": { "pt": "Bom dia.", "en": "Good morning." } }""");
        }

        var faults = await WithDataAsync();

        faults.Should().Contain(("q_one.quest", "ordinary_item"));
        faults.Should().ContainSingle(f => f.Code == "not_checked", "what only a server checks is said in one line");
        faults.Should().NotContain(f => f.File.StartsWith("q_old", StringComparison.Ordinal), "a shipped file of the server has nothing wrong");
    }

    private async Task<List<(string File, string Code)>> WithDataAsync()
    {
        using var output = new StringWriter();
        await QuestCheck.RunAsync(["--check-quests", _folder, "--data", _folder], output, TestContext.Current.CancellationToken);
        return [.. JsonDocument.Parse(output.ToString()).RootElement.EnumerateArray().Select(f => (f.GetProperty("file").GetString()!, f.GetProperty("code").GetString()!))];
    }

    [Fact]
    public async Task AFileGiven_ChecksItsFolder_AndReportsThatFilesFaults()
    {
        Write("q_one.quest", Definition("q_one", yang: 9_999_999));
        Write("q_two.quest", Definition("q_two", yang: 9_999_999));

        var (_, faults) = await RunAsync(Path.Combine(_folder, "q_two.quest"));

        faults.EnumerateArray().Select(f => f.GetProperty("file").GetString()).Distinct().Should().Equal("q_two.quest");
    }

    [Fact]
    public async Task AFileThatDropsAStepOfTheShippedOne_IsAWarning()
    {
        var shipped = Path.Combine(_folder, "shipped");
        Directory.CreateDirectory(shipped);
        await File.WriteAllTextAsync(Path.Combine(shipped, "q_one.quest"), Definition("q_one").Replace("step run", "step first", StringComparison.Ordinal), TestContext.Current.CancellationToken);
        Write("q_one.quest", Definition("q_one"));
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
        var ours = Script.Replace("999999999", "1", StringComparison.Ordinal);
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
        var script = Script.Replace("999999999", "1", StringComparison.Ordinal).Replace("    back to boss", "    goal talk boss \"Falar\" | \"Talk\"\n    back to boss", StringComparison.Ordinal);
        Write("q_script.quest", script);
        Write("q_script.json", """{ "go": { "pt": "Anda daí.", "en": "Come on." }, "w.step": { "pt": "Cão", "en": "Dog" }, "run.2.step": { "pt": "Fala", "en": "Speak" }, "l21.13": { "pt": "Outra.", "en": "Another." } }""");

        var (code, text) = await CommandAsync("--check-quests", _folder, "--text");

        code.Should().Be(1);
        text.Should().Contain("'l21.13'").And.NotContain("'go'").And.NotContain("'w.step'").And.NotContain("'run.2.step'");
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Should().ContainSingle();
        Pallasite.Game.Quest.Scripts.ScriptCompiler.Read("q_script.quest", System.Text.Encoding.UTF8.GetBytes(script), new Pallasite.Game.Content.ContentReport())!.Script.Texts.Keys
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
    public async Task TwoQuestsThatAddToTheSameNumberOfTheServer_AreAnError_ForTheKingdomsToo()
    {
        Write("q_one.quest", Definition("q_one", top: "server bells = \"bell_{kingdom}\"", prize: "add 1 to bells"));
        Write("q_two.quest", Definition("q_two", after: "after q_one", top: "server bells = \"bell_2\"", prize: "add 1 to bells"));

        var (_, faults) = await RunAsync(_folder);

        faults.EnumerateArray().Select(f => (f.GetProperty("code").GetString(), f.GetProperty("pointer").GetString())).Should().Contain(("bad_value", ", line 5, column 8"));
    }

    private static readonly string Script = """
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

        """.ReplaceLineEndings("\n");

    private static async Task<(int? Code, string Text)> CommandAsync(params string[] args)
    {
        using var output = new StringWriter();
        var code = await QuestCheck.RunAsync(args, output, TestContext.Current.CancellationToken);
        return (code, output.ToString().ReplaceLineEndings("\n"));
    }

    /// <summary>With the line ends of Windows too: the same places and texts, and they are not untidy</summary>
    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public async Task AScript_IsCheckedTidiedAndTold(string lineEnd)
    {
        Write("q_script.quest", Script.Replace("\n", lineEnd, StringComparison.Ordinal));
        Write("q_script.json", """{ "go": { "pt": "Anda daí.", "en": "Come on." } }""");

        var (code, text) = await CommandAsync("--check-quests", _folder, "--text");
        code.Should().Be(1);
        text.Should().StartWith("q_script.quest, line 21, column 13: The reward gives 999999999 yang");

        (await CommandAsync("--format-quests", _folder, "--verify")).Should().Be((0, ""));
        Write("q_script.quest", Script.Replace("    level 5", "  level   5", StringComparison.Ordinal).Replace("\n", lineEnd, StringComparison.Ordinal));
        (await CommandAsync("--format-quests", _folder, "--verify")).Code.Should().Be(1);
        (await CommandAsync("--format-quests", _folder)).Should().Be((0, "q_script.quest: written\n"));
        (await File.ReadAllTextAsync(Path.Combine(_folder, "q_script.quest"), TestContext.Current.CancellationToken)).Should().Be(Script);

        (await CommandAsync("--describe-quests", _folder, "--language", "pt")).Text.Should().Be("Uma (q_script)\n  Quem: boss (20355), nível 5+\n  run: matar 5 dog (106). Depois voltar a boss (20355)\n  Prémio: 999999999 yang\n\n");
    }
}

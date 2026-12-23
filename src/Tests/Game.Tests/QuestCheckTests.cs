using System.Text.Json;
using AwesomeAssertions;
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
}

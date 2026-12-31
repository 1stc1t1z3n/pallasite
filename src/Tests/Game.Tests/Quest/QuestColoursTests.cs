using System.Text.Json;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Pallasite.Game.Quest.Files;
using Pallasite.Game.Quest.Scripts;
using Xunit;

namespace Game.Tests;

/// <summary>What <c>tools/vscode-quests</c> knows of the language must be what the server knows: a word that is added here and not there would stay without a colour</summary>
public sealed class QuestColoursTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "tools", "vscode-quests"))) dir = dir.Parent;
        return dir!.FullName;
    }

    private static JsonElement Read(params string[] path)
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Path.Combine([Root(), "tools", "vscode-quests", .. path])));
        return file.RootElement.Clone();
    }

    private static Regex[] Coloured() =>
        [.. Read("syntaxes", "quest.tmLanguage.json").GetProperty("repository").GetProperty("words").GetProperty("patterns").EnumerateArray().Select(p => new Regex(p.GetProperty("match").GetString()!))];

    [Fact]
    public void EveryWordOfTheLanguage_HasOneColour()
    {
        var colours = Coloured();
        string[] words =
        [
            .. ScriptCompiler.Reserved.Except(["party_size", "wears", "near"]), // kept for later: not of today's language
            .. ScriptCompiler.StartWords, .. ScriptCompiler.StepWords, .. ScriptCompiler.EventWords, .. ScriptCompiler.ActWords, .. ScriptCompiler.PayWords, .. ScriptCompiler.Facts,
            .. ScriptCompiler.ClassNames, .. ScriptCompiler.KingdomNames, .. ScriptCompiler.PathNames, .. ScriptCompiler.HuntWords, .. ScriptCompiler.BookWords, .. ScriptCompiler.PickWords, "pick", "all", "tradeable", "itself",
        ];

        new Regex(Read("syntaxes", "quest.tmLanguage.json").GetProperty("repository").GetProperty("hunt").GetProperty("match").GetString()!).Match("hunt 7: kill 10 boar").Groups[1].Value.Should().Be("hunt", "only at the top: a step may be called so");
        words.Distinct().Where(w => colours.Count(c => c.Match(w).Value == w) != 1).Should().BeEmpty();
        ScriptBonus.Names.Keys.Where(b => !colours[0].IsMatch($"bonus {b} 5") || colours[0].IsMatch(b)).Should().BeEmpty("the names of the bonuses have a colour after that word, and only there");
    }

    /// <summary>A line begins with a word of the language, or with a name that is followed by what it says or is given</summary>
    [Fact]
    public void EveryLineOfTheShippedScripts_BeginsWithAColour()
    {
        var colours = Coloured();
        foreach (var file in Directory.GetFiles(Path.Combine(Root(), "content", "quests"), "*.quest"))
        {
            foreach (var line in ScriptReader.Lines(File.ReadAllText(file), (_, _, _) => { }).Where(l => l.Count > 0 && l[0].Kind == TokenKind.Word))
            {
                (line.Count > 1 && line[1].Text is ":" or "(" || colours.Any(c => c.Match(line[0].Text).Value == line[0].Text)).Should().BeTrue($"{Path.GetFileName(file)}, line {line[0].Line}: {line[0].Text}");
            }
        }
    }

    /// <summary>The patterns run here in the regex engine of .NET. VS Code has its own (JavaScript's for the faults, Oniguruma for the colours), so they keep to what all three read alike</summary>
    [Fact]
    public async Task TheFaultsOfTheCheck_AreReadWithTheirPlaceAsync()
    {
        var folder = Directory.CreateTempSubdirectory("quest-colours");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "bad.quest"), "quest bad \"A\" | \"B\"\n    foo\n", TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(folder.FullName, "old.quest.json"), "{}", TestContext.Current.CancellationToken);
            await using var output = new StringWriter();
            await QuestCheck.RunAsync([QuestCheck.Option, folder.FullName, "--text"], output, TestContext.Current.CancellationToken);
            var lines = output.ToString().ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
            var matchers = Read("package.json").GetProperty("contributes").GetProperty("problemMatchers").EnumerateArray().Select(m => m.GetProperty("pattern")).ToArray();

            var read = new List<(string File, string Line, string Severity)>();
            foreach (var line in lines)
            {
                var hit = matchers.Select(p => (Pattern: p, Match: Regex.Match(line, p.GetProperty("regexp").GetString()!))).Where(m => m.Match.Success).Should().ContainSingle(line).Subject;
                string Group(string name) => hit.Pattern.TryGetProperty(name, out var n) ? hit.Match.Groups[n.GetInt32()].Value : "";
                read.Add((Group("file"), Group("line"), Group("severity")));
                Group("message").Should().NotBeEmpty().And.NotContain("(warning)");
            }

            read.Should().Contain([("bad.quest", "1", "warning"), ("bad.quest", "2", ""), ("old.quest.json", "", "")]);
            Read("tasks.json").GetProperty("tasks")[0].GetProperty("problemMatcher").EnumerateArray().Select(m => m.GetString()!.TrimStart('$'))
                .Should().Equal(Read("package.json").GetProperty("contributes").GetProperty("problemMatchers").EnumerateArray().Select(m => m.GetProperty("name").GetString()));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    /// <summary>Every pattern is one that can be read, and the files they name are there</summary>
    [Fact]
    public void TheFilesOfTheExtension_AreWhole()
    {
        var gives = Read("package.json").GetProperty("contributes");
        foreach (var path in new[] { gives.GetProperty("languages")[0].GetProperty("configuration"), gives.GetProperty("grammars")[0].GetProperty("path") })
            File.Exists(Path.Combine(Root(), "tools", "vscode-quests", path.GetString()!)).Should().BeTrue();
        Read("syntaxes", "quest.tmLanguage.json").GetProperty("scopeName").GetString().Should().Be(gives.GetProperty("grammars")[0].GetProperty("scopeName").GetString());
        var rules = Read("language-configuration.json").GetProperty("indentationRules");
        var opens = new Regex(rules.GetProperty("increaseIndentPattern").GetString()!);
        opens.IsMatch("    on talk captain {").Should().BeTrue();
        opens.IsMatch("option \"Sim {x}\" | \"Yes\" { // a note").Should().BeTrue();
        opens.IsMatch("captain: \"Olá {").Should().BeFalse();
        opens.IsMatch("// a note {").Should().BeFalse();
        foreach (var rule in Read("syntaxes", "quest.tmLanguage.json").GetProperty("repository").EnumerateObject())
            foreach (var name in new[] { "match", "begin", "end" })
                if (rule.Value.TryGetProperty(name, out var pattern)) FluentActions.Invoking(() => new Regex(pattern.GetString()!)).Should().NotThrow(rule.Name);
    }
}

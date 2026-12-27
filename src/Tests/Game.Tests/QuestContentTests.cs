using System.Text.Json;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Pallasite.Game.Content;
using Pallasite.Game.Quest.Scripts;
using Xunit;

namespace Game.Tests;

/// <summary>What every shipped quest text must hold, whoever wrote it: no command a player is asked to type, and quantities in digits in both languages</summary>
public sealed partial class QuestContentTests
{
    // the quantities and the idioms of them; "one", "um" and "uma" are pronouns and articles as often as numbers, and the titles are names
    [GeneratedRegex(@"\b(two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety|hundred|thousand|twice|thrice|dois|duas|tr[eê]s|quatro|cinco|seis|sete|oito|nove|dez|onze|doze|treze|catorze|quinze|dezasseis|dezassete|dezoito|dezanove|vinte|trinta|quarenta|cinquenta|sessenta|setenta|oitenta|noventa|cem|cento|mil)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NumberWord();

    [GeneratedRegex(@"(^|[\s(""'])/[A-Za-z]", RegexOptions.CultureInvariant)]
    private static partial Regex Command();

    private static IEnumerable<(string File, string Key, string Language, string Text)> AllTexts()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "content", "quests"))) dir = dir.Parent;
        var root = Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("content/quests"), "content", "quests");
        foreach (var file in Directory.GetFiles(root, "*.json").Where(f => !f.EndsWith(".quest.json", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            foreach (var entry in doc.RootElement.EnumerateObject())
                foreach (var language in new[] { "pt", "en" })
                    if (entry.Value.TryGetProperty(language, out var text) && text.GetString() is { } s)
                        yield return (Path.GetFileName(file), entry.Name, language, s);
        }

        foreach (var file in Directory.GetFiles(root, "*.quest").Order(StringComparer.Ordinal))
        {
            var script = ScriptCompiler.Read(Path.GetFileName(file), File.ReadAllBytes(file), new ContentReport())?.Script;
            script.Should().NotBeNull($"{Path.GetFileName(file)} is a script with no fault");
            foreach (var (key, text) in script!.Texts)
            {
                yield return (Path.GetFileName(file), key, "pt", text.Pt);
                yield return (Path.GetFileName(file), key, "en", text.En);
            }
        }
    }

    [Fact]
    public void ThereAreQuestTexts_ToCheck() => AllTexts().Should().NotBeEmpty();

    [Fact]
    public void NoText_AsksAPlayerToTypeACommand() =>
        AllTexts().Where(t => Command().IsMatch(t.Text)).Select(t => $"{t.File} {t.Key} {t.Language}: {t.Text}").Should().BeEmpty();

    [Fact]
    public void Quantities_AreDigitsInBothLanguages() =>
        AllTexts().Where(t => t.Key != "title" && !t.Key.EndsWith(".title", StringComparison.Ordinal) && NumberWord().IsMatch(t.Text))
            .Select(t => $"{t.File} {t.Key} {t.Language}: {t.Text}").Should().BeEmpty();
}

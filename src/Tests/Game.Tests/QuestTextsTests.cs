using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Quest;
using Xunit;

namespace Game.Tests;

/// <summary>QM-10: the texts of the quests come from files, one per quest with both languages in it, with the limits of the writing guide</summary>
public class QuestTextsTests
{
    private sealed class Recorder : ILogger<QuestTexts>
    {
        public List<LogLevel> Levels { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Levels.Add(logLevel);
    }

    private static string Fifty => new('a', 50);

    private static QuestTexts Texts(bool strict, ILogger<QuestTexts>? logger = null, IFileProvider? files = null) =>
        new(logger ?? NullLogger<QuestTexts>.Instance, files ?? new NullFileProvider(),
            Options.Create(new GameOptions { Quests = new QuestOptions { RefuseBadTexts = strict } }));

    /// <summary>One file, <c>{ "key": { "pt": ..., "en": ... } }</c>, from the pairs given</summary>
    private static (string, string)[] File(params (string Key, string Pt, string En)[] pairs) =>
        [("sino_01.json", "{" + string.Join(",", pairs.Select(p =>
            $"{System.Text.Json.JsonSerializer.Serialize(p.Key)}: {{\"pt\": {System.Text.Json.JsonSerializer.Serialize(p.Pt)}, \"en\": {System.Text.Json.JsonSerializer.Serialize(p.En)}}}")) + "}")];

    private static (string, string)[] Same(string key, string text) => File((key, text, text));

    [Fact]
    public void ATextIsShownInTheLanguageOfThePlayer_WithItsArguments()
    {
        var texts = Texts(strict: true);
        texts.Load(File(("greet", "Bom dia, {0}.", "Good morning, {0}."), ("intro.title", "Recém-Chegado", "Newcomer")));

        texts.Say("sino_01", "greet", Language.Pt, ["Ana"]).Should().Be("Bom dia, Ana.");
        texts.Say("sino_01", "greet", Language.En, ["Ana"]).Should().Be("Good morning, Ana.");
        texts.Say("sino_01", "intro.title", Language.Pt, []).Should().Be("Recém-Chegado");
    }

    [Fact]
    public void AKeyTheFilesDoNotHave_ShowsAsAMark_AndNeverThrows()
    {
        var texts = Texts(strict: true);
        texts.Load([("sino_01.json", "{}")]);

        texts.Say("sino_01", "nothing", Language.Pt, []).Should().Be("<sino_01.nothing>");
    }

    [Theory]
    [InlineData("line", 50, true)]
    [InlineData("line", 51, false)]
    [InlineData("intro.title", 28, true)]
    [InlineData("intro.title", 29, false)]
    [InlineData("hunt.counter", 16, true)]
    [InlineData("hunt.counter", 17, false)]
    [InlineData("ask.option1", 30, true)]
    [InlineData("ask.option1", 31, false)]
    [InlineData("arrow.target", 32, true)]
    [InlineData("arrow.target", 33, false)]
    public void TheLimitsOfTheWritingGuide_AreCheckedAtTheStart(string key, int length, bool fits)
    {
        var strict = () => Texts(strict: true).Load(Same(key, new string('a', length)));

        if (fits) strict.Should().NotThrow();
        else strict.Should().Throw<FatalLoadException>().WithMessage($"*{key}*at most*");
    }

    [Fact]
    public void AnArgumentCountsAsThreeCharacters_InTheCheckOfTheFile()
    {
        var line = new string('a', 47) + "{0}"; // 50
        Texts(strict: true).Load(Same("line", line));

        var again = () => Texts(strict: true).Load(Same("line", line + "a"));
        again.Should().Throw<FatalLoadException>();
    }

    [Fact]
    public void ALineThatTheRealArgumentMakesTooLong_IsLogged_AndStillShown()
    {
        var logger = new Recorder();
        var texts = Texts(strict: true, logger);
        texts.Load(Same("line", new string('a', 40) + "{0}"));
        var name = new string('n', 23); // the longest name a player can have

        var line = texts.Say("sino_01", "line", Language.Pt, [name]);

        line.Should().EndWith(name);
        logger.Levels.Should().Contain(LogLevel.Warning);
    }

    [Fact]
    public void TheArguments_LoseTheMarksOfTheScriptAndTheControlCharacters_TheTextDoesNot()
    {
        var texts = Texts(strict: true);
        texts.Load(Same("line", "Hi {0}!"));

        texts.Say("sino_01", "line", Language.Pt, ["a[b]c;d|e\nf\u0001g"]).Should().Be("Hi abcdefg!");
        texts.Say("sino_01", "line", Language.Pt, [42]).Should().Be("Hi 42!");
    }

    [Fact]
    public void EveryArgument_IsMadeAStringFirst_ATextInThePlayersLanguage_AndCleaned()
    {
        var texts = Texts(strict: true);
        texts.Load(File(("line", "{0} {1} {2} {3}", "{0} {1} {2} {3}")));
        var other = new Pallasite.API.Text("t.other", "Ola", "Hello");

        var line = texts.Say("sino_01", "line", Language.En, ['[', other, new FreeText(), 7]);

        line.Should().Be(" Hello abc 7");
    }

    private sealed class FreeText
    {
        public override string ToString() => "a;b]c";
    }

    [Fact]
    public void InProduction_ABrokenText_IsLoggedAndStillUsed()
    {
        var logger = new Recorder();
        var texts = Texts(strict: false, logger);

        texts.Load(Same("line", Fifty + "x"));

        texts.Say("sino_01", "line", Language.Pt, []).Should().Be(Fifty + "x");
        logger.Levels.Should().Contain(LogLevel.Warning);
    }

    [Theory]
    [InlineData("a [b] c")]
    [InlineData("a; b")]
    [InlineData("a | b")]
    [InlineData("emoji \uD83D\uDE00")]
    [InlineData("  ")]
    [InlineData("{0")]
    [InlineData("tab\there")]
    public void ATextWithTheMarksOfTheScript_AnEmptyOne_OrACharacterTheClientCannotWrite_IsRefused(string text)
    {
        var load = () => Texts(strict: true).Load(Same("line", text));

        load.Should().Throw<FatalLoadException>();
    }

    [Fact]
    public void ABadKey_IsRefused()
    {
        var load = () => Texts(strict: true).Load(Same("Line", "upper case key"));

        load.Should().Throw<FatalLoadException>();
    }

    [Fact]
    public void ALanguageThatIsMissing_IsRefused_AndTheLineIsLeftOutInProduction()
    {
        var onlyPt = () => Texts(strict: true).Load([("sino_01.json", """{"greet": {"pt": "Olá."}}""")]);
        onlyPt.Should().Throw<FatalLoadException>().WithMessage("*en is missing*");

        var texts = Texts(strict: false);
        texts.Load([("sino_01.json", """{"greet": {"pt": "Olá."}}""")]);
        texts.Say("sino_01", "greet", Language.Pt, []).Should().Be("<sino_01.greet>");
    }

    [Fact]
    public void TheLanguagesMustTakeTheSameArguments()
    {
        var load = () => Texts(strict: true).Load(File(("greet", "Olá, {0}.", "Hello.")));

        load.Should().Throw<FatalLoadException>().WithMessage("*placeholders*");
    }

    [Fact]
    public void AFileWithAnotherName_IsRefused_AndInvalidJsonStopsTheStartEvenInProduction()
    {
        var name = () => Texts(strict: true).Load([("Sino_01.json", "{}")]);
        name.Should().Throw<FatalLoadException>().WithMessage("*<quest id>.json*");

        var json = () => Texts(strict: false).Load([("sino_01.json", "{ not json")]);
        json.Should().Throw<FatalLoadException>().WithMessage("*sino_01.json*");
    }

    [Fact]
    public async Task TheFilesOfTheFolderAreRead_AndAnotherFile_NeedsNoBuildAsync()
    {
        var dir = Directory.CreateTempSubdirectory("pallasite-quest-texts-");
        try
        {
            Directory.CreateDirectory(Path.Combine(dir.FullName, "quests"));
            var path = Path.Combine(dir.FullName, "quests", "sino_01.json");
            await System.IO.File.WriteAllTextAsync(path, """{"greet": {"pt": "Primeira versão.", "en": "First version."}}""", TestContext.Current.CancellationToken);
            using var files = new PhysicalFileProvider(dir.FullName);
            var texts = Texts(strict: true, files: files);
            await texts.LoadAsync(TestContext.Current.CancellationToken);
            texts.Say("sino_01", "greet", Language.En, []).Should().Be("First version.");

            await System.IO.File.WriteAllTextAsync(path, """{"greet": {"pt": "Segunda versão.", "en": "Second version."}}""", TestContext.Current.CancellationToken);
            await texts.LoadAsync(TestContext.Current.CancellationToken);

            texts.Say("sino_01", "greet", Language.En, []).Should().Be("Second version.");
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void TheRealmsFile_ReplacesAndAddsKeyByKey_OverWhatTheServerShips()
    {
        var logger = new Recorder();
        var texts = Texts(strict: true, logger);

        texts.Load(
            realm: File(("greet", "Olá, realm.", "Hello, realm."), ("extra", "Só aqui.", "Only here.")),
            shipped: File(("greet", "Olá.", "Hello."), ("bye", "Adeus.", "Bye.")));

        texts.Say("sino_01", "greet", Language.En, []).Should().Be("Hello, realm.", "the realm's key wins");
        texts.Say("sino_01", "bye", Language.En, []).Should().Be("Bye.", "a shipped key the realm does not change stays, so a new key of a release arrives");
        texts.Say("sino_01", "extra", Language.Pt, []).Should().Be("Só aqui.");
        logger.Levels.Should().Contain(LogLevel.Information);
    }

    [Fact]
    public void ABrokenLineOfTheRealm_IsNamedWithItsOwnFolder()
    {
        var load = () => Texts(strict: true).Load(realm: Same("line", new string('a', 51)), shipped: Same("line", "ok"));

        load.Should().Throw<FatalLoadException>().Which.Message.Should().Contain("quests/sino_01.json").And.NotContain("shipped");
    }

    [Fact]
    public void EveryFileOfTheContentFolder_LoadsInStrictMode()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "content", "quests"))) dir = dir.Parent;
        var folder = Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("content/quests"), "content", "quests");
        var files = Directory.GetFiles(folder, "*.json").Where(f => !f.EndsWith(".quest.json", StringComparison.Ordinal)).Select(f => (Path.GetFileName(f), System.IO.File.ReadAllText(f))).ToArray();

        var load = () => Texts(strict: true).Load([], files);

        files.Should().NotBeEmpty();
        load.Should().NotThrow("a broken line of a shipped quest fails here, not in a realm");
    }

    private sealed class NoNames : IMarkNames
    {
        public string? NameOf(MarkKind kind, string arg) => null;
        public uint IdOf(MarkKind kind, string arg) => 0;
    }

    /// <summary>The page of the quest window gets the same words as the plain line: no "{0}" is left in a page of any shipped quest, in both languages</summary>
    [Theory]
    [InlineData(Language.Pt)]
    [InlineData(Language.En)]
    public void NoPageOfTheWindow_IsSentWithAPlaceholderLeft(Language language)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "content", "quests"))) dir = dir.Parent;
        var folder = Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("content/quests"), "content", "quests");
        var files = Directory.GetFiles(folder, "*.json").Where(f => !f.EndsWith(".quest.json", StringComparison.Ordinal)).ToArray();
        var texts = Texts(strict: false);
        texts.Load([], files.Select(f => (Path.GetFileName(f), System.IO.File.ReadAllText(f))).ToArray());
        var holes = new System.Text.RegularExpressions.Regex(@"\{\d\}");
        var checkedKeys = 0;
        foreach (var f in files)
        {
            var quest = Path.GetFileNameWithoutExtension(f);
            using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(f));
            foreach (var key in doc.RootElement.EnumerateObject().Select(k => k.Name))
            {
                object?[] args = ["x", "x", "x"];
                var body = System.Text.Encoding.UTF8.GetString(QuestWindow.BodyOf(texts, quest, [key], language, new NoNames(), args));
                holes.IsMatch(body).Should().BeFalse($"{quest}.{key} in {language} has a placeholder left when the page is built with the words");
                checkedKeys++;
            }
        }

        checkedKeys.Should().BeGreaterThan(10, "the quests that are not scripts: the arguments of a script are put there by its compiler");
    }

    [Theory]
    [InlineData("Escreve /pvp no chat.", "Open the window.")]
    [InlineData("Abre a janela.", "Type /pvp.")]
    [InlineData("/duelo", "Open the window.")]
    public void ATextThatNamesACommand_IsRefused(string pt, string en)
    {
        var load = () => Texts(strict: true).Load(File(("line", pt, en)));

        load.Should().Throw<FatalLoadException>().WithMessage("*names a command*");
    }

    [Fact]
    public void ASlashInsideAWord_IsNotACommand()
    {
        var load = () => Texts(strict: true).Load(File(("line", "HP/SP e 3/4 do caminho.", "HP/SP and 3/4 of the way.")));

        load.Should().NotThrow();
    }

    [Fact]
    public void ATextWithMarks_IsShownPlainWithTheNames_AndKeepsItsPiecesForTheWindow()
    {
        var texts = Texts(strict: true);
        texts.Load(File(("hunt", "Abate *{0}* {monster:106|Lobos}.", "Slay *{0}* {monster:106|Wolves}.")));

        texts.Say("sino_01", "hunt", Language.Pt, [20]).Should().Be("Abate 20 Lobos.");
        texts.Say("sino_01", "hunt", Language.En, [20]).Should().Be("Slay 20 Wolves.");
        texts.Pieces("sino_01", "hunt", Language.En).Should().NotBeNull();
        texts.Find("sino_01", "hunt").Should().NotBeNull("the key exists for a quest that asks whether it has the text");
    }

    [Theory]
    [InlineData("Abate {monster:abc}.", "Slay {monster:106}.")]
    [InlineData("Abate {monster:106}.", "Slay.")]
    [InlineData("Abate *{monster:106}.", "Slay *{monster:106}.")]
    [InlineData("Escreve /skills.", "Type {key:skills}.")]
    [InlineData("Abate {monster:106} [x].", "Slay {monster:106}.")]
    public void ATextWithMarksThatBreaksARule_StopsTheStart(string pt, string en)
    {
        var load = () => Texts(strict: true).Load(File(("line", pt, en)));
        load.Should().Throw<FatalLoadException>();
    }

    [Fact]
    public void ATextWithMarks_IsMeasuredAsItIsShown_NotAsItIsWritten()
    {
        var texts = Texts(strict: true);
        // written: 47 characters of marks, shown: far fewer; a long line of marks is within the limit of 50 when it shows less
        texts.Load(File(("line", "{monster:106|Lobo} {item:70038|Capa} {key:skills|Magias}", "{monster:106|Wolf} {item:70038|Cape} {key:skills|Skills}")));
        var tooLong = () => Texts(strict: true).Load(File(("line", new string('a', 45) + "{monster:106}", new string('a', 45) + "{monster:106}")));
        tooLong.Should().Throw<FatalLoadException>("a monster counts as the longest name of its kind");
    }
}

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

/// <summary>QM-10: the texts of the quests come from files, one per quest and language, with the limits of the writing guide</summary>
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
            Options.Create(new GameOptions { Quests = new QuestOptions { StrictTexts = strict } }));

    private static (string, string)[] Files(string pt, string en) =>
        [("sino_01.pt.json", pt), ("sino_01.en.json", en)];

    [Fact]
    public void ATextIsShownInTheLanguageOfThePlayer_WithItsArguments()
    {
        var texts = Texts(strict: true);
        texts.Load(Files("""{"greet": "Bom dia, {0}.", "intro.title": "Recém-Chegado"}""", """{"greet": "Good morning, {0}.", "intro.title": "Newcomer"}"""));

        texts.Say("sino_01", "greet", Language.Pt, ["Ana"]).Should().Be("Bom dia, Ana.");
        texts.Say("sino_01", "greet", Language.En, ["Ana"]).Should().Be("Good morning, Ana.");
        texts.Say("sino_01", "intro.title", Language.Pt, []).Should().Be("Recém-Chegado");
    }

    [Fact]
    public void AKeyTheFilesDoNotHave_ShowsAsAMark_AndNeverThrows()
    {
        var texts = Texts(strict: true);
        texts.Load(Files("{}", "{}"));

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
        var json = $$"""{"{{key}}": "{{new string('a', length)}}"}""";

        var strict = () => Texts(strict: true).Load(Files(json, json));

        if (fits) strict.Should().NotThrow();
        else strict.Should().Throw<FatalLoadException>().WithMessage($"*{key}*at most*");
    }

    [Fact]
    public void AnArgumentCountsAsThreeCharacters()
    {
        var line = new string('a', 47) + "{0}"; // 50
        var json = $$"""{"line": "{{line}}"}""";

        Texts(strict: true).Load(Files(json, json));
        var tooLong = $$"""{"line": "{{line}}a"}""";
        var again = () => Texts(strict: true).Load(Files(tooLong, tooLong));
        again.Should().Throw<FatalLoadException>();
    }

    [Fact]
    public void InProduction_ABrokenText_IsLoggedAndStillUsed()
    {
        var logger = new Recorder();
        var texts = Texts(strict: false, logger);
        var json = $$"""{"line": "{{Fifty}}x"}""";

        texts.Load(Files(json, json));

        texts.Say("sino_01", "line", Language.Pt, []).Should().Be(Fifty + "x");
        logger.Levels.Should().Contain(LogLevel.Warning);
    }

    [Theory]
    [InlineData("""{"line": "a [b] c"}""")]
    [InlineData("""{"line": "a; b"}""")]
    [InlineData("""{"line": "a | b"}""")]
    [InlineData("""{"line": "emoji \uD83D\uDE00"}""")]
    [InlineData("""{"Line": "upper case key"}""")]
    [InlineData("""{"line": "  "}""")]
    [InlineData("""{"line": "{0"}""")]
    public void ATextWithTheMarksOfTheScript_AnEmptyOne_OrABadKey_IsRefused(string json)
    {
        var load = () => Texts(strict: true).Load(Files(json, json));

        load.Should().Throw<FatalLoadException>();
    }

    [Fact]
    public void AKeyInOneLanguageOnly_IsRefused_AndGoesOutInTheOtherInProduction()
    {
        var onlyPt = () => Texts(strict: true).Load(Files("""{"greet": "Olá."}""", "{}"));
        onlyPt.Should().Throw<FatalLoadException>().WithMessage("*both languages*");

        var texts = Texts(strict: false);
        texts.Load(Files("""{"greet": "Olá."}""", "{}"));
        texts.Say("sino_01", "greet", Language.En, []).Should().Be("Olá.");
    }

    [Fact]
    public void TheLanguagesMustTakeTheSameArguments()
    {
        var load = () => Texts(strict: true).Load(Files("""{"greet": "Olá, {0}."}""", """{"greet": "Hello."}"""));

        load.Should().Throw<FatalLoadException>().WithMessage("*placeholders*");
    }

    [Fact]
    public void AFileWithAnotherName_IsRefused_AndInvalidJsonStopsTheStartEvenInProduction()
    {
        var name = () => Texts(strict: true).Load([("sino_01.json", "{}")]);
        name.Should().Throw<FatalLoadException>().WithMessage("*pt.json*");

        var json = () => Texts(strict: false).Load(Files("{ not json", "{}"));
        json.Should().Throw<FatalLoadException>().WithMessage("*sino_01.pt.json*");
    }

    [Fact]
    public async Task TheFilesOfTheFolderAreRead_AndAnotherFile_NeedsNoBuildAsync()
    {
        var dir = Directory.CreateTempSubdirectory("pallasite-quest-texts-");
        try
        {
            Directory.CreateDirectory(Path.Combine(dir.FullName, "quests"));
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "quests", "sino_01.pt.json"), """{"greet": "Primeira versão."}""", TestContext.Current.CancellationToken);
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "quests", "sino_01.en.json"), """{"greet": "First version."}""", TestContext.Current.CancellationToken);
            using var files = new PhysicalFileProvider(dir.FullName);
            var texts = Texts(strict: true, files: files);
            await texts.LoadAsync(TestContext.Current.CancellationToken);
            texts.Say("sino_01", "greet", Language.En, []).Should().Be("First version.");

            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "quests", "sino_01.en.json"), """{"greet": "Second version."}""", TestContext.Current.CancellationToken);
            await texts.LoadAsync(TestContext.Current.CancellationToken);

            texts.Say("sino_01", "greet", Language.En, []).Should().Be("Second version.");
        }
        finally
        {
            dir.Delete(true);
        }
    }
}

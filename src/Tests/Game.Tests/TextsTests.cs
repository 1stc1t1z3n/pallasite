using System.Reflection;
using System.Text.RegularExpressions;
using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Commands;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>The texts players read, in pt and en: every one complete, each player in its own language</summary>
public class TextsTests
{
    /// <summary>Every <see cref="Text"/> field of <paramref name="type"/> and of the classes nested in it</summary>
    private static IEnumerable<Text> All(Type type) =>
        type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(Text)).Select(f => (Text)f.GetValue(null)!)
            .Concat(type.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).SelectMany(All));

    /// <summary>The server's texts: <see cref="Texts"/>, and the command manager's, a library below it</summary>
    private static IEnumerable<Text> Core() => All(typeof(Texts)).Concat(All(typeof(CommandTexts)));

    [Fact]
    public void EveryCoreText_HasBothLanguages_WithTheSamePlaceholders()
    {
        var texts = Core().ToList();
        texts.Where(t => t.Problem is not null || string.IsNullOrWhiteSpace(t.Template(Language.Pt)) ||
                         string.IsNullOrWhiteSpace(t.Template(Language.En)))
            .Select(t => $"{t.Id}: {t.Problem ?? "empty"}").Should().BeEmpty();
        texts.Should().HaveCountGreaterThan(100);
    }

    [Fact]
    public void NoPortugueseText_SaysMasmorra()
    {
        Core().Concat(Features()).Where(t => t.Template(Language.Pt).Contains("masmorra", StringComparison.OrdinalIgnoreCase))
            .Select(t => t.Id).Should().BeEmpty("the players say dungeon");
    }

    /// <summary>A command typed, "/" and a letter: players never type commands, the interface sends them</summary>
    private static readonly Regex TypedCommand = new(@"(^|[\s(«""])/[A-Za-z]", RegexOptions.Compiled);

    /// <summary>The lines only the game masters get, or a player who typed a command wrongly: they may name the command</summary>
    private static bool MayNameACommand(Text t) =>
        t.Id.Contains("usage", StringComparison.Ordinal) || t.Id.StartsWith("gm.", StringComparison.Ordinal) ||
        t.Id.StartsWith("market.review", StringComparison.Ordinal);

    /// <summary>The texts of the features (the arena, the daily event): the plugins' own classes, found by their names</summary>
    private static IEnumerable<Text> Features() =>
        new[] { typeof(Pallasite.Features.Arena.ArenaFeature).Assembly, typeof(Pallasite.Features.DailyEvent.DailyEventFeature).Assembly }
            .SelectMany(a => a.GetTypes()).Where(t => t.Name.EndsWith("Texts", StringComparison.Ordinal)).SelectMany(All);

    [Fact]
    public void NoTextOfAFeature_NamesACommand_InEitherLanguage()
    {
        var texts = Features().ToList();
        texts.Should().NotBeEmpty();
        texts.Where(t => !MayNameACommand(t))
            .Where(t => TypedCommand.IsMatch(t.Template(Language.Pt)) || TypedCommand.IsMatch(t.Template(Language.En)))
            .Select(t => t.Id).Should().BeEmpty("the client's buttons send the commands; the usage lines are the exception");
    }

    [Fact]
    public void NoTextForPlayers_NamesACommand_InEitherLanguage()
    {
        Core().Where(t => !MayNameACommand(t))
            .Where(t => TypedCommand.IsMatch(t.Template(Language.Pt)) || TypedCommand.IsMatch(t.Template(Language.En)))
            .Select(t => t.Id).Should().BeEmpty("the client's buttons send the commands; the usage lines and the game masters' are the exceptions");
    }

    /// <summary>A chat line, or a page or choice of a quest written in code, given as a string literal</summary>
    private static readonly Regex LiteralChat =
        new(@"\.(SendChat(Info|Message)?|SendText)\(\s*\$?@?""", RegexOptions.Compiled);

    private static readonly Regex LiteralQuestPage =
        new(@"(?<![\w.])(Text\(|ChoiceAsync\(\s*\w+\s*,)\s*\$?@?""", RegexOptions.Compiled);

    /// <summary>The literals that stay, and why: none of them is in a language</summary>
    private static readonly (string File, string Snippet, string Why)[] Exceptions =
    [
        ("CommandManager.cs", "$\"- /{handler.Key}\"", "a command's name in /help's list"),
        ("GotoCommand.cs", "$\"- {map.Name}\"", "a map's name in /goto's list"),
        ("StateCommand.cs", "", "the original's /state dump, in its codes (LEV, HP, ATT, RESISTANCES...)"),
    ];

    /// <summary>
    /// Every message a player reads comes from a <see cref="Text"/>: a chat line sent as a literal (or interpolated)
    /// string, or a quest page written in code, is a text left out of Texts
    /// </summary>
    [Fact]
    public void NoChatLine_IsWrittenOutsideTheTexts()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Pallasite.slnx"))) root = Path.GetDirectoryName(root)!;
        var obj = $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}";
        var quest = $"{Path.DirectorySeparatorChar}Quest{Path.DirectorySeparatorChar}";
        var found = new List<string>();
        foreach (var dir in new[] { "Libraries", "CorePluginAPI", "Core", "Features" })
        {
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, dir), "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(obj, StringComparison.Ordinal)) continue;
                var name = Path.GetFileName(file);
                var source = File.ReadAllText(file);
                var matches = LiteralChat.Matches(source).AsEnumerable();
                if (file.Contains(quest, StringComparison.Ordinal))
                    matches = matches.Concat(LiteralQuestPage.Matches(source));
                foreach (var match in matches)
                {
                    var end = source.IndexOf('\n', match.Index);
                    var line = source[match.Index..(end < 0 ? source.Length : end)].Trim();
                    if (Exceptions.Any(e => e.File == name && line.Contains(e.Snippet, StringComparison.Ordinal)))
                        continue;
                    found.Add($"{name}:{source.AsSpan(0, match.Index).Count('\n') + 1}: {line}");
                }
            }
        }

        string.Join(Environment.NewLine, found).Should().BeEmpty();
    }

    [Fact]
    public void TheKeys_AreUnique()
    {
        var ids = Core().Select(t => t.Id).ToList();
        ids.Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData("{0} de {1}", "{0} of {2}", "the languages take different placeholders")]
    [InlineData("{0}", "", "a translation is missing")]
    [InlineData("{0", "{0}", "the Pt template does not parse")]
    public void AWrongText_IsAProblem_NeverAnException(string pt, string en, string problem)
    {
        var text = new Text("test.wrong", pt, en);
        text.Problem.Should().Be(problem);
        var format = () => (text.Format(Language.En, 1), text.Format(Language.Pt, 1, 2, 3), text.Format(Language.En));
        format.Should().NotThrow();
    }

    [Fact]
    public void AMissingTranslation_GoesOutInPortuguese()
    {
        var text = new Text("test.missing", "Olá {0}", "");
        text.Format(Language.En, "Ana").Should().Be("Olá Ana");
    }

    [Fact]
    public void FewerArgumentsThanTheTemplateTakes_SendsTheTemplate()
    {
        var text = new Text("test.args", "{0} e {1}", "{0} and {1}");
        text.Format(Language.En, "a").Should().Be("{0} and {1}");
        text.Format(Language.En, "a", "b").Should().Be("a and b");
    }

    [Fact]
    public void AnArrayOfArguments_IsTheArguments_NeverOneArgument()
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        world.Connections[0].Locale = "en";
        world.Connections[0].Packets = [];
        var text = new Text("test.array", "Leave in {0} seconds, {1}.", "Leave in {0} seconds, {1}.");
        object[] args = [5, "now"];

        text.Format(Language.En, args).Should().Be("Leave in 5 seconds, now.");
        text.Line(args).En.Should().Be("Leave in 5 seconds, now.");
        world.Players[0].SendText(text, args); // what a "params object[]" helper does when it passes its arguments on
        world.Connections[0].Packets!.OfType<ChatOutcoming>().Select(m => m.Message).Should().Equal("Leave in 5 seconds, now.");
    }

    [Fact]
    public void EveryCoreText_TakesItsArgumentsAsAnArray_ThatReadsAsThemOneByOne()
    {
        var wrong = new List<string>();
        foreach (var text in Core())
        {
            foreach (var language in new[] { Language.Pt, Language.En })
            {
                var template = text.Template(language);
                var count = Regex.Matches(template.Replace("{{", "", StringComparison.Ordinal), @"\{(\d+)")
                    .Select(m => int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) + 1).DefaultIfEmpty(0).Max();
                if (count is < 1 or > 3) continue;
                object[] args = [.. Enumerable.Range(1, count).Select(i => (object)(i * 11))];
                string one, many;
                try
                {
                    one = count switch
                    {
                        1 => text.Format(language, args[0]),
                        2 => text.Format(language, args[0], args[1]),
                        _ => text.Format(language, args[0], args[1], args[2]),
                    };
                    many = text.Format(language, args);
                }
                catch (FormatException)
                {
                    continue; // a text that wants a string or a date for these numbers: not what is measured here
                }

                if (many != one) wrong.Add($"{text.Id} ({language})");
            }
        }

        wrong.Should().BeEmpty();
    }

    [Fact]
    public void Numbers_AreFormattedTheSameInEveryLanguage()
    {
        var text = new Text("test.number", "{0:N0} yang, {1}", "{0:N0} yang, {1}");
        text.Format(Language.Pt, 1234567, 1.5).Should().Be("1,234,567 yang, 1.5");
        new Text("test.braces", "{{literal}}", "{{literal}}").Format(Language.En).Should().Be("{literal}");
    }

    [Fact]
    public void TwoPlayers_InDifferentLanguages_ReadTheSameEvent_EachInItsOwn()
    {
        using var world = new TickWorld(mobs: 0, players: 2);
        world.Connections[0].Locale = "pt";
        world.Connections[1].Locale = "en";
        foreach (var c in world.Connections) c.Packets = [];
        var text = new Text("test.event", "O {0} chegou.", "{0} has arrived.");

        var line = text.Line("Rei"); // formatted once per language, for any number of players
        foreach (var player in world.Players) player.SendText(line);
        world.Players[0].SendText(text, "Rei");
        world.Players[1].SendText(text, "Rei");

        static IEnumerable<string> Lines(FakeConnection c) => c.Packets!.OfType<ChatOutcoming>().Select(m => m.Message);
        Lines(world.Connections[0]).Should().Equal("O Rei chegou.", "O Rei chegou.");
        Lines(world.Connections[1]).Should().Equal("Rei has arrived.", "Rei has arrived.");
    }

    [Theory]
    [InlineData("EN", "en", "Language: English.")]
    [InlineData("pt", "pt", "Idioma: português.")]
    public async Task TheLanguageCommand_ChangesTheConnection_AndKeepsItWithTheAccountAsync(string argument,
        string locale, string reply)
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        var connection = world.Connections[0];
        connection.AccountId = Guid.NewGuid();
        connection.Locale = locale == "en" ? "pt" : "en";
        connection.Packets = [];
        var writer = Substitute.For<IAccountLanguageWriter>();

        await new LanguageCommand(writer, TimeProvider.System, Substitute.For<ILogger<LanguageCommand>>()).ExecuteAsync(
            new CommandContext<LanguageCommandOptions>(world.Players[0], new LanguageCommandOptions { Language = argument }));

        connection.Locale.Should().Be(locale);
        connection.Packets.OfType<ChatOutcoming>().Select(m => m.Message).Should().Equal(reply);
        await writer.Received(1).SaveAsync(connection.AccountId.Value, Languages.Parse(locale)!.Value,
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("de")]
    public async Task AnotherLanguage_GetsTheUsage_AndChangesNothingAsync(string? argument)
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        var connection = world.Connections[0];
        connection.AccountId = Guid.NewGuid();
        connection.Locale = "en";
        connection.Packets = [];
        var writer = Substitute.For<IAccountLanguageWriter>();

        await new LanguageCommand(writer, TimeProvider.System, Substitute.For<ILogger<LanguageCommand>>()).ExecuteAsync(
            new CommandContext<LanguageCommandOptions>(world.Players[0], new LanguageCommandOptions { Language = argument }));

        connection.Locale.Should().Be("en");
        connection.Packets.OfType<ChatOutcoming>().Select(m => m.Message).Should().Equal("Usage: /language pt|en");
        await writer.DidNotReceiveWithAnyArgs().SaveAsync(default, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task WhenTheAuthServerDoesNotKeepIt_ThePlayerIsTold_AndTheLanguageStaysForTheSessionAsync()
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        var connection = world.Connections[0];
        connection.AccountId = Guid.NewGuid();
        connection.Locale = "pt";
        connection.Packets = [];
        var writer = Substitute.For<IAccountLanguageWriter>();
        writer.SaveAsync(default, default, CancellationToken.None).ReturnsForAnyArgs(Task.FromException(new HttpRequestException("down")));

        await new LanguageCommand(writer, TimeProvider.System, Substitute.For<ILogger<LanguageCommand>>()).ExecuteAsync(
            new CommandContext<LanguageCommandOptions>(world.Players[0], new LanguageCommandOptions { Language = "en" }));

        connection.Locale.Should().Be("en");
        connection.Packets.OfType<ChatOutcoming>().Select(m => m.Message).Should()
            .Equal("Language: English.", Texts.Commands.LanguageNotSaved.Format(Language.En));
    }
    private static Task RunAsync(LanguageCommand command, IPlayerEntity player, string language) =>
        command.ExecuteAsync(new CommandContext<LanguageCommandOptions>(player, new LanguageCommandOptions { Language = language }));

    [Fact]
    public async Task TheSameLanguage_IsNotSavedAgainAsync()
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        world.Connections[0].AccountId = Guid.NewGuid();
        world.Connections[0].Locale = "pt";
        var writer = Substitute.For<IAccountLanguageWriter>();
        var command = new LanguageCommand(writer, new FakeTimeProvider(), Substitute.For<ILogger<LanguageCommand>>());

        await RunAsync(command, world.Players[0], "pt");

        await writer.DidNotReceiveWithAnyArgs().SaveAsync(default, default, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task ChangesInsideTheWait_ChangeTheConnectionAtOnce_AndTheLastIsSavedWhenItEndsAsync()
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        var connection = world.Connections[0];
        connection.AccountId = Guid.NewGuid();
        connection.Locale = "pt";
        var writer = Substitute.For<IAccountLanguageWriter>();
        var clock = new FakeTimeProvider();
        var command = new LanguageCommand(writer, clock, Substitute.For<ILogger<LanguageCommand>>());

        await RunAsync(command, world.Players[0], "en"); // saved at once
        var waiting = RunAsync(command, world.Players[0], "pt");
        connection.Locale.Should().Be("pt");
        waiting.IsCompleted.Should().BeFalse("the second save waits for the interval");
        await RunAsync(command, world.Players[0], "en"); // inside the wait: only the connection
        await RunAsync(command, world.Players[0], "pt");
        connection.Locale.Should().Be("pt");
        await writer.Received(1).SaveAsync(connection.AccountId!.Value, Arg.Any<Language>(), Arg.Any<CancellationToken>());

        clock.Advance(LanguageCommand.SaveInterval);
        await waiting;

        Received.InOrder(() =>
        {
            _ = writer.SaveAsync(connection.AccountId!.Value, Language.En, Arg.Any<CancellationToken>());
            _ = writer.SaveAsync(connection.AccountId!.Value, Language.Pt, Arg.Any<CancellationToken>());
        });
        await writer.Received(2).SaveAsync(connection.AccountId!.Value, Arg.Any<Language>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BackToTheSavedLanguageInsideTheWait_SavesNothingMoreAsync()
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        var connection = world.Connections[0];
        connection.AccountId = Guid.NewGuid();
        connection.Locale = "pt";
        var writer = Substitute.For<IAccountLanguageWriter>();
        var clock = new FakeTimeProvider();
        var command = new LanguageCommand(writer, clock, Substitute.For<ILogger<LanguageCommand>>());

        await RunAsync(command, world.Players[0], "en");
        var waiting = RunAsync(command, world.Players[0], "pt");
        await RunAsync(command, world.Players[0], "en");
        clock.Advance(LanguageCommand.SaveInterval);
        await waiting;

        await writer.Received(1).SaveAsync(connection.AccountId!.Value, Language.En, Arg.Any<CancellationToken>());
        await writer.Received(1).SaveAsync(connection.AccountId!.Value, Arg.Any<Language>(), Arg.Any<CancellationToken>());
    }
}

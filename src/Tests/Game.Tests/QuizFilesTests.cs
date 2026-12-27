using AwesomeAssertions;
using Pallasite.Game.Marriages;
using Pallasite.Game.Quiz;
using Xunit;

namespace Game.Tests;

public class QuizFilesTests
{
    private static MapArea Area(int x, int y, int width = 10, int height = 10) => new() { X = x, Y = y, Width = width, Height = height };

    private static QuizOptions Ground(MapArea? x = null, MapArea? stands = null)
    {
        var options = new QuizOptions { Enabled = true, Map = "quiz", Entry = new MapSpot { X = 1, Y = 1 }, AreaO = Area(10, 10), AreaX = x ?? Area(30, 10) };
        options.Stands.Add(stands ?? Area(0, 0, 50, 10)); // touching O and X is not overlapping them
        return options;
    }

    [Fact]
    public void TheGroundIsAskedForOnlyWhenTheQuizIsOn()
    {
        new QuizOptions().IsValid.Should().BeTrue();
        new QuizOptions { Enabled = true }.IsValid.Should().BeFalse();
        Ground().IsValid.Should().BeTrue();
    }

    [Fact]
    public void AreasThatOverlapOrAreEmpty_AreRefused()
    {
        Ground(x: Area(19, 10)).IsValid.Should().BeFalse("O and X share a meter");
        Ground(x: Area(20, 10)).IsValid.Should().BeTrue("side by side");
        Ground(stands: Area(5, 5)).IsValid.Should().BeFalse("the stands go into O");
        Ground(x: Area(30, 10, width: 0)).IsValid.Should().BeFalse();
        var none = Ground();
        none.Stands.Clear();
        none.IsValid.Should().BeFalse();
    }

    [Fact]
    public void AnEntryInOOrInX_IsRefused_OnTheStripBetweenThemItIsFine()
    {
        var options = Ground();
        (options.Entry.X, options.Entry.Y) = (10, 10);
        options.IsValid.Should().BeFalse("in O");
        (options.Entry.X, options.Entry.Y) = (35, 15);
        options.IsValid.Should().BeFalse("in X");
        (options.Entry.X, options.Entry.Y) = (25, 15);
        options.IsValid.Should().BeTrue("between them");
        (options.Entry.X, options.Entry.Y) = (20, 10);
        options.IsValid.Should().BeTrue("the far edge of O is out of it");
    }

    [Theory]
    [InlineData(1000, 1000, true)] // the near corner
    [InlineData(1999, 1999, true)] // the last unit
    [InlineData(2000, 1500, false)] // the far edge
    [InlineData(1500, 2000, false)]
    [InlineData(999, 1500, false)]
    public void AnAreaHoldsItsNearEdgesAndNotItsFarOnes(int x, int y, bool inside) => Area(10, 10).Holds(x, y).Should().Be(inside);

    [Fact]
    public void TheShippedExample_HasTenQuestions_WithBothAnswers()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "content", "quiz.example.json"))) folder = folder.Parent;

        QuizFile.TryParse(File.ReadAllText(Path.Combine(folder!.FullName, "content", "quiz.example.json")), out var file, out var error).Should().BeTrue(error);

        file.Questions.Should().HaveCount(10);
        file.Questions.Select(q => q.Yes).Distinct().Should().HaveCount(2);
    }

    [Theory]
    [InlineData("""{ "questions": [] }""")]
    [InlineData("""{ "questions": [ { "pt": "a", "en": "b" } ] }""")] // no answer
    [InlineData("""{ "questions": [ { "pt": "a", "yes": true } ] }""")]
    [InlineData("""{ "questions": [ { "pt": "a\nb", "en": "b", "yes": true } ] }""")]
    [InlineData("""{ "questions": [ { "pt": "a", "en": "b", "yes": true, "points": 3 } ] }""")]
    [InlineData("""{ "questions": [ null ] }""")]
    [InlineData("""{ "questions": [ { "pt": "\u4e00", "en": "b", "yes": true } ] }""")] // a sign the client cannot write
    [InlineData("not json")]
    public void AWrongFile_SaysWhy(string text)
    {
        QuizFile.TryParse(text, out _, out var error).Should().BeFalse();
        error.Should().NotBeEmpty();
    }

    [Fact]
    public void ALineLongerThanTheNoticeTakes_IsRefused() =>
        QuizFile.TryParse($$"""{ "questions": [ { "pt": "{{new string('a', 201)}}", "en": "b", "yes": true } ] }""", out _, out _).Should().BeFalse();
}

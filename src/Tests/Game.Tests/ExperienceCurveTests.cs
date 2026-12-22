using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.Game;
using Pallasite.Game.PlayerUtils;
using Xunit;

namespace Game.Tests;

/// <summary>The launch curve, src/Libraries/Game.Server/Data/exp.csv (BAL-10), through the server's own loader</summary>
public class ExperienceCurveTests
{
    private static async Task<(ExperienceManager Manager, ListLogger Log)> LoadAsync(IFileProvider files)
    {
        var log = new ListLogger();
        var experience = new ExperienceManager(log, files);
        await experience.LoadAsync(TestContext.Current.CancellationToken);
        return (experience, log);
    }

    [Fact]
    public async Task WithoutAFileInTheDataFolder_TheBuiltInCurveHas99LevelsThatOnlyGrow_AndTheLogSaysSo()
    {
        var (experience, log) = await LoadAsync(new NullFileProvider());

        experience.MaxLevel.Should().Be(99);
        var needed = Enumerable.Range(1, 99).Select(level => experience.GetNeededExperience((byte)level)).ToList();
        needed[0].Should().Be(300);
        needed.Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        needed[^1].Should().BeLessThan(int.MaxValue);
        log.Lines.Should().ContainSingle(l => l.Contains("built into the server", StringComparison.Ordinal) && l.Contains("99 levels", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AFileInTheDataFolder_ReplacesTheBuiltInCurve_AndTheLogSaysSo()
    {
        var dir = Directory.CreateTempSubdirectory("exp");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "exp.csv"), "100\n200\n300\n", TestContext.Current.CancellationToken);
            using var files = new PhysicalFileProvider(dir.FullName);

            var (experience, log) = await LoadAsync(files);

            experience.MaxLevel.Should().Be(3);
            experience.GetNeededExperience(2).Should().Be(200);
            log.Lines.Should().ContainSingle(l => l.Contains("data folder", StringComparison.Ordinal) && l.Contains("3 levels", StringComparison.Ordinal));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Theory]
    [InlineData("100\n20x\n300\n", "line 2")]
    [InlineData("100\n\n300\n", "line 2")]
    [InlineData("", "no lines")]
    public async Task AWrongFileInTheDataFolder_StopsTheStart_AndSaysWhichLine(string content, string expected)
    {
        var dir = Directory.CreateTempSubdirectory("exp");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "exp.csv"), content, TestContext.Current.CancellationToken);
            using var files = new PhysicalFileProvider(dir.FullName);

            var load = () => LoadAsync(files);

            (await load.Should().ThrowAsync<FatalLoadException>()).Which.Message.Should().Contain(expected);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void TheFatalLoadError_IsFoundInsideTheExceptionsTheHostThrows()
    {
        var fatal = new FatalLoadException("wrong on line 2");
        var wrapped = new AggregateException(new InvalidOperationException("x", new AggregateException(fatal)));

        FatalLoadException.Find(wrapped).Should().BeSameAs(fatal);
        FatalLoadException.Find(new InvalidOperationException("other")).Should().BeNull();
    }

    private sealed class ListLogger : ILogger<ExperienceManager>
    {
        public List<string> Lines { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Lines.Add(formatter(state, exception));
    }
}

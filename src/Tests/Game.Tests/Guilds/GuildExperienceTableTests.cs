using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.Game.PlayerUtils;
using Xunit;

namespace Game.Tests;

/// <summary><c>exp_guild.csv</c>: the experience is read, the second column of older files only warns when it differs</summary>
public sealed class GuildExperienceTableTests
{
    [Theory]
    [InlineData("100\n200\n", null)]
    [InlineData("100;32\n200;34\n300;\n", null)]
    [InlineData("100;32\n200;32\n300;40\n", "2 lines differ from the limit by level, the first is line 2")]
    [InlineData("100;many\n", "1 lines differ from the limit by level, the first is line 1")]
    public async Task TheSecondColumn_WarnsOnlyWhenItDiffers(string content, string? warning)
    {
        var dir = Directory.CreateTempSubdirectory("guildexp");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dir.FullName, "exp_guild.csv"), content, TestContext.Current.CancellationToken);
            using var files = new PhysicalFileProvider(dir.FullName);
            var log = new ListLogger();
            var table = new GuildExperienceManager(log, files);

            await table.LoadAsync(TestContext.Current.CancellationToken);

            table.MaxLevel.Should().Be((byte)content.Count(c => c == '\n'));
            if (warning is null) log.Warnings.Should().BeEmpty();
            else log.Warnings.Should().ContainSingle().Which.Should().Contain("no longer read").And.Contain(warning);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    private sealed class ListLogger : ILogger<GuildExperienceManager>
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning) Warnings.Add(formatter(state, exception));
        }
    }
}

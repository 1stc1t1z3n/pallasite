using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.Extensions;
using Serilog;
using Xunit;

namespace Core.Tests;

/// <summary>The log files go on past the size of one, are deleted by age, and have the last line when the host stops.</summary>
public sealed class LogFilesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("logs-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string[] Files => [.. Directory.GetFiles(_folder).Where(f => !f.EndsWith(".lock", StringComparison.Ordinal)).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)];

    private Serilog.Core.Logger Open(LogFileOptions? options = null) => LogFiles.AddTo(new LoggerConfiguration(), _folder, options ?? new(), "{Message:lj}{NewLine}").CreateLogger();

    /// <summary>What there was before: one file with a limit. It is here to show the fault, not to be used.</summary>
    [Fact]
    public void ASingleFileWithALimit_LosesWhatComesAfterIt()
    {
        var path = Path.Combine(_folder, "api.log");
        using (var log = new LoggerConfiguration().WriteTo.File(path, fileSizeLimitBytes: 1024 * 1024, buffered: true).CreateLogger())
            for (var i = 0; i < 3000; i++) log.Information("{Line} {Text}", i, new string('x', 1000));
        File.ReadLines(path).Count().Should().BeLessThan(1100);
    }

    [Fact]
    public void PastTheSizeOfAFile_TheLogGoesOnInAnother_AndNoLineIsLost()
    {
        using (var log = Open(new LogFileOptions { MaxFileMegabytes = 1 }))
            for (var i = 0; i < 3000; i++) log.Information("line {Line} {Text}", i, new string('x', 1000));
        Files.Length.Should().BeInRange(3, 4);
        var lines = Files.SelectMany(f => File.ReadLines(Path.Combine(_folder, f))).Where(l => l.Contains("line ", StringComparison.Ordinal)).ToList();
        lines.Should().HaveCount(3000);
        lines[^1].Should().Contain("line 2999 ");
    }

    [Fact]
    public void FilesOlderThanTheDaysTheyAreKept_AreDeleted_AndNothingElseIs()
    {
        string Day(int ago) => $"api-{DateTime.Now.AddDays(-ago):yyyyMMdd}";
        foreach (var name in new[] { Day(29) + ".log", Day(32) + ".log", Day(40) + "_001.log", "notes.txt", "api.log", Day(40).Replace("api", "api3", StringComparison.Ordinal) + ".log", "api-notes.log" }) File.WriteAllText(Path.Combine(_folder, name), "x");
        File.SetLastWriteTimeUtc(Path.Combine(_folder, "api.log"), DateTime.UtcNow.AddDays(-31)); // of a version that had only one file
        using (var log = Open()) log.Information("now");
        Files.Should().BeEquivalentTo(Day(29) + ".log", Day(0) + ".log", "notes.txt", "api-notes.log"); // also the ones of a third server that no longer runs
    }

    /// <summary>
    /// The auth and the game of one machine in the same folder. In one file they would write over each other, and only Windows stops the second from opening
    /// it: each has its own, with the same name after a restart.
    /// </summary>
    [Fact]
    public void ServersInTheSameFolder_NeverShareAFile()
    {
        for (var start = 0; start < 2; start++)
        {
            using var one = Open();
            using var other = Open();
            using var third = Open();
            for (var i = 0; i < 500; i++)
            {
                one.Information("from one {Line}", i);
                other.Information("from other {Line}", i);
                third.Information("from third {Line}", i);
            }
        }

        string[] Lines(string name) => File.ReadAllLines(Path.Combine(_folder, $"{name}-{DateTime.Now:yyyyMMdd}.log"));
        Files.Should().HaveCount(3);
        Lines("api").Should().HaveCount(1000).And.OnlyContain(l => l.StartsWith("from one "));
        Lines("api2").Should().HaveCount(1000).And.OnlyContain(l => l.StartsWith("from other "));
        Lines("api3").Should().HaveCount(1000).And.OnlyContain(l => l.StartsWith("from third "));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    public async Task WithoutDays_NoFileIsWrittenAsync(string days)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection([KeyValuePair.Create("LogFiles:Folder", (string?)_folder), KeyValuePair.Create("LogFiles:KeepDays", (string?)days)]).Build();
        await using (var services = new ServiceCollection().AddCoreServices(configuration).BuildServiceProvider())
            services.GetRequiredService<ILogger<LogFilesTests>>().LogError("only on the console");
        Directory.GetFileSystemEntries(_folder).Should().BeEmpty();
    }

    [Fact]
    public void AFlood_DeletesTheOldestFiles_AndDoesNotFillTheDisk()
    {
        using (var log = Open(new LogFileOptions { MaxFileMegabytes = 1, MaxFiles = 2 }))
            for (var i = 0; i < 6000; i++) log.Information("line {Line} {Text}", i, new string('x', 1000));
        Files.Should().HaveCount(2);
        File.ReadLines(Path.Combine(_folder, Files[^1])).Last(l => l.Length > 0).Should().Contain("line 5999 ");
    }

    /// <summary>What the servers register: the last lines are in memory, and stopping writes them.</summary>
    [Fact]
    public async Task WhenTheHostStops_TheLastLineIsInTheFileAsync()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection([KeyValuePair.Create("LogFiles:Folder", (string?)_folder)]).Build();
        await using (var services = new ServiceCollection().AddCoreServices(configuration).BuildServiceProvider())
            services.GetRequiredService<ILogger<LogFilesTests>>().LogError("the reason it stopped");
        (await File.ReadAllTextAsync(Path.Combine(_folder, Files.Should().ContainSingle().Subject), TestContext.Current.CancellationToken)).Should().Contain("the reason it stopped")
            .And.Contain("kept for 30 days"); // and at the start it says for how long
    }
}

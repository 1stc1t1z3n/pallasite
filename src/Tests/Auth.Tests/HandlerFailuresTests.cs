using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using Pallasite.Management;
using Xunit;

namespace Auth.Tests;

public sealed class HandlerFailuresTests
{
    /// <summary>A database that is down fails every request: one line in ten seconds, and it says how many it stands for</summary>
    [Fact]
    public void OneLineInTenSeconds_WithTheCountOfTheOthers()
    {
        var clock = new Clock();
        var log = new Lines();
        var failures = new HandlerFailures(log, clock);
        void Fail() => failures.Log("GET", "/management/v1/x", new Microsoft.Data.Sqlite.SqliteException("unable to open db.secret.test", 14));

        Fail();
        Fail();
        clock.Now += HandlerFailures.Every - TimeSpan.FromSeconds(1);
        Fail();
        log.All.Should().ContainSingle().Which.Should().Contain("SqliteException (code 14)").And.Contain("0 more").And.NotContain("secret.test");

        clock.Now += TimeSpan.FromSeconds(1);
        Fail();
        log.All.Should().HaveCount(2).And.Contain(x => x.Contains("2 more", StringComparison.Ordinal));
    }

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Now { get; set; }
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Now.Ticks;
    }

    private sealed class Lines : ILogger
    {
        public List<string> All { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            All.Add($"{formatter(state, exception)} {exception}");
    }
}

using System.Collections.Immutable;
using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using Pallasite.API.Core.Models;
using Pallasite.Game;
using Xunit;

namespace Game.Tests;

/// <summary>One warning at the start when no monster gives yang at all (the data the server is tried with has 0 for every monster)</summary>
public class MonsterYangWarningTests
{
    private sealed class Lines : ILogger
    {
        public List<(LogLevel Level, string Text)> All { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => All.Add((logLevel, formatter(state, exception)));
    }

    private static MonsterData Mob(uint min, uint max) => new() { Id = 1, MinGold = min, MaxGold = max };

    [Fact]
    public void NoMonsterWithYang_WarnsOnce_NamingTheGuideAndTheOption()
    {
        var log = new Lines();

        MonsterManager.WarnIfNoYang(log, [Mob(0, 0), Mob(0, 0), Mob(0, 0)]).Should().BeTrue();

        var line = log.All.Should().ContainSingle().Which;
        line.Level.Should().Be(LogLevel.Warning);
        line.Text.Should().Contain("docs/design/drop-tables.md").And.Contain("--yang").And.Contain("3");
    }

    [Theory]
    [InlineData(0u, 1u)]
    [InlineData(1u, 0u)]
    [InlineData(10u, 20u)]
    public void OneMonsterWithYang_SaysNothing(uint min, uint max)
    {
        var log = new Lines();

        MonsterManager.WarnIfNoYang(log, [Mob(0, 0), Mob(min, max)]).Should().BeFalse();

        log.All.Should().BeEmpty();
    }

    [Fact]
    public void NoMonstersAtAll_SaysNothing_TheMissingFileHasItsOwnWarning()
    {
        var log = new Lines();

        MonsterManager.WarnIfNoYang(log, ImmutableArray<MonsterData>.Empty).Should().BeFalse();

        log.All.Should().BeEmpty();
    }
}

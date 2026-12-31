using System.Collections.Immutable;
using AwesomeAssertions;
using Microsoft.Extensions.Logging;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Monsters;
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
        line.Text.Should().Contain("docs/design/items/drop-tables.md").And.Contain("--yang").And.Contain("3");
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

    private static MonsterData Aggressive(uint id, ushort sight, bool aggressive = true) =>
        new() { Id = id, AggressiveSight = sight, AiFlag = aggressive ? EAiFlags.AGGRESSIVE : 0 };

    [Fact]
    public void AggressiveMonstersWithASightOfZero_WarnOnce_WithHowManyAndAFewIds()
    {
        var log = new Lines();
        var monsters = Enumerable.Range(1, 8).Select(i => Aggressive((uint)i, 0)).Append(Aggressive(20, 800)).Append(Aggressive(21, 0, aggressive: false));

        MonsterManager.WarnIfAggressiveWithoutSight(log, [.. monsters]).Should().Be(8);

        var line = log.All.Should().ContainSingle().Which;
        line.Level.Should().Be(LogLevel.Warning);
        line.Text.Should().StartWith("8 aggressive").And.Contain("1, 2, 3, 4, 5").And.NotContain("6, ").And.NotContain("20").And.NotContain("21");
    }

    [Fact]
    public void NoAggressiveMonsterWithASightOfZero_SaysNothing()
    {
        var log = new Lines();

        MonsterManager.WarnIfAggressiveWithoutSight(log, [Aggressive(1, 800), Aggressive(2, 0, aggressive: false)]).Should().Be(0);
        MonsterManager.WarnIfAggressiveWithoutSight(log, ImmutableArray<MonsterData>.Empty).Should().Be(0);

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

using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Pallasite.Game.Extensions;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.Game.Services;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The classic respawn (Game:Respawn:Classic, docs/design/monsters/dynamic-respawn.md): a clock for each place, and a group missing when its leader's body is gone</summary>
public class ClassicRespawnTests
{
    private const uint GROUP = 7; // a leader (42) and three members (42): four monsters

    private static ISpawnGroupProvider Groups()
    {
        var provider = Substitute.For<ISpawnGroupProvider>();
        provider.GetSpawnGroupsAsync().Returns(Task.FromResult<IEnumerable<SpawnGroup>>(
            [new SpawnGroup { Id = GROUP, Leader = 42, Members = [new SpawnMember { Id = 42 }, new SpawnMember { Id = 42 }, new SpawnMember { Id = 42 }] }]));
        provider.GetSpawnGroupCollectionsAsync().Returns(Task.FromResult<IEnumerable<SpawnGroupCollection>>([]));
        return provider;
    }

    private static Dictionary<string, string?> On(bool spread = false, int limit = 2, bool dynamic = false) => new()
    {
        ["Game:Respawn:Classic"] = "true",
        ["Game:Respawn:SpreadClocks"] = spread ? "true" : "false",
        ["Game:Respawn:MaxLeaderlessGroups"] = limit.ToString(System.Globalization.CultureInfo.InvariantCulture),
        ["Game:Respawn:Dynamic"] = dynamic ? "true" : "false",
    };

    private static readonly Dictionary<string, string?> Off = new() { ["Game:Respawn:Classic"] = "false" };

    [Fact]
    public void TheDefaults_AreTheClassicClockWithNoLimitAndNoSpread()
    {
        var defaults = new RespawnOptions();

        (defaults.Classic, defaults.MaxLeaderlessGroups, defaults.SpreadClocks).Should().Be((true, 0, false));
    }

    private static TickWorld Ground(int places, Dictionary<string, string?>? settings, int seconds = 60, bool group = true) =>
        new(places, 0, settings: settings, groups: Groups(), respawnTime: seconds, spawnGroup: group ? GROUP : 0, dice: new Random(7));

    private static int Alive(TickWorld world) => world.Monsters.Count(m => !m.Dead);

    private static void Seconds(TickWorld world, int seconds)
    {
        for (var i = 0; i < seconds * 10; i++) world.ServerTick(100);
    }

    /// <summary>Kills the leader of the place's current group and takes the body off (5 s)</summary>
    private static void KillLeader(TickWorld world, MonsterGroup group) => group.Leader!.Die();

    [Fact]
    public void TheLeaderGone_TheGroupIsMissing_AndTheClockFillsItWithTheFollowersStillThere()
    {
        using var world = Ground(1, On());
        var point = world.Monsters[0].Group!.SpawnPoint!;
        Alive(world).Should().Be(4);

        KillLeader(world, point.CurrentGroup!);
        Seconds(world, 40); // the body is gone (5 s) but the clock has not fired (60 s plus up to 16)
        Alive(world).Should().Be(3);
        Seconds(world, 40);

        Alive(world).Should().Be(7, "a whole new group, and the three followers of the old one");
    }

    // The count of a spawn line (no public source): so many of it alive at the same time

    private static TickWorld Line(short count, Dictionary<string, string?> settings, bool group = true, Func<Coordinates, EMapAttributes>? ground = null) =>
        new(1, 0, settings: settings, groups: Groups(), respawnTime: 60, spawnGroup: group ? GROUP : 0, amount: count, dice: new Random(7), ground: ground);

    private static List<MonsterGroup> Standing(TickWorld world) =>
        [.. world.Monsters.Where(m => !m.Dead).Select(m => m.Group!).Distinct().Where(g => !g.LeaderGone)];

    [Fact]
    public void ALineOfThreeGroups_PlacesThemAll_AndATurnBringsBackAllThatAreMissingAtOnce()
    {
        using var world = Line(3, On(limit: 0));
        Alive(world).Should().Be(12);

        foreach (var group in Standing(world).Take(2)) KillLeader(world, group);
        Seconds(world, 40); // the bodies are gone, the clock has not fired
        Alive(world).Should().Be(10);
        Seconds(world, 40);

        Alive(world).Should().Be(18, "two whole groups at one turn, and the six followers left");
        Standing(world).Should().HaveCount(3);
        Seconds(world, 200);
        Alive(world).Should().Be(18, "nothing is missing: the line never fills beyond its number");
    }

    [Fact]
    public void TheLimitOfTheLeaderless_HoldsForTheWholeLine()
    {
        using var world = Line(3, On(limit: 2)); // 2 groups of 4: the 3 followers of 3 groups are over it

        foreach (var group in Standing(world)) KillLeader(world, group);
        Seconds(world, 300);

        Alive(world).Should().Be(9);
    }

    [Fact]
    public void WithoutTheClassicClock_EachOfTheLineComesBackByItsOwnTimer()
    {
        using var world = Line(3, Off, group: false);
        Alive(world).Should().Be(3);

        world.Monsters[0].Die();
        Seconds(world, 30);
        world.Monsters.First(m => !m.Dead).Die();
        Seconds(world, 40);
        Alive(world).Should().Be(2, "the first is back, the second has its own time to serve");
        Seconds(world, 30);

        Alive(world).Should().Be(3);
    }

    [Fact]
    public void OneOfTheLineThatFindsNoGround_WaitsForTheNextTurn()
    {
        var blocked = false;
        using var world = Line(3, On(), group: false, ground: _ => blocked ? EMapAttributes.BLOCK : EMapAttributes.NONE);
        blocked = true;
        world.Monsters[0].Die();
        Seconds(world, 80);
        Alive(world).Should().Be(2);

        blocked = false;
        Seconds(world, 30);
        Alive(world).Should().Be(2, "not before the next turn");
        Seconds(world, 40);

        Alive(world).Should().Be(3);
    }

    [Fact]
    public void AFollowerGone_IsNotMissing_NothingComesBack()
    {
        using var world = Ground(1, On());
        var point = world.Monsters[0].Group!.SpawnPoint!;
        var follower = point.CurrentGroup!.Monsters.First(m => !ReferenceEquals(m, point.CurrentGroup.Leader));

        follower.Die();
        Seconds(world, 300);

        Alive(world).Should().Be(3);
    }

    [Fact]
    public void WithTheSettingOff_ALeaderGone_BringsNothingBack_OnlyAWholeGroupDoes()
    {
        using var world = Ground(1, Off);
        var point = world.Monsters[0].Group!.SpawnPoint!;

        KillLeader(world, point.CurrentGroup!);
        Seconds(world, 300);

        Alive(world).Should().Be(3, "the group comes back only when all of it is dead");
    }

    /// <summary>Only leaders are killed for an hour of clock time: the count stops near 2 to 2.5 times the normal (4), not at 60 groups</summary>
    [Fact]
    public void KillingOnlyLeaders_ForAnHour_StopsNearTwoAndAHalfTimesTheNormal()
    {
        using var world = Ground(1, On());
        var point = world.Monsters[0].Group!.SpawnPoint!;
        var most = 0;

        for (var second = 0; second < 3600; second++)
        {
            if (point.CurrentGroup is { LeaderGone: false, Leader: { Dead: false } leader }) leader.Die();
            for (var t = 0; t < 10; t++) world.ServerTick(100);
            most = Math.Max(most, Alive(world));
        }

        most.Should().BeInRange(8, 10, "2 to 2.5 times the 4 of its group");
        Alive(world).Should().BeInRange(8, 10);
    }

    [Fact]
    public void WithNoLimit_TheSameKillsPileUp_ToTheCeilingOfTenGroups()
    {
        using var world = Ground(1, On(limit: 0));
        var point = world.Monsters[0].Group!.SpawnPoint!;

        for (var second = 0; second < 3600; second++)
        {
            if (point.CurrentGroup is { LeaderGone: false, Leader: { Dead: false } leader }) leader.Die();
            for (var t = 0; t < 10; t++) world.ServerTick(100);
        }

        Alive(world).Should().BeInRange(40, 48, "10 groups of 4 without a leader, and the one that stands");
    }

    /// <summary>With the clocks off step, every place starts within 16 s of the map: 100 places killed together come back in a short window</summary>
    [Fact]
    public void TheClocksStartWithin16SecondsOfTheMap_ByDefault()
    {
        using var world = Ground(100, On(), group: false);
        foreach (var mob in world.Monsters.ToList()) mob.Die();

        var back = new List<int>();
        for (var second = 0; second < 90; second++)
        {
            Seconds(world, 1);
            if (world.Monsters.Any(m => !m.Dead) && back.Count == 0) back.Add(second);
        }

        var first = back.Single();
        first.Should().BeInRange(55, 80, "a place fires from 60 s on");
        Alive(world).Should().Be(100, "all of them were back by 76 s");
    }

    [Fact]
    public void WithSpreadClocks_ThePlacesFillAtRandomMomentsOfTheirTime()
    {
        using var world = Ground(100, On(spread: true), group: false);
        foreach (var mob in world.Monsters.ToList()) mob.Die();

        var perTenSeconds = new int[14];
        var before = 0;
        for (var second = 0; second < 130; second++)
        {
            Seconds(world, 1);
            var now = Alive(world);
            if (now > before) perTenSeconds[second / 10] += now - before;
            before = now;
        }

        perTenSeconds.Count(n => n > 0).Should().BeGreaterThanOrEqualTo(6, "spread over the minute, not in a few seconds");
        perTenSeconds.Max().Should().BeLessThan(45);
    }

    [Fact]
    public void WithTheSettingOff_NoClockRuns_AndTheGroundIsAsAlways()
    {
        using var world = Ground(3, Off, group: false);
        foreach (var mob in world.Monsters.ToList()) mob.Die();

        Seconds(world, 30);
        Alive(world).Should().Be(0);
        Seconds(world, 60); // the point's own respawn, 60 s after the body goes
        Alive(world).Should().Be(3);
    }

    [Fact]
    public void ClassicOnAndDynamicOn_TheDynamicIsIgnored_WithOneWarning()
    {
        using var warnings = new Warnings();
        using var world = new TickWorld(10, 0, settings: On(dynamic: true), respawnTime: 60, dice: new Random(7),
            configure: s => s.AddSingleton<ILoggerProvider>(warnings));
        foreach (var mob in world.Monsters.Take(9).ToList()) mob.Die(); // a thin map: the dynamic respawn would bring them back in a third of the time

        Seconds(world, 50);

        Alive(world).Should().Be(1, "the clock of the places has not fired, and the dynamic respawn is off");
        warnings.Lines.Count(l => l.Contains("Game:Respawn:Classic is on", StringComparison.Ordinal)).Should().Be(1);
    }

    private sealed class Warnings : ILoggerProvider, ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Lines { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning) Lines.Enqueue(formatter(state, exception));
        }

        public void Dispose() { }
    }
}

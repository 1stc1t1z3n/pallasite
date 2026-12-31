using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Features;
using Pallasite.API.Game.World;
using Pallasite.Game.Features;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The events the features hear (ADR-008): a bad listener costs the others nothing, and a raise allocates nothing</summary>
public class GameEventsTests
{
    private static readonly IPlayerEntity Player = Substitute.For<IPlayerEntity>();
    private static readonly IEntity Monster = Substitute.For<IEntity>();
    private static readonly Text No = new("test.no", "Não.", "No.");

    private sealed class Heard : IOn<MonsterKilled>
    {
        public int Count;
        public Action? Then;

        public void On(in MonsterKilled e)
        {
            Count++;
            Then?.Invoke();
        }
    }

    private sealed class Percent(Func<int> percent) : IModify<ExperienceGain>
    {
        int IModify<ExperienceGain>.Percent(in ExperienceGain e) => percent();
    }

    private sealed class Asked(Func<Text?> answer) : IAsk<TradeStart>
    {
        public Text? Ask(in TradeStart e) => answer();
    }

    private sealed class Lines : ILogger<GameEvents>
    {
        public List<(LogLevel Level, string Text)> All { get; } = [];
        public bool Broken;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (Broken) throw new IOException("the disk of the logs is full");
            All.Add((logLevel, formatter(state, exception)));
        }
    }

    private static InvalidOperationException Boom() => new InvalidOperationException("boom");

    [Fact]
    public void AListenerThatThrows_IsLoggedWithItsFeature_AndTheOthersHear()
    {
        var log = new Lines();
        var events = new GameEvents(log);
        var (before, bad, after) = (new Heard(), new Heard { Then = () => throw Boom() }, new Heard());
        events.Add("before", before);
        events.Add("bad", bad);
        events.Add("after", after);

        for (var i = 0; i < 9; i++) events.MonsterKilled.Raise(new(Player, Monster));

        (before.Count, bad.Count, after.Count).Should().Be((9, 9, 9));
        log.All.Where(x => x.Level == LogLevel.Error).Should().HaveCountLessThan(5, "one a second, not one a kill")
            .And.NotBeEmpty().And.OnlyContain(x => x.Text.Contains("Feature bad failed in MonsterKilled"));
    }

    [Fact]
    public void AListenerThatFailsTenTimesInAMinute_IsLeftOutOfThatEvent_AndTradesOpenAgain()
    {
        var (log, time) = (new Lines(), new FakeTimeProvider());
        var events = new GameEvents(log, time);
        var asked = 0;
        events.Add("bad", new Asked(() =>
        {
            asked++;
            throw Boom();
        }));
        events.Add("good", new Asked(() => null));
        events.Add("bad", new Percent(() => 50));

        for (var i = 0; i < 30; i++) // slowly, it is only told
        {
            events.TradeStart.Refusal(new(Player, Player)).Should().NotBeNull();
            time.Advance(TimeSpan.FromSeconds(10));
        }

        log.All.Should().NotContain(x => x.Level == LogLevel.Critical);
        time.Advance(GameEvents.FailureWindow * 2);
        for (var i = 0; i < GameEvents.MaxFailures; i++) events.TradeStart.Refusal(new(Player, Player)).Should().NotBeNull();

        events.TradeStart.Refusal(new(Player, Player)).Should().BeNull("only the good one is asked now");
        asked.Should().Be(30 + GameEvents.MaxFailures);
        events.Experience.Percent(new(Player, Monster)).Should().Be(50, "its other events go on");
        log.All.Should().ContainSingle(x => x.Level == LogLevel.Critical).Which.Text.Should()
            .Contain("Feature bad failed 10 times in a minute in TradeStart");
    }

    [Fact]
    public void AnErrorBetweenTheListeners_DoesNotDropTheEventsAfterIt()
    {
        var log = new Lines { Broken = true };
        var events = new GameEvents(log);
        var (fail, heard) = (true, 0);
        for (var i = 0; i < GameEvents.MaxDepth; i++) // each raise ends at the first failure that has no line yet
        {
            events.Add("test", new Heard { Then = () => { if (fail) throw Boom(); heard++; } });
            events.Add("test", new Percent(() => fail ? throw Boom() : 1));
        }

        events.Add("test", new Asked(() => fail ? throw Boom() : null));
        var kinds = new[]
        {
            () => events.MonsterKilled.Raise(new(Player, Monster)),
            () => { _ = events.Experience.Percent(new(Player, Monster)); },
        };
        foreach (var raise in kinds)
        {
            for (var i = 0; i < GameEvents.MaxDepth; i++) raise.Should().Throw<IOException>();
        }

        FluentActions.Invoking(() => events.TradeStart.Refusal(new(Player, Player))).Should().Throw<IOException>();
        events.Stuck(TimeSpan.Zero).Should().BeNull("nobody is running");

        (fail, log.Broken) = (false, false);
        kinds[0]();
        heard.Should().Be(GameEvents.MaxDepth);
        events.Experience.Percent(new(Player, Monster)).Should().Be(GameEvents.MaxDepth);
        events.TradeStart.Refusal(new(Player, Player)).Should().BeNull();
        log.All.Should().NotContain(x => x.Text.Contains("dropped"));
    }

    [Theory]
    [InlineData(new[] { 50, 50 }, 100, 300)]
    [InlineData(new[] { 50, -20 }, 30, 195)]
    [InlineData(new[] { int.MaxValue, int.MaxValue }, GameEvents.MaxPercent, 900)]
    [InlineData(new[] { -80, -80 }, -100, 0)]
    [InlineData(new int[0], 0, 150)]
    public void ThePercentages_AreAdded_InAnyOrder_AndTheCoreLimitsTheSum(int[] percents, int sum, int of150)
    {
        foreach (var order in new[] { percents, percents.AsEnumerable().Reverse().ToArray() })
        {
            var events = new GameEvents();
            foreach (var percent in order) events.Add("test", new Percent(() => percent));

            events.Experience.Percent(new(Player, Monster)).Should().Be(sum);
            events.Experience.Apply(150, new(Player, Monster)).Should().Be(of150);
        }
    }

    // level 1 needs 300: a kill gives 30 at most (BAL-04), whatever the features add
    [Theory]
    [InlineData(0, 20)]
    [InlineData(20, 24)]
    [InlineData(500, 30)]
    [InlineData(-100, 0)]
    public async Task TheExperienceOfAKill_TakesThePercentage_ButNeverPassesTheLimitOfAKillAsync(int percent, int expected)
    {
        var folder = Directory.CreateTempSubdirectory("qc-events-").FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, "exp.csv"), "300\n800\n", TestContext.Current.CancellationToken);
        using var files = new PhysicalFileProvider(folder);
        using var world = new TickWorld(mobs: 1, players: 1, data: files);
        await ((ILoadable)world.Get<IExperienceManager>()).LoadAsync(TestContext.Current.CancellationToken);
        world.Players[0].Player.Level = 1;
        world.Get<GameEvents>().Add("test", new Percent(() => percent));

        world.Players[0].ScaleAndCapExperience(20, world.AnyMonster).Should().Be(expected);
    }

    [Fact]
    public void AModifierThatThrows_CountsAsNothing()
    {
        var events = new GameEvents();
        events.Add("bad", new Percent(() => throw Boom()));
        events.Add("good", new Percent(() => 50));

        events.Experience.Percent(new(Player, Monster)).Should().Be(50);
    }

    [Fact]
    public void OneRefusalIsEnough_InAnyOrder_AndOneThatThrowsRefuses()
    {
        Refusal(() => null).Should().BeNull();
        Refusal(() => null, () => No).Should().BeSameAs(No);
        Refusal(() => No, () => null).Should().BeSameAs(No);
        Refusal(() => throw Boom(), () => null).Should().BeSameAs(Pallasite.Game.Texts.Features.Refused);

        static Text? Refusal(params Func<Text?>[] answers)
        {
            var events = new GameEvents();
            foreach (var answer in answers) events.Add("test", new Asked(answer));
            return events.TradeStart.Refusal(new(Player, Player));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    public void Raising_AllocatesNothing(int listeners)
    {
        var events = new GameEvents();
        for (var i = 0; i < listeners; i++)
        {
            events.Add("test", new Heard());
            events.Add("test", new Percent(() => 10));
            events.Add("test", new Asked(() => null));
        }

        void Raise()
        {
            events.MonsterKilled.Raise(new(Player, Monster));
            events.Experience.Percent(new(Player, Monster));
            events.TradeStart.Refusal(new(Player, Player));
        }

        // the line about a slow listener does allocate, and a busy machine makes a slow one: the best of some rounds
        long best = long.MaxValue;
        for (var round = 0; round < 20 && best > 0; round++)
        {
            best = Math.Min(best, AllocationProbe.Bytes(() =>
            {
                for (var i = 0; i < 200; i++) Raise();
            }));
        }

        best.Should().Be(0);
    }

    [Fact]
    public void ASlowListener_IsToldWithItsFeature_AndStillHears()
    {
        var log = new Lines();
        var events = new GameEvents(log);
        var slow = new Heard { Then = () => Thread.Sleep(GameEvents.VerySlow * 2) };
        events.Add("slow", slow);

        for (var i = 0; i < 3; i++) events.MonsterKilled.Raise(new(Player, Monster));

        slow.Count.Should().Be(3, "nobody is taken out for being slow");
        var line = log.All.Should().ContainSingle(x => x.Level == LogLevel.Warning, "one a second").Which.Text;
        line.Should().Contain("Feature slow is slow in MonsterKilled").And.Contain("the budget is 20 us");
    }

    [Fact]
    public async Task AListenerThatNeverComesBack_IsNamedFromAnotherThreadAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var events = new GameEvents();
        using var inside = new SemaphoreSlim(0);
        using var go = new ManualResetEventSlim();
        events.Add("loop", new Heard
        {
            Then = () =>
            {
                inside.Release();
                go.Wait(ct);
            }
        });
        events.Stuck(TimeSpan.Zero).Should().BeNull();

        var tick = Task.Run(() => events.MonsterKilled.Raise(new(Player, Monster)), ct);
        await inside.WaitAsync(ct);
        await Task.Delay(50, ct);

        events.Stuck(TimeSpan.FromMilliseconds(5)).Should().Be("loop (MonsterKilled)");
        events.Stuck(TimeSpan.FromMinutes(10)).Should().BeNull("not for so long yet");
        go.Set();
        await tick;
        events.Stuck(TimeSpan.Zero).Should().BeNull();
    }

    [Fact]
    public void AnEventRaisedFromItsOwnListener_StopsBeforeTheStackDoes_AndTheNextOneWorks()
    {
        var log = new Lines();
        var events = new GameEvents(log);
        var again = new Heard();
        again.Then = () => events.MonsterKilled.Raise(new(Player, Monster));
        events.Add("again", again);

        events.MonsterKilled.Raise(new(Player, Monster));
        events.MonsterKilled.Raise(new(Player, Monster));

        again.Count.Should().Be(2 * GameEvents.MaxDepth);
        log.All.Should().Contain(x => x.Level == LogLevel.Error && x.Text.Contains("again"));
    }
}

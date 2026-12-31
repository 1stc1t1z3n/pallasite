using System.Globalization;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Features;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Periods;
using Pallasite.Game.Services;

namespace Game.Tests;

/// <summary>Game:Periods: when a period begins and ends, what drops in it, and what stops the start</summary>
public class EventPeriodsTests
{
    private const uint Box = 50011;

    private readonly Time _time = new(Utc("2027-10-01 00:00"));
    private readonly List<string> _heard = [];
    private readonly LogLines _log = new();
    private Action _check = () => { };

    /// <summary>Its hour can be set without time passing, as an operator or a time server does</summary>
    private sealed class Time(DateTimeOffset start) : FakeTimeProvider(start)
    {
        public TimeSpan Set { get; set; }
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Set;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => base.GetUtcNow().UtcTicks;
    }

    private sealed class LogLines : ILogger<EventPeriods>
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning) Warnings.Add(formatter(state, exception));
        }
    }

    private static DateTimeOffset Utc(string time) => DateTimeOffset.Parse(time + "Z", CultureInfo.InvariantCulture);

    private static PeriodsOptions Options(string start, string end)
    {
        var options = new PeriodsOptions();
        options.Dates["halloween"] = new PeriodDates { Start = start, End = end };
        options.Drops.Add(new PeriodDrop { Period = "Halloween", Item = Box, Chance = 1.5, MinLevel = 5, MaxLevel = 90 });
        return options;
    }

    private EventPeriods Start(PeriodsOptions options, bool itemExists = true)
    {
        options.Problem().Should().BeNull();
        var player = Substitute.For<IPlayerEntity>();
        player.Connection.Locale.Returns("pt");
        player.Connection.Send(Arg.Do<ChatOutcoming>(x => _heard.Add(x.Message)));
        var world = Substitute.For<IWorld>();
        world.GetPlayers().Returns([player]);
        var timers = Substitute.For<IGameTimers>();
        timers.Every(TimeSpan.FromSeconds(1), Arg.Do<Action>(x => _check = x));
        var items = Substitute.For<IItemManager>();
        items.GetItem(Box).Returns(itemExists ? new ItemData { Id = Box } : null);
        var periods = new EventPeriods(Microsoft.Extensions.Options.Options.Create(new GameOptions { Periods = options }),
            _time, _log);
        periods.Start(world, timers, items);
        return periods;
    }

    private void At(string utc)
    {
        _time.Advance(Utc(utc) - _time.GetUtcNow());
        _check();
    }

    [Theory]
    [InlineData("easter", 1u, "m", 0, 0, "there is no period 'easter'")]
    [InlineData("halloween", 0u, "m", 0, 0, "Person is the number of an NPC")]
    [InlineData("halloween", 1u, "", 0, 0, "Person is the number of an NPC")]
    [InlineData("halloween", 1u, "m", 9, 0, "Direction goes from 0 to 8")]
    [InlineData("halloween", 1u, "m", 0, -1, "DaysAfter from 0 to 366")]
    public void APersonWrittenWrong_IsSaid(string period, uint person, string map, int direction, int days, string problem)
    {
        var options = Options("2027-10-25 00:00", "2027-11-02 00:00");
        options.People.Add(new PeriodPerson { Period = period, Person = person, Map = map, Direction = direction, DaysAfter = days });

        options.Problem().Should().Contain("Game:Periods:People:0").And.Contain(problem);
    }

    [Fact]
    public void ItIsOnFromItsStart_AndNoLongerAtItsEnd()
    {
        // Lisbon is an hour ahead of UTC on 25 October 2027, and level with it on 2 November
        var periods = Start(Options("2027-10-25 00:00", "2027-11-02 00:00"));

        At("2027-10-24 22:59:59");
        periods.Drops.Should().BeEmpty();
        _heard.Should().BeEmpty();

        At("2027-10-24 23:00:00");
        periods.Drops.Should().ContainSingle().Which.Should().Be(new CommonDropEntry(5, 90, Box, 60_000));
        _heard.Should().Equal("Começou um evento especial! Dura até 02/11 00:00.");

        At("2027-11-01 23:59:59");
        periods.Drops.Should().ContainSingle();
        _heard.Should().ContainSingle("the start is told once");

        At("2027-11-02 00:00:00");
        periods.Drops.Should().BeEmpty();
        _heard.Should().HaveCount(2).And.HaveElementAt(1, "O evento especial acabou.");
    }

    /// <summary>A clock that is set anew ends a period early: the log says so. Time that passes says nothing, however long the server had to wait</summary>
    [Fact]
    public void AClockThatIsSetAnew_IsSaidOnceInTheLog()
    {
        Start(Options("2027-10-25 00:00", "2027-11-02 00:00"));
        void Look(TimeSpan passed, TimeSpan set)
        {
            _time.Advance(passed);
            _time.Set += set;
            _check();
        }

        List<string> Said() => _log.Warnings;

        Look(TimeSpan.FromSeconds(1), TimeSpan.Zero);
        Look(TimeSpan.FromMinutes(10), TimeSpan.Zero);
        Look(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(59));
        Said().Should().BeEmpty();

        Look(TimeSpan.FromSeconds(1), TimeSpan.FromDays(40));
        Said().Should().ContainSingle().Which.Should().StartWith("The clock of the server moved by 40.00:00:00");
        Look(TimeSpan.FromSeconds(1), TimeSpan.Zero);
        Said().Should().ContainSingle("once for each jump");
        Look(TimeSpan.FromSeconds(1), TimeSpan.FromMinutes(-5));
        Said().Should().HaveCount(2).And.ContainSingle(m => m.Contains("moved by -00:05:00", StringComparison.Ordinal));
    }

    [Fact]
    public void AServerThatStartsInsideAPeriod_HasItAtOnce()
    {
        _time.SetUtcNow(Utc("2027-10-28 12:00"));

        Start(Options("2027-10-25 00:00", "2027-11-02 00:00")).Drops.Should().ContainSingle();
    }

    [Theory]
    // the clocks of Lisbon go forward on 28 March 2027 at 01:00 and back on 31 October at 02:00
    [InlineData("2027-03-28 00:00", "2027-03-29 00:00", "2027-03-28 00:00", "2027-03-28 23:00")] // a day of 23 hours
    [InlineData("2027-10-31 00:00", "2027-11-01 00:00", "2027-10-30 23:00", "2027-11-01 00:00")] // and one of 25
    [InlineData("2027-03-28 01:30", "2027-03-28 03:00", "2027-03-28 01:30", "2027-03-28 02:00")] // 01:30 is skipped: 02:30
    [InlineData("2027-10-31 01:30", "2027-10-31 03:00", "2027-10-31 01:30", "2027-10-31 03:00")] // 01:30 happens twice: the second
    public void TheDaysTheClocksChange(string start, string end, string startUtc, string endUtc)
    {
        var periods = Start(Options(start, end));

        periods.TryGet("HALLOWEEN", out var from, out var to).Should().BeTrue("a name is read without regard to case");

        (from, to).Should().Be((Utc(startUtc), Utc(endUtc)));
    }

    [Fact]
    public void WithoutAny_NothingRuns()
    {
        var periods = Start(new PeriodsOptions());

        periods.Drops.Should().BeEmpty();
        periods.TryGet("halloween", out _, out _).Should().BeFalse();
        new GameOptions().Periods.Dates.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Dates:halloween:Start", "25/10/2027", "Start and End are written")]
    [InlineData("Dates:halloween:End", "", "Start and End are written")]
    [InlineData("Dates:halloween:End", "2027-11-31 00:00", "Start and End are written")]
    [InlineData("Dates:halloween:End", "2027-10-25 00:00", "End is not after Start")]
    [InlineData("Dates:halloween:End", "2027-10-24 00:00", "End is not after Start")]
    [InlineData("Drops:0:Period", "easter", "there is no period 'easter'")]
    [InlineData("Drops:0:Chance", "0", "Chance is a percentage")]
    [InlineData("Drops:0:Chance", "101", "Chance is a percentage")]
    [InlineData("Drops:0:MinLevel", "0", "MinLevel is at least 1")]
    [InlineData("Drops:0:MaxLevel", "1", "MinLevel is at least 1")]
    [InlineData("TimeZone", "Europe/Lisboa", "TimeZone")]
    public void ABadSetting_IsAProblemThatSaysWhere(string key, string value, string problem)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Dates:halloween:Start"] = "2027-10-25 00:00",
            ["Dates:halloween:End"] = "2027-11-02 00:00",
            ["Drops:0:Period"] = "halloween",
            ["Drops:0:Item"] = "50011",
            ["Drops:0:Chance"] = "1.5",
            ["Drops:0:MinLevel"] = "5",
        };
        PeriodsOptions Bound()
        {
            var options = new PeriodsOptions();
            new ConfigurationBuilder().AddInMemoryCollection(settings).Build().Bind(options);
            return options;
        }

        Bound().Problem().Should().BeNull();
        settings[key] = value;

        Bound().Problem().Should().StartWith("Game:Periods").And.Contain(problem);
    }

    [Fact]
    public void ADropOfAnItemThereIsNot_StopsTheStart()
    {
        var start = () => Start(Options("2027-10-25 00:00", "2027-11-02 00:00"), itemExists: false);

        start.Should().Throw<FatalLoadException>().WithMessage("*the item 50011 (period 'Halloween')*");
    }
}

using System.Collections.Immutable;
using System.Globalization;
using System.Reflection;
using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Features;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Features.DailyEvent;
using Pallasite.Game;
using Pallasite.Game.Features;

namespace Game.Tests;

/// <summary>The calendar of the daily event, and who hears what</summary>
public class DailyEventTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero)); // a Tuesday; Lisbon is on UTC
    private readonly IWorld _world = Substitute.For<IWorld>();
    private readonly IGameTimers _timers = Substitute.For<IGameTimers>();
    private readonly IEventPeriods _periods = Substitute.For<IEventPeriods>();
    private readonly List<IPlayerEntity> _players = [];
    private Action _check = null!;
    private readonly List<string> _warnings = [];

    private sealed class Warnings(List<string> lines) : ILogger<DailyEvent>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning) lines.Add(formatter(state, exception));
        }
    }

    public DailyEventTests()
    {
        var map = Substitute.For<IMap>();
        map.Name.Returns("a1");
        _world.FindMapsByName(Arg.Any<string>()).Returns(ImmutableArray.Create(map)); // it finds by a part of the name
    }

    private DailyEvent Event(params (string Key, string Value)[] settings)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(x => x.Key, x => (string?)x.Value)).Build();
        var options = new DailyEventOptions { ItemDropPercent = 100 };
        configuration.Bind(options);
        _world.GetPlayers().Returns(_players);
        _timers.Every(TimeSpan.FromSeconds(1), Arg.Do<Action>(x => _check = x));
        return new DailyEvent(Options.Create(options), _timers, _world, _time, new Warnings(_warnings), _periods);
    }

    private static DateTimeOffset Utc(string time) => DateTimeOffset.Parse(time + "Z", CultureInfo.InvariantCulture);

    private void At(string utc)
    {
        _time.SetUtcNow(Utc(utc));
        _check();
    }

    private List<string> Messages(string locale)
    {
        var heard = new List<string>();
        var player = Substitute.For<IPlayerEntity>();
        player.Connection.Locale.Returns(locale);
        player.Connection.Send(Arg.Do<ChatOutcoming>(x => heard.Add(x.Message)));
        _players.Add(player);
        return heard;
    }

    private static int Percent(DailyEvent daily, string map = "a1")
    {
        var monster = Substitute.For<IEntity>();
        monster.Map!.Name.Returns(map);
        return daily.Percent(new ItemDropChance(Substitute.For<IPlayerEntity>(), monster));
    }

    [Fact]
    public void AtItsHours_ItBeginsAndEndsOnce_InTheLanguageOfEachPlayer()
    {
        var daily = Event(("Schedule:0:Start", "20:00"), ("Schedule:0:Minutes", "60"));
        var (pt, en) = (Messages("pt"), Messages("en"));

        At("2026-12-22T19:59:59");
        (daily.EndsAt, Percent(daily)).Should().Be((null, 0));
        At("2026-12-22T20:00:00");
        At("2026-12-22T20:59:59");
        Percent(daily).Should().Be(100);
        At("2026-12-22T21:00:00");
        At("2026-12-22T21:00:01");
        (daily.EndsAt, Percent(daily)).Should().Be((null, 0));

        pt.Should().Equal("Começou o evento! Até às 21:00, os monstros largam mais 100% de itens.",
            "O evento acabou. Obrigado a todos!");
        en.Should().Equal("The event has begun! Until 21:00, monsters drop 100% more items.",
            "The event is over. Thank you all!");
        At("2026-12-23T20:30:00");
        daily.EndsAt.Should().Be(Utc("2026-12-23T21:00:00"), "the next day too, and a server that starts late joins in");
    }

    [Theory]
    [InlineData("2026-12-26T23:30:00", true)] // Saturday
    [InlineData("2026-12-27T00:59:00", true)] // still Saturday's, after midnight
    [InlineData("2026-12-27T01:00:00", false)]
    [InlineData("2026-12-27T23:30:00", false)] // Sunday
    public void TheDay_IsTheOneItStarts(string utc, bool on)
    {
        var daily = Event(("Schedule:0:Start", "23:00"), ("Schedule:0:Minutes", "120"), ("Schedule:0:Days:0", "Saturday"));

        At(utc);

        (daily.EndsAt is not null).Should().Be(on);
    }

    // Lisbon in summer is an hour ahead of UTC; on 28 March 2027 its clocks jump from 1:00 to 2:00
    [Theory]
    [InlineData("20:00", "2027-07-01T19:00:00", "2027-07-01T20:00:00")]
    [InlineData("00:30", "2027-03-28T00:30:00", "2027-03-28T01:30:00")]
    public void TheHours_AreThePlayers_AndTheMinutesReal(string start, string begins, string ends)
    {
        var daily = Event(("Schedule:0:Start", start), ("Schedule:0:Minutes", "60"));

        At(begins);

        daily.EndsAt.Should().Be(Utc(ends));
    }

    [Fact]
    public void StoppedByAGm_ItStaysOff_UntilTheNextOfTheCalendar()
    {
        var daily = Event(("Schedule:0:Start", "20:00"));
        At("2026-12-22T20:10:00");

        daily.Stop().Should().BeTrue();
        daily.Stop().Should().BeFalse();
        At("2026-12-22T20:10:01");
        At("2026-12-22T20:59:59");
        daily.EndsAt.Should().BeNull();

        At("2026-12-23T20:00:00");
        daily.EndsAt.Should().NotBeNull();
    }

    [Fact]
    public void StartedByAGm_ItNeedsNoCalendar_AndEndsByItself()
    {
        var daily = Event();
        At("2026-12-22T12:00:00");
        daily.EndsAt.Should().BeNull("no schedule");

        daily.Start(30).Should().BeTrue();
        daily.Start(30).Should().BeFalse("it is on");
        At("2026-12-22T12:29:59");
        Percent(daily).Should().Be(100);
        At("2026-12-22T12:30:00");
        daily.EndsAt.Should().BeNull();
    }

    [Theory]
    [InlineData(-120)]
    [InlineData(120)]
    public void StartedByAGm_ItLastsItsMinutes_WhateverTheHourOfTheMachineDoes(int jump)
    {
        var clock = new MovedClock(_time);
        _world.GetPlayers().Returns(_players);
        _timers.Every(TimeSpan.FromSeconds(1), Arg.Do<Action>(x => _check = x));
        var daily = new DailyEvent(Options.Create(new DailyEventOptions { ItemDropPercent = 100 }), _timers, _world, clock, new Warnings(_warnings), _periods);
        daily.Start(30).Should().BeTrue();

        clock.Moved = TimeSpan.FromMinutes(jump);
        _time.Advance(TimeSpan.FromMinutes(30) - TimeSpan.FromSeconds(1));
        _check();
        Percent(daily).Should().Be(100);
        _time.Advance(TimeSpan.FromSeconds(1));
        _check();

        daily.EndsAt.Should().BeNull();
    }

    private sealed class MovedClock(FakeTimeProvider time) : TimeProvider
    {
        public TimeSpan Moved;
        public override DateTimeOffset GetUtcNow() => time.GetUtcNow() + Moved;
        public override long GetTimestamp() => time.GetTimestamp();
        public override long TimestampFrequency => time.TimestampFrequency;
    }

    [Fact]
    public void TheStaff_HasAnAmountOfMinutesADay_AndTheCalendarDoesNotCount()
    {
        var daily = Event(("StaffMinutesPerDay", "60"), ("Schedule:0:Start", "20:00"));
        At("2026-12-22T12:00:00");
        daily.Start(61).Should().BeFalse();
        daily.EndsAt.Should().BeNull();

        daily.Start(50).Should().BeTrue();
        At("2026-12-22T12:20:30");
        daily.Stop();
        daily.StaffMinutesLeft.Should().Be(39, "20 and a half were used");
        daily.Start(40).Should().BeFalse();
        daily.Start(39).Should().BeTrue();
        At("2026-12-22T14:00:00");
        daily.EndsAt.Should().BeNull();
        daily.StaffMinutesLeft.Should().Be(0);

        At("2026-12-22T20:00:00");
        daily.EndsAt.Should().NotBeNull("the calendar is of the operator");
        At("2026-12-22T21:00:00");
        daily.Start(1).Should().BeFalse();

        At("2026-12-23T00:00:00"); // the day of the players
        daily.Start(60).Should().BeTrue();
    }

    [Fact]
    public void StartingAndStoppingInALoop_UsesTheDay()
    {
        var daily = Event(("StaffMinutesPerDay", "3"));
        for (var i = 0; i < 3; i++)
        {
            daily.Start(1).Should().BeTrue();
            _time.Advance(TimeSpan.FromSeconds(1));
            daily.Stop().Should().BeTrue();
        }

        daily.Start(1).Should().BeFalse();
    }

    [Fact]
    public void AMapThatTheServerDoesNotHave_IsWarned()
    {
        Event(("Maps:0", "A1"), ("Maps:1", "a"));

        _warnings.Should().ContainSingle().Which.Should().Contain("Features:daily-event:Maps has a,");
    }

    [Fact]
    public void WithMaps_OnlyTheirMonstersDropMore()
    {
        var daily = Event(("Maps:0", "a1"), ("Schedule:0:Start", "12:00"));
        var pt = Messages("pt");
        At("2026-12-22T12:00:00");

        (Percent(daily, "A1"), Percent(daily, "b1")).Should().Be((100, 0));
        pt.Should().ContainSingle().Which.Should().Contain("alguns mapas");
    }

    [Theory]
    [InlineData("ItemDropPercent", "0", "ItemDropPercent goes from 1 to 500")]
    [InlineData("ItemDropPercent", "501", "ItemDropPercent goes from 1 to 500")]
    [InlineData("Schedule:0:Minutes", "1441", "Minutes goes from 1 to 1440")]
    [InlineData("TimeZone", "Europe/Lisboa", "tzdata")]
    [InlineData("StaffMinutesPerDay", "1441", "StaffMinutesPerDay goes from 0")]
    [InlineData("Schedule:0:Period", "easter", "Period names a period")]
    public void ABadSetting_StopsTheStart(string key, string value, string problem)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Features:daily-event:Enabled"] = "true",
            ["Features:daily-event:ItemDropPercent"] = "50",
        };
        settings[$"Features:daily-event:{key}"] = value;
        using var server = new ServiceCollection().AddLogging()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build())
            .AddSingleton<GameEvents>().AddSingleton<FeatureHost>().AddSingleton(_timers).AddSingleton(_world).AddSingleton(_periods)
            .AddSingleton<TimeProvider>(_time).AddFeature<DailyEventFeature>().BuildServiceProvider();

        var start = () => server.GetRequiredService<FeatureHost>()
            .Start(Substitute.For<ICommandManager>(), Substitute.For<IQuestManager>());

        start.Should().Throw<FatalLoadException>().WithMessage($"Feature 'daily-event' could not start:*{problem}*");
    }

    [Fact]
    public void AnEntryWithAPeriod_CountsOnlyInsideIt_AndEndsWithIt()
    {
        _periods.TryGet("easter", out Arg.Any<DateTimeOffset>(), out Arg.Any<DateTimeOffset>()).Returns(x =>
        {
            (x[1], x[2]) = (Utc("2026-12-23 00:00"), Utc("2026-12-24 20:30"));
            return true;
        });
        var daily = Event(("Schedule:0:Start", "20:00"), ("Schedule:0:Period", "easter"));

        daily.Scheduled(Utc("2026-12-22 20:00")).Should().BeNull("before the period");
        daily.Scheduled(Utc("2026-12-23 20:00")).Should().Be(Utc("2026-12-23 21:00"));
        daily.Scheduled(Utc("2026-12-24 20:00")).Should().Be(Utc("2026-12-24 20:30"), "the period ends inside the hour");
        daily.Scheduled(Utc("2026-12-24 20:30")).Should().BeNull("the period is over");
    }

    [Fact]
    public void EveryText_IsInBothLanguages()
    {
        var texts = typeof(DailyEventTexts).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(x => (Text)x.GetValue(null)!).ToList();

        texts.Should().NotBeEmpty().And.OnlyContain(x => x.Problem == null);
        texts.Select(x => x.Id).Should().OnlyHaveUniqueItems();
    }
}

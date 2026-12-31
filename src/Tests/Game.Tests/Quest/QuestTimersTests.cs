using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>QM-08: timers on the tick, cancelled at logout, and the daily reset of the quests with the clock</summary>
public sealed class QuestTimersTests : IDisposable
{
    private static readonly QuestOptions Options = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2030, 3, 1, 12, 0, 0, TimeSpan.Zero));
    private readonly TickWorld _tick = new(0, 0);

    public void Dispose() => _tick.Dispose();

    private QuestTimers Timers() => new(_time, new DailyReset(_time, Options), NullLogger<QuestTimers>.Instance);

    [Fact]
    public void ATimer_FiresOnce_WhenItsTimeComes_AndNotBefore()
    {
        var timers = Timers();
        var fired = 0;
        timers.Start(TimeSpan.FromSeconds(5), () => fired++);

        _time.Advance(TimeSpan.FromSeconds(4.9));
        timers.Update();
        fired.Should().Be(0);

        _time.Advance(TimeSpan.FromSeconds(0.2));
        timers.Update();
        timers.Update();
        _time.Advance(TimeSpan.FromMinutes(1));
        timers.Update();
        fired.Should().Be(1);
        timers.Count.Should().Be(0);
    }

    [Fact]
    public void ADisposedTimer_NeverFires_AndOneThatThrows_DoesNotStopTheOthers()
    {
        var timers = Timers();
        var fired = new List<int>();
        timers.Start(TimeSpan.FromSeconds(1), () => fired.Add(1)).Dispose();
        timers.Start(TimeSpan.FromSeconds(1), () => throw new InvalidOperationException("a quest's own mistake"));
        timers.Start(TimeSpan.FromSeconds(2), () => fired.Add(3));

        _time.Advance(TimeSpan.FromSeconds(3));
        timers.Update();

        fired.Should().Equal(3);
    }

    [Fact]
    public void WhenAPlayerLeaves_HisTimersStop_AndTheServersGoOn()
    {
        var timers = _tick.Get<QuestTimers>();
        var player = APlayer(801);
        var clock = (FakeTimeProvider)_tick.Get<TimeProvider>();
        var (his, server) = (0, 0);
        timers.Start(TimeSpan.FromSeconds(5), () => his++, player);
        timers.Start(TimeSpan.FromSeconds(5), () => server++);

        QuestTimers.CancelAll(player);
        clock.Advance(TimeSpan.FromSeconds(6));
        timers.Update();

        (his, server).Should().Be((0, 1));
    }

    private PlayerEntity APlayer(uint id)
    {
        var data = new Pallasite.API.Core.Models.PlayerData { Id = id, Name = "Timed" + id, PositionX = 40_000, PositionY = 40_000 };
        var connection = new FakeConnection(_tick.Get<Pallasite.API.IServerBase>()) { Packets = [] };
#pragma warning disable CA2000 // the world owns it
        var player = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<PlayerEntity>(_tick.Get<IServiceProvider>(), _tick.World, data, connection);
#pragma warning restore CA2000
        connection.Player = player;
        _tick.World.SpawnEntity(player);
        _tick.Tick();
        return player;
    }

    [Fact]
    public void ATimerWhoseOwnerLeft_NeverRuns_AndACancelledOneLeavesHisList()
    {
        var timers = _tick.Get<QuestTimers>();
        var clock = (FakeTimeProvider)_tick.Get<TimeProvider>();
        var gone = APlayer(802);
        var stays = APlayer(803);
        var ran = new List<string>();
        timers.Start(TimeSpan.FromSeconds(1), () => ran.Add("gone"), gone);
        timers.Start(TimeSpan.FromSeconds(1), () => ran.Add("stays"), stays);
        var cancelled = timers.Start(TimeSpan.FromSeconds(1), () => ran.Add("cancelled"), stays);
        cancelled.Dispose();
        stays.Timers.Should().HaveCount(1, "the cancelled timer left his list at once");

        gone.LeftTheGame = true; // the connection ended, the tick has not taken him out yet
        clock.Advance(TimeSpan.FromSeconds(2));
        timers.Update();

        ran.Should().Equal("stays");
        (gone.Timers.Count, stays.Timers.Count).Should().Be((0, 0));
    }

    [Fact]
    public void APlayer_HasAtMost32Timers_AndANegativeDelayIsZero()
    {
        var timers = _tick.Get<QuestTimers>();
        var p = APlayer(804);
        for (var i = 0; i < QuestTimers.MaxPerPlayer + 5; i++) timers.Start(TimeSpan.FromHours(1), () => { }, p);
        p.Timers.Count.Should().Be(QuestTimers.MaxPerPlayer);

        var fired = false;
        timers.Start(TimeSpan.FromSeconds(-5), () => fired = true);
        timers.Update();
        fired.Should().BeTrue();
    }

    [Fact]
    public void ATimerThatStartsItselfAgain_RunsOncePerTick_EvenWithTheClockStanding()
    {
        var timers = Timers();
        var runs = 0;
        void Again()
        {
            runs++;
            timers.Start(TimeSpan.Zero, Again);
        }

        timers.Start(TimeSpan.Zero, Again);
        timers.Update();
        runs.Should().Be(1);
        timers.Update();
        runs.Should().Be(2);
    }

    [Fact]
    public void AListenerThatThrows_DoesNotStopTheOthers_OnTheDayChange()
    {
        var timers = Timers();
        var heard = 0;
        timers.DayChanged += _ => throw new InvalidOperationException("a listener's mistake");
        timers.DayChanged += _ => heard++;
        _time.Advance(TimeSpan.FromDays(1));
        timers.Update();
        heard.Should().Be(1);
    }

    [Fact]
    public void ADailyThingDone_StaysClosedWhenTheClockIsPutBackOverTheReset()
    {
        var clock = new SetClock(DateTimeOffset.Parse("2030-03-02T07:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var reset = new DailyReset(clock, Options);
        reset.IsOpen(0).Should().BeTrue("nothing saved");
        var saved = reset.Today; // done after the reset of the 2nd
        reset.IsOpen(saved).Should().BeFalse();

        clock.Now = DateTimeOffset.Parse("2030-03-02T05:00:00Z", System.Globalization.CultureInfo.InvariantCulture); // put back over 06:00
        reset.IsOpen(saved).Should().BeFalse("the saved day is above today: not open");
        clock.Now = DateTimeOffset.Parse("2030-03-02T06:30:00Z", System.Globalization.CultureInfo.InvariantCulture); // and forward again: still the same day
        reset.IsOpen(saved).Should().BeFalse();
        clock.Now = DateTimeOffset.Parse("2030-03-03T06:00:00Z", System.Globalization.CultureInfo.InvariantCulture);
        reset.IsOpen(saved).Should().BeTrue();
    }

    [Theory]
    [InlineData("2030-03-01T05:59:00Z", "2030-03-01T06:00:00Z")] // winter: Lisbon is UTC
    [InlineData("2030-03-01T06:00:00Z", "2030-03-02T06:00:00Z")]
    [InlineData("2030-07-01T04:00:00Z", "2030-07-01T05:00:00Z")] // summer: 06:00 is 05:00 UTC
    [InlineData("2030-07-01T05:30:00Z", "2030-07-02T05:00:00Z")]
    public void TheNextReset_IsAtSixInLisbon_WinterAndSummer(string now, string expected) =>
        new DailyReset(_time, Options).NextReset(DateTimeOffset.Parse(now, System.Globalization.CultureInfo.InvariantCulture)).Should().Be(DateTimeOffset.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public void TheQuestDay_ChangesAtTheReset_AndAlsoWhenTheClockIsSetForward()
    {
        var reset = new DailyReset(_time, Options);
        var before = reset.DayOf(DateTimeOffset.Parse("2030-03-01T05:59:59Z", System.Globalization.CultureInfo.InvariantCulture));
        reset.DayOf(DateTimeOffset.Parse("2030-03-01T06:00:00Z", System.Globalization.CultureInfo.InvariantCulture)).Should().Be(before + 1);
        reset.DayOf(DateTimeOffset.Parse("2030-03-02T05:59:59Z", System.Globalization.CultureInfo.InvariantCulture)).Should().Be(before + 1);

        var clock = new SetClock(DateTimeOffset.Parse("2030-03-01T12:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var timers = new QuestTimers(clock, new DailyReset(clock, Options), NullLogger<QuestTimers>.Instance);
        var days = new List<int>();
        timers.DayChanged += days.Add;
        timers.Update();
        clock.Now = DateTimeOffset.Parse("2030-03-02T07:00:00Z", System.Globalization.CultureInfo.InvariantCulture); // the clock jumps a day
        timers.Update();
        timers.Update();
        days.Should().Equal(reset.DayOf(clock.Now));

        clock.Now = DateTimeOffset.Parse("2030-03-01T07:00:00Z", System.Globalization.CultureInfo.InvariantCulture); // set back: no day change, the next reset is right again
        timers.Update();
        days.Should().HaveCount(1);
        clock.Now =(DateTimeOffset.Parse("2030-03-02T06:01:00Z", System.Globalization.CultureInfo.InvariantCulture));
        timers.Update();
        days.Should().HaveCount(2);
    }

    [Theory]
    [InlineData("6:00", "Europe/Lisbon", false)]
    [InlineData("06:00", "Nowhere/Land", false)]
    [InlineData("24:00", "Europe/Lisbon", false)]
    [InlineData("06:30", "Europe/Lisbon", true)]
    public void TheResetSetting_IsChecked(string at, string zone, bool valid) =>
        new QuestOptions { DailyResetTime = at, DailyResetZone = zone }.DailyResetIsValid.Should().Be(valid);

    /// <summary>A clock a test sets forward and back (FakeTimeProvider only goes forward)</summary>
    private sealed class SetClock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}

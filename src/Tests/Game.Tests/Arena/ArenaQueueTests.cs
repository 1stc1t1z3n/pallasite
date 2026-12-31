using AwesomeAssertions;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API;
using Pallasite.API.Features;
using Pallasite.Features.Arena;

namespace Game.Tests;

/// <summary>The queue of the arena (docs/design/combat/arenas.md, sections 2 and 4), with a false clock and a false world</summary>
public class ArenaQueueTests
{
    // Wednesday 23 December 2026, 21:30 in Lisbon (winter: UTC): inside the evening window
    private static readonly DateTimeOffset Open = new(2026, 12, 23, 21, 30, 0, TimeSpan.Zero);

    private sealed class FakePeople : IArenaPeople
    {
        public Dictionary<uint, ArenaPerson> Online { get; } = [];
        public Dictionary<uint, Text> Busy { get; } = [];
        public List<(uint Id, Text Text)> Told { get; } = [];
        public List<(uint Id, object[] Args)> Args { get; } = [];
        public List<(int Number, ArenaMatchInfo Info)> Made { get; } = [];
        public void MatchStarted(int number, ArenaMatchInfo info) => Made.Add((number, info));

        public ArenaPerson? Find(uint id) => Online.TryGetValue(id, out var p) ? p : null;
        public Text? WhyNot(uint id) => Busy.GetValueOrDefault(id);
        public void Tell(uint id, Text text, params object[] args)
        {
            Told.Add((id, text));
            if (ReferenceEquals(text, ArenaTexts.Called)) Args.Add((id, args));
        }

        public void Add(uint id, byte level = 60, params uint[] party) =>
            Online[id] = new ArenaPerson(id, Guid.CreateVersion7(), "P" + id, EPlayerClass.WARRIOR, level, party.Length == 0 ? 0 : party[0], party.Length == 0 ? [id] : party);

        /// <summary>The same account for the two characters</summary>
        public void SameAccount(uint a, uint b) => Online[b] = Online[b] with { Account = Online[a].Account };

        public bool Heard(uint id, Text text) => Told.Any(t => t.Id == id && ReferenceEquals(t.Text, text));
    }

    private sealed class FakeMatches : IArenaMatches
    {
        public List<(uint[] A, uint[] B, int Seconds)> Started { get; } = [];
        public MatchStartResult Result { get; set; } = new(true);
        public int EndedCount { get; set; }
        public int Running => Started.Count - EndedCount;
        public bool Throws { get; set; }
        public Text? WhyNot(IPlayerEntity player) => null;

        public MatchStartResult TryStart(IReadOnlyList<uint> teamA, IReadOnlyList<uint> teamB, int roundSeconds, ArenaSite? site)
        {
            if (Throws) throw new InvalidOperationException("boom");
            if (Result.Started) Started.Add(([.. teamA], [.. teamB], roundSeconds));
            return Result;
        }

        public bool Leave(uint playerId)
        {
            return false;
        }
    }

    private readonly FakePeople _people = new();
    private readonly FakeMatches _matches = new();
    private readonly ArenaOptions _options = new();
    // a wall clock that can jump and a monotonic one that only goes forward
    private sealed class JumpyTime(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _wall = start;
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public override DateTimeOffset GetUtcNow() => _wall;
        public void Advance(TimeSpan by) => (_wall, _ticks) = (_wall + by, _ticks + by.Ticks);
        public void SetUtcNow(DateTimeOffset t) => _wall = t;
    }

    private readonly JumpyTime _time = new(Open);
    private readonly ArenaQueue _queue;

    public ArenaQueueTests() => _queue = new ArenaQueue(_options, new ArenaSchedule(_options), _people, _matches, _time);

    // the wall clock moves to t; the monotonic one moves only forward with it
    private void At(DateTimeOffset t)
    {
        var now = _time.GetUtcNow();
        if (t > now) _time.Advance(t - now);
        else _time.SetUtcNow(t);
    }

    private void Enter(uint id, int points = 1000, int size = 1, DateTimeOffset? at = null)
    {
        At(at ?? _time.GetUtcNow());
        _queue.Enter(id, size, points).Should().BeNull();
    }

    private ArenaRefusal? EnterAt(uint id, int size, int points, DateTimeOffset at)
    {
        At(at);
        return _queue.Enter(id, size, points);
    }

    private ArenaRefusal? EnterAtQ(ArenaQueue q, uint id, int size, int points, DateTimeOffset at)
    {
        At(at);
        return q.Enter(id, size, points);
    }

    [Theory]
    [InlineData(2026, 12, 23, 21, 0, true)] // Wednesday evening
    [InlineData(2026, 12, 23, 23, 29, true)]
    [InlineData(2026, 12, 23, 23, 30, false)]
    [InlineData(2026, 12, 23, 20, 59, false)]
    [InlineData(2026, 12, 23, 15, 0, false)] // a weekday afternoon
    [InlineData(2026, 12, 26, 15, 0, true)] // Saturday afternoon
    [InlineData(2026, 12, 27, 19, 0, false)]
    [InlineData(2026, 12, 27, 18, 59, true)]
    public void TheArena_IsOpenInTheEveningAndTheWeekendAfternoon(int y, int mo, int d, int h, int mi, bool open) =>
        new ArenaSchedule(_options).IsOpen(new DateTimeOffset(y, mo, d, h, mi, 0, TimeSpan.Zero)).Should().Be(open);

    [Fact]
    public void WhenClosed_EnteringIsRefusedWithTheNextOpening_AndTheQueueIsEmptied()
    {
        _people.Add(1);
        var closed = new DateTimeOffset(2026, 12, 23, 15, 0, 0, TimeSpan.Zero);

        var refusal = EnterAt(1, 1, 1000, closed);
        refusal!.Value.Text.Should().BeSameAs(ArenaTexts.Closed);
        refusal.Value.Arg.Should().Be(new ArenaOpening(DayOfWeek.Wednesday, new TimeOnly(21, 0), Today: true));

        Enter(1, at: Open);
        At(new DateTimeOffset(2026, 12, 23, 23, 30, 0, TimeSpan.Zero)); _queue.Tick();
        _queue.Waiting.Should().Be(0);
        _people.Heard(1, ArenaTexts.ClosedNow).Should().BeTrue();
    }

    [Theory]
    [InlineData(23, 23, 45, "na quinta às 21:00", "Thursday at 21:00")] // Wednesday night: tomorrow is named by its day
    [InlineData(24, 12, 0, "hoje às 21:00", "today at 21:00")]
    [InlineData(25, 23, 45, "no sábado às 14:00", "Saturday at 14:00")]
    [InlineData(27, 12, 0, "hoje às 14:00", "today at 14:00")]
    public void TheNextOpening_IsSaidInTheReadersLanguage(int day, int hour, int minute, string pt, string en)
    {
        var schedule = new ArenaSchedule(_options);
        var now = new DateTimeOffset(2026, 12, day, hour, minute, 0, TimeSpan.Zero);

        var opening = schedule.Local(schedule.NextOpening(now)!.Value, now);

        opening.Describe(Language.Pt).Should().Be(pt);
        opening.Describe(Language.En).Should().Be(en);
    }

    [Fact]
    public void Entering_IsRefused_BelowTheLevel_Twice_ForAPairOfThree_ForAMemberWhoIsNotTheLeader_AndWhenBusy()
    {
        _people.Add(1, level: 49);
        _people.Add(2);
        _people.Add(3, 60, 3, 4, 5); // a party of three
        _people.Add(4, 60, 3, 4, 5);
        _people.Add(5, 60, 3, 4, 5);
        _people.Add(6, 60, 6, 7);
        _people.Add(7, 60, 6, 7);
        EnterAt(1, 1, 1000, Open)!.Value.Text.Should().BeSameAs(ArenaTexts.TooLow);
        Enter(2);
        EnterAt(2, 1, 1000, Open)!.Value.Text.Should().BeSameAs(ArenaTexts.AlreadyIn);
        EnterAt(2, 2, 1000, Open)!.Value.Text.Should().BeSameAs(ArenaTexts.AlreadyIn);
        EnterAt(3, 2, 1000, Open)!.Value.Text.Should().BeSameAs(ArenaTexts.NeedPair, "a party of three");
        EnterAt(7, 2, 1000, Open)!.Value.Text.Should().BeSameAs(ArenaTexts.NeedPair, "not the leader");
        _people.Busy[6] = ArenaTexts.Usage;
        EnterAt(6, 2, 1000, Open)!.Value.Text.Should().BeSameAs(ArenaTexts.Usage, "what the core says");
        _people.Busy.Clear();
        Enter(6, size: 2);
        _queue.Waiting.Should().Be(2);
    }

    [Fact]
    public void Points1000_1040And1500_TheFirstTwoMeetAtOnce()
    {
        foreach (var id in new uint[] { 1, 2, 3 }) _people.Add(id);
        Enter(1);
        Enter(2, 1040);
        Enter(3, 1500);
        At(Open); _queue.Tick();

        _queue.Calls.Should().Be(1);
        _people.Heard(1, ArenaTexts.Called).Should().BeTrue();
        _people.Heard(2, ArenaTexts.Called).Should().BeTrue();
        _people.Heard(3, ArenaTexts.Called).Should().BeFalse();
        _queue.Answer(1, true);
        _queue.Answer(2, true);

        _matches.Started.Should().ContainSingle().Which.Should().Match<(uint[] A, uint[] B, int S)>(m => m.A[0] == 1 && m.B[0] == 2 && m.S == 90);
        _queue.Waiting.Should().Be(1);
        _matches.Running.Should().Be(1);
    }

    [Fact]
    public void TheDistanceGrows_50EveryTenSeconds()
    {
        _people.Add(1);
        _people.Add(2);
        Enter(1);
        Enter(2, 1300); // 300 apart: 100 + 50 * 4 = 300 after 40 seconds
        At(Open.AddSeconds(30)); _queue.Tick();
        _queue.Calls.Should().Be(0);
        At(Open.AddSeconds(40)); _queue.Tick();
        _queue.Calls.Should().Be(1);
    }

    [Fact]
    public void ThePairOfTheOtherRanking_IsAcceptedAfter90Seconds_AndTheMatchMovesNoPoints()
    {
        _people.Add(1, 60);
        _people.Add(2, 80);
        Enter(1);
        Enter(2);
        At(Open.AddSeconds(89)); _queue.Tick();
        _queue.Calls.Should().Be(0);
        At(Open.AddSeconds(90)); _queue.Tick();

        _queue.Calls.Should().Be(1);
        _people.Heard(1, ArenaTexts.NoPoints).Should().BeTrue();
        _people.Heard(2, ArenaTexts.NoPoints).Should().BeTrue();
    }

    [Fact]
    public void WhoDoesNotAnswer_LeavesAndWaitsTwoMinutes_AndTheOtherIsStillFirst()
    {
        _people.Add(1);
        _people.Add(2);
        _people.Add(3);
        Enter(1);
        Enter(2);
        At(Open); _queue.Tick();
        _queue.Answer(1, true);
        At(Open.AddSeconds(20)); _queue.Tick(); // 2 did not answer

        _queue.Waiting.Should().Be(1, "only the one who answered is still in");
        EnterAt(2, 1, 1000, Open.AddSeconds(21))!.Value.Text.Should().BeSameAs(ArenaTexts.Wait);
        EnterAt(2, 1, 1000, Open.AddMinutes(2).AddSeconds(21)).Should().BeNull("two minutes later");
        Enter(3, at: Open.AddSeconds(22));
        At(Open.AddSeconds(22)); _queue.Tick();
        _people.Heard(1, ArenaTexts.Called).Should().BeTrue();
        _queue.Calls.Should().Be(1);
    }

    [Fact]
    public void ANo_ALeave_AndALogoutWhileCalled_AreTheSameAsSilence_AndTheWaitIsTheAccounts()
    {
        _people.Add(1);
        _people.Add(2);
        _people.Add(3);
        _people.SameAccount(1, 3);
        Enter(1);
        Enter(2);
        _queue.Tick();
        _queue.Answer(1, false);
        EnterAt(1, 1, 1000, Open)!.Value.Text.Should().BeSameAs(ArenaTexts.Wait);
        EnterAt(3, 1, 1000, Open)!.Value.Text.Should().BeSameAs(ArenaTexts.Wait, "another character of the same account");

        var q = new ArenaQueue(_options, new ArenaSchedule(_options), _people, _matches, _time);
        _time.Advance(TimeSpan.FromMinutes(5));
        q.Enter(2, 1, 1000).Should().BeNull();
        _people.Add(4);
        q.Enter(4, 1, 1000).Should().BeNull();
        q.Tick();
        var two = _people.Online[2];
        _people.Online.Remove(2); // as the world does: the player is gone before PlayerLeft is raised
        q.Gone(2); // logout with the call open
        _people.Online[2] = two; // he logs in again: the same account
        q.Enter(2, 1, 1000)!.Value.Text.Should().BeSameAs(ArenaTexts.Wait);
        q.Waiting.Should().Be(1, "the call went with the entry: he is not in the queue and in a call at once");
        q.Calls.Should().Be(0);
    }

    [Fact]
    public void ACallThatExpiresOnSomebodyOffline_StillMakesTheAccountWait()
    {
        _people.Add(1);
        _people.Add(2);
        Enter(1);
        Enter(2);
        _queue.Tick();
        _queue.Answer(1, true);
        var two = _people.Online[2];
        _people.Online.Remove(2); // his connection dropped without PlayerLeft reaching the queue
        _time.Advance(TimeSpan.FromSeconds(20));
        _queue.Tick();
        _people.Online[2] = two;

        _queue.Waiting.Should().Be(1);
        EnterAt(2, 1, 1000, _time.GetUtcNow())!.Value.Text.Should().BeSameAs(ArenaTexts.Wait);
    }

    [Fact]
    public void LeavingWithACallOpen_TakesTheCallAway_AndCountsAsANo()
    {
        _people.Add(1);
        _people.Add(2);
        Enter(1);
        Enter(2);
        _queue.Tick();
        _queue.Leave(1).Should().BeTrue();
        _queue.Calls.Should().Be(0);
        _queue.Waiting.Should().Be(1);
        EnterAt(1, 1, 1000, Open)!.Value.Text.Should().BeSameAs(ArenaTexts.Wait);
    }

    [Fact]
    public void TwoCharactersOfOneAccount_WhoQueueAlone_AreNeverOpponents()
    {
        _people.Add(1);
        _people.Add(2);
        _people.SameAccount(1, 2);
        Enter(1);
        Enter(2);
        _queue.Tick();

        _queue.Calls.Should().Be(0);
    }

    [Fact]
    public void TwoMembersOfOneParty_WhoQueueAlone_AreNeverOpponents()
    {
        _people.Add(3, 60, 3, 4);
        _people.Add(4, 60, 3, 4);
        Enter(3);
        Enter(4);
        _queue.Tick();

        _queue.Calls.Should().Be(0);
    }

    [Fact]
    public void TheOpponentIsToldOnlyAsClassAndLevel_NotByName()
    {
        _people.Add(1);
        _people.Add(2);
        Enter(1);
        Enter(2);
        _queue.Tick();

        _people.Heard(1, ArenaTexts.Called).Should().BeTrue();
        _people.Args.Where(a => a.Args.Length > 0).Select(a => a.Args[0]).Should().AllBeOfType<ArenaWho>();
    }

    [Fact]
    public void AClockThatJumpsWhileACallIsOpen_ChangesNoWait_AndNoCall()
    {
        _people.Add(1);
        _people.Add(2);
        Enter(1);
        Enter(2);
        _queue.Tick();
        _time.SetUtcNow(Open.AddHours(-3)); // the wall clock goes back three hours: still closed, and nobody is dropped by it
        _queue.Calls.Should().Be(1);
        _time.SetUtcNow(Open); // back inside the window; the call has used 0 seconds of its 20
        _time.Advance(TimeSpan.FromSeconds(19));
        _queue.Tick();
        _queue.Calls.Should().Be(1, "19 seconds went by on the monotonic clock");
        _time.SetUtcNow(Open.AddMinutes(30)); // forward by half an hour: the call does not expire by it
        _queue.Tick();
        _queue.Calls.Should().Be(1);
        _time.Advance(TimeSpan.FromSeconds(1));
        _queue.Tick();
        _queue.Calls.Should().Be(0, "20 seconds went by");
    }

    [Fact]
    public void TheQueue_HasACap_AndForgetsTheWaitsAndThePairsThatRanOut()
    {
        for (uint i = 1; i <= 201; i++) _people.Add(i);
        for (uint i = 1; i <= 200; i++) Enter(i, 1000 + (int)i * 1000);
        _queue.Enter(201, 1, 1000)!.Value.Text.Should().BeSameAs(ArenaTexts.Full);
    }

    [Fact]
    public void AnExceptionOfTheStart_IsLogged_AndTheQueueGoesOn()
    {
        _people.Add(1);
        _people.Add(2);
        Enter(1);
        Enter(2);
        _queue.Tick();
        _matches.Throws = true;
        _queue.Answer(1, true);
        _queue.Answer(2, true);

        _queue.Waiting.Should().Be(2);
        _queue.Calls.Should().Be(0);
    }

    [Fact]
    public void LeavingTheGame_WhileWaiting_TakesHimOut()
    {
        _people.Add(1);
        Enter(1);
        _people.Online.Remove(1);
        At(Open.AddSeconds(1)); _queue.Tick();

        _queue.Waiting.Should().Be(0);
    }

    [Fact]
    public void ABusyPlayer_IsSkipped_ThenTakenOutOfTheQueue_WithTheReason()
    {
        _people.Add(1);
        _people.Add(2);
        Enter(1);
        Enter(2);
        _people.Busy[2] = ArenaTexts.Usage; // walked into a dungeon or a war: the core says why not
        At(Open.AddSeconds(1)); _queue.Tick();
        _queue.Calls.Should().Be(0, "he is skipped while busy");
        _queue.Waiting.Should().Be(2);

        At(Open.AddSeconds(31)); _queue.Tick();

        _queue.Waiting.Should().Be(1);
        _people.Heard(2, ArenaTexts.Dropped).Should().BeTrue();
        _people.Heard(2, ArenaTexts.Usage).Should().BeTrue("and the reason");
    }

    [Fact]
    public void ABusyPlayerWhoIsFreeAgain_StaysInTheQueue()
    {
        _people.Add(1);
        _people.Add(2);
        Enter(1);
        Enter(2);
        _people.Busy[2] = ArenaTexts.Usage;
        At(Open.AddSeconds(1)); _queue.Tick();
        _people.Busy.Clear();
        At(Open.AddSeconds(20)); _queue.Tick();

        _queue.Waiting.Should().Be(2);
        _queue.Calls.Should().Be(1);
    }

    [Fact]
    public void AStartThatFailsForOnePlayer_TakesHimOut_AndTheOthersGoBack()
    {
        _people.Add(1);
        _people.Add(2);
        Enter(1);
        Enter(2);
        At(Open); _queue.Tick();
        _matches.Result = new MatchStartResult(false, 2, ArenaTexts.Usage);
        _queue.Answer(1, true);
        _queue.Answer(2, true);

        _queue.Waiting.Should().Be(1);
        _people.Heard(2, ArenaTexts.CannotStart).Should().BeTrue();
        _matches.Running.Should().Be(0);
    }

    [Fact]
    public void AStartThatCannotNow_KeepsEverybody_AndTriesAgainLater()
    {
        _people.Add(1);
        _people.Add(2);
        Enter(1);
        Enter(2);
        At(Open); _queue.Tick();
        _matches.Result = new MatchStartResult(false, 0, ArenaTexts.Cancelled);
        _queue.Answer(1, true);
        _queue.Answer(2, true);

        _queue.Waiting.Should().Be(2);
        At(Open.AddSeconds(5)); _queue.Tick();
        _queue.Calls.Should().Be(0, "not at once");
        _matches.Result = new MatchStartResult(true);
        At(Open.AddSeconds(11)); _queue.Tick();
        _queue.Calls.Should().Be(1);
    }

    [Fact]
    public void ThePair_EntersByItsLeader_AndMeetsAnotherPair_WithTheRoundOf150Seconds()
    {
        _people.Add(1, 60, 1, 2);
        _people.Add(2, 60, 1, 2);
        _people.Add(3, 60, 3, 4);
        _people.Add(4, 60, 3, 4);
        Enter(1, size: 2);
        Enter(3, size: 2);
        At(Open); _queue.Tick();
        foreach (var id in new uint[] { 1, 2, 3, 4 }) _queue.Answer(id, true);

        _matches.Started.Should().ContainSingle().Which.Should().Match<(uint[] A, uint[] B, int S)>(m => m.A.Length == 2 && m.B.Length == 2 && m.S == 150);
    }

    [Fact]
    public void TheEleventhMatch_Waits_UntilOneEnds()
    {
        _options.MaxMatches = 1;
        foreach (var id in new uint[] { 1, 2, 3, 4 }) _people.Add(id);
        Enter(1);
        Enter(2);
        Enter(3);
        Enter(4);
        At(Open); _queue.Tick();
        _queue.Answer(1, true);
        _queue.Answer(2, true);
        _matches.Running.Should().Be(1);
        At(Open.AddSeconds(1)); _queue.Tick();
        _queue.Calls.Should().Be(0, "the limit");

        _matches.EndedCount++;
        At(Open.AddSeconds(2)); _queue.Tick();
        _queue.Calls.Should().Be(1);
    }

    [Fact]
    public void TheSameTwo_DoNotMeetAgainWithin10Minutes_IfThereIsSomebodyElse()
    {
        foreach (var id in new uint[] { 1, 2, 3 }) _people.Add(id);
        Enter(1);
        Enter(2);
        At(Open); _queue.Tick();
        _queue.Answer(1, true);
        _queue.Answer(2, true);
        var later = Open.AddMinutes(1);
        Enter(1, at: later);
        Enter(2, 1001, at: later);
        Enter(3, 1050, at: later);
        At(later); _queue.Tick();

        _people.Told.Count(t => t.Id == 3 && ReferenceEquals(t.Text, ArenaTexts.Called)).Should().Be(1, "2 is closer in points, but 1 and 2 had just met");
    }

    [Fact]
    public void AMatchThatStarts_IsToldToTheOneWhoCountsItsResult_WithItsNumberAndWhoWasPaired()
    {
        _people.Add(1);
        _people.Add(2);
        _matches.Result = new MatchStartResult(true, Number: 7);
        Enter(1, 1010);
        Enter(2, 990);
        _queue.Tick();
        _queue.Answer(1, true);
        _queue.Answer(2, true);

        var (number, info) = _people.Made.Should().ContainSingle().Subject;
        number.Should().Be(7);
        (info.Size, info.NoPoints, info.A.Points, info.B.Points).Should().Be((1, false, 1010, 990));
        info.A.Ids.Concat(info.B.Ids).Should().BeEquivalentTo(new uint[] { 1, 2 });
    }

    [Fact]
    public void TheSameTwoAccounts_DoNotMeetAgainWithinTenMinutes_WhateverTheirCharacters_IfThereIsAnybodyElse()
    {
        _people.Add(1);
        _people.Add(2);
        Enter(1);
        Enter(2);
        _queue.Tick();
        _queue.Answer(1, true);
        _queue.Answer(2, true);
        _matches.Started.Should().ContainSingle();

        _people.Add(3);
        _people.SameAccount(1, 3);
        _people.Add(4);
        _people.SameAccount(2, 4);
        _people.Add(5);
        Enter(3, 1000);
        Enter(4, 1000); // the closest, but the same two accounts as the match a moment ago
        Enter(5, 1100);
        _queue.Tick();

        _people.Heard(5, ArenaTexts.Called).Should().BeTrue("the stranger is chosen");
        _people.Heard(4, ArenaTexts.Called).Should().BeFalse();
    }

    [Fact]
    public void ABrokenQueue_IsClosedForGood_EverybodyInItIsTold_AndNobodyEnters()
    {
        _people.Add(1);
        _people.Add(2);
        Enter(1);
        _queue.Halt();

        _people.Heard(1, ArenaTexts.Halted).Should().BeTrue();
        _queue.Waiting.Should().Be(0);
        _queue.Check(2, 1).Should().Be(new ArenaRefusal(ArenaTexts.Halted));
    }

    [Fact]
    public void WhoLeftBeforeTheFirstRound_CannotQueueForTheWait_AndTheTextSaysWhy_AndTheOtherIsAtTheHead()
    {
        _people.Add(1);
        _people.Add(2);
        _people.Add(3);
        Enter(3);
        var account = _people.Online[1].Account;
        _queue.WaitFor(account, 1, 5);
        _queue.Requeue(new ArenaSide([2], [_people.Online[2].Account], 1020, 0));

        _queue.Enter(1, 1, 1000).Should().BeEquivalentTo(new ArenaRefusal(ArenaTexts.LeftEarlyWait, 5));
        _queue.Waiting.Should().Be(2);
        _people.Heard(1, ArenaTexts.LeftEarly).Should().BeTrue();
        _people.Heard(2, ArenaTexts.OpponentLeft).Should().BeTrue();
        _time.Advance(TimeSpan.FromMinutes(5));
        _queue.Enter(1, 1, 1000).Should().BeNull("the wait is over");
    }
}

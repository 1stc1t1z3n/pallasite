using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Features;
using Pallasite.Features.Arena;

namespace Game.Tests;

/// <summary>The queue of the arena (docs/design/arenas.md, sections 2 and 4), with a false clock and a false world</summary>
public class ArenaQueueTests
{
    // Wednesday 23 December 2026, 21:30 in Lisbon (winter: UTC): inside the evening window
    private static readonly DateTimeOffset Open = new(2026, 12, 23, 21, 30, 0, TimeSpan.Zero);

    private sealed class FakePeople : IArenaPeople
    {
        public Dictionary<uint, ArenaPerson> Online { get; } = [];
        public Dictionary<uint, Text> Busy { get; } = [];
        public List<(uint Id, Text Text)> Told { get; } = [];

        public ArenaPerson? Find(uint id) => Online.TryGetValue(id, out var p) ? p : null;
        public Text? WhyNot(uint id) => Busy.GetValueOrDefault(id);
        public void Tell(uint id, Text text, params object[] args) => Told.Add((id, text));

        public void Add(uint id, byte level = 60, params uint[] party) =>
            Online[id] = new ArenaPerson(id, "P" + id, level, party.Length == 0 ? 0 : party[0], party.Length == 0 ? [id] : party);

        public bool Heard(uint id, Text text) => Told.Any(t => t.Id == id && ReferenceEquals(t.Text, text));
    }

    private sealed class FakeMatches : IArenaMatches
    {
        public List<(uint[] A, uint[] B, int Seconds)> Started { get; } = [];
        public MatchStartResult Result { get; set; } = new(true);

        public MatchStartResult TryStart(IReadOnlyList<uint> teamA, IReadOnlyList<uint> teamB, int roundSeconds)
        {
            if (Result.Started) Started.Add(([.. teamA], [.. teamB], roundSeconds));
            return Result;
        }

        public void Leave(uint playerId)
        {
        }
    }

    private readonly FakePeople _people = new();
    private readonly FakeMatches _matches = new();
    private readonly ArenaOptions _options = new();
    private readonly ArenaQueue _queue;

    public ArenaQueueTests() => _queue = new ArenaQueue(_options, new ArenaSchedule(_options), _people, _matches);

    private void Enter(uint id, int points = 1000, int size = 1, DateTimeOffset? at = null) =>
        _queue.Enter(id, size, points, at ?? Open).Should().BeNull();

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

        var refusal = _queue.Enter(1, 1, 1000, closed);
        refusal!.Value.Text.Should().BeSameAs(ArenaTexts.Closed);
        refusal.Value.Arg.Should().Be("Wed 21:00");

        Enter(1);
        _queue.Tick(new DateTimeOffset(2026, 12, 23, 23, 30, 0, TimeSpan.Zero));
        _queue.Waiting.Should().Be(0);
        _people.Heard(1, ArenaTexts.ClosedNow).Should().BeTrue();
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
        _queue.Enter(1, 1, 1000, Open)!.Value.Text.Should().BeSameAs(ArenaTexts.TooLow);
        Enter(2);
        _queue.Enter(2, 1, 1000, Open)!.Value.Text.Should().BeSameAs(ArenaTexts.AlreadyIn);
        _queue.Enter(2, 2, 1000, Open)!.Value.Text.Should().BeSameAs(ArenaTexts.AlreadyIn);
        _queue.Enter(3, 2, 1000, Open)!.Value.Text.Should().BeSameAs(ArenaTexts.NeedPair, "a party of three");
        _queue.Enter(7, 2, 1000, Open)!.Value.Text.Should().BeSameAs(ArenaTexts.NeedPair, "not the leader");
        _people.Busy[6] = ArenaTexts.Usage;
        _queue.Enter(6, 2, 1000, Open)!.Value.Text.Should().BeSameAs(ArenaTexts.Usage, "what the core says");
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
        _queue.Tick(Open);

        _queue.Calls.Should().Be(1);
        _people.Heard(1, ArenaTexts.Called).Should().BeTrue();
        _people.Heard(2, ArenaTexts.Called).Should().BeTrue();
        _people.Heard(3, ArenaTexts.Called).Should().BeFalse();
        _queue.Answer(1, true, Open);
        _queue.Answer(2, true, Open);

        _matches.Started.Should().ContainSingle().Which.Should().Match<(uint[] A, uint[] B, int S)>(m => m.A[0] == 1 && m.B[0] == 2 && m.S == 90);
        _queue.Waiting.Should().Be(1);
        _queue.Running.Should().Be(1);
    }

    [Fact]
    public void TheDistanceGrows_50EveryTenSeconds()
    {
        _people.Add(1);
        _people.Add(2);
        Enter(1);
        Enter(2, 1300); // 300 apart: 100 + 50 * 4 = 300 after 40 seconds
        _queue.Tick(Open.AddSeconds(30));
        _queue.Calls.Should().Be(0);
        _queue.Tick(Open.AddSeconds(40));
        _queue.Calls.Should().Be(1);
    }

    [Fact]
    public void ThePairOfTheOtherRanking_IsAcceptedAfter90Seconds_AndTheMatchMovesNoPoints()
    {
        _people.Add(1, 60);
        _people.Add(2, 80);
        Enter(1);
        Enter(2);
        _queue.Tick(Open.AddSeconds(89));
        _queue.Calls.Should().Be(0);
        _queue.Tick(Open.AddSeconds(90));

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
        _queue.Tick(Open);
        _queue.Answer(1, true, Open);
        _queue.Tick(Open.AddSeconds(20)); // 2 did not answer

        _queue.Waiting.Should().Be(1, "only the one who answered is still in");
        _queue.Enter(2, 1, 1000, Open.AddSeconds(21))!.Value.Text.Should().BeSameAs(ArenaTexts.Wait);
        _queue.Enter(2, 1, 1000, Open.AddMinutes(2).AddSeconds(21)).Should().BeNull("two minutes later");
        Enter(3, at: Open.AddSeconds(22));
        _queue.Tick(Open.AddSeconds(22));
        _people.Heard(1, ArenaTexts.Called).Should().BeTrue();
        _queue.Calls.Should().Be(1);
    }

    [Fact]
    public void ANo_IsTheSameAsSilence_ButLeavingTheGameWhileCalledDoesNotPunish()
    {
        _people.Add(1);
        _people.Add(2);
        Enter(1);
        Enter(2);
        _queue.Tick(Open);
        _queue.Answer(1, false, Open);
        _queue.Enter(1, 1, 1000, Open)!.Value.Text.Should().BeSameAs(ArenaTexts.Wait);

        var q = new ArenaQueue(_options, new ArenaSchedule(_options), _people, _matches);
        q.Enter(1, 1, 1000, Open.AddMinutes(5));
        q.Enter(2, 1, 1000, Open.AddMinutes(5));
        q.Tick(Open.AddMinutes(5));
        q.Gone(1, Open.AddMinutes(5));
        q.Enter(1, 1, 1000, Open.AddMinutes(5)).Should().BeNull("he came back at once: no wait for who left the game");
        q.Waiting.Should().Be(2);
    }

    [Fact]
    public void LeavingTheGame_WhileWaiting_TakesHimOut()
    {
        _people.Add(1);
        Enter(1);
        _people.Online.Remove(1);
        _queue.Tick(Open.AddSeconds(1));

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
        _queue.Tick(Open.AddSeconds(1));
        _queue.Calls.Should().Be(0, "he is skipped while busy");
        _queue.Waiting.Should().Be(2);

        _queue.Tick(Open.AddSeconds(31));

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
        _queue.Tick(Open.AddSeconds(1));
        _people.Busy.Clear();
        _queue.Tick(Open.AddSeconds(20));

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
        _queue.Tick(Open);
        _matches.Result = new MatchStartResult(false, 2, ArenaTexts.Usage);
        _queue.Answer(1, true, Open);
        _queue.Answer(2, true, Open);

        _queue.Waiting.Should().Be(1);
        _people.Heard(2, ArenaTexts.CannotStart).Should().BeTrue();
        _queue.Running.Should().Be(0);
    }

    [Fact]
    public void AStartThatCannotNow_KeepsEverybody_AndTriesAgainLater()
    {
        _people.Add(1);
        _people.Add(2);
        Enter(1);
        Enter(2);
        _queue.Tick(Open);
        _matches.Result = new MatchStartResult(false, 0, ArenaTexts.Cancelled);
        _queue.Answer(1, true, Open);
        _queue.Answer(2, true, Open);

        _queue.Waiting.Should().Be(2);
        _queue.Tick(Open.AddSeconds(5));
        _queue.Calls.Should().Be(0, "not at once");
        _matches.Result = new MatchStartResult(true);
        _queue.Tick(Open.AddSeconds(11));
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
        _queue.Tick(Open);
        foreach (var id in new uint[] { 1, 2, 3, 4 }) _queue.Answer(id, true, Open);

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
        _queue.Tick(Open);
        _queue.Answer(1, true, Open);
        _queue.Answer(2, true, Open);
        _queue.Running.Should().Be(1);
        _queue.Tick(Open.AddSeconds(1));
        _queue.Calls.Should().Be(0, "the limit");

        _queue.Ended();
        _queue.Tick(Open.AddSeconds(2));
        _queue.Calls.Should().Be(1);
    }

    [Fact]
    public void TheSameTwo_DoNotMeetAgainWithin10Minutes_IfThereIsSomebodyElse()
    {
        foreach (var id in new uint[] { 1, 2, 3 }) _people.Add(id);
        Enter(1);
        Enter(2);
        _queue.Tick(Open);
        _queue.Answer(1, true, Open);
        _queue.Answer(2, true, Open);
        var later = Open.AddMinutes(1);
        Enter(1, at: later);
        Enter(2, 1001, at: later);
        Enter(3, 1050, at: later);
        _queue.Tick(later);

        _people.Told.Count(t => t.Id == 3 && ReferenceEquals(t.Text, ArenaTexts.Called)).Should().Be(1, "2 is closer in points, but 1 and 2 had just met");
    }
}

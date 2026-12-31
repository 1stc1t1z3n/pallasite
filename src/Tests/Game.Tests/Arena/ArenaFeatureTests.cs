using AwesomeAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite.API.Features;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.World;
using Pallasite.Features.Arena;

namespace Game.Tests;

/// <summary>The arena feature itself (AR-07): what it remembers, what it forgets, and when it closes the queue. Fakes for the world and the table</summary>
public class ArenaFeatureTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 23, 21, 30, 0, TimeSpan.Zero));
    private readonly IScores _scores = Substitute.For<IScores>();
    private readonly IArenaMatches _matches = Substitute.For<IArenaMatches>();
    private readonly IWorld _world = Substitute.For<IWorld>();
    private readonly IPartyManager _parties = Substitute.For<IPartyManager>();
    private readonly Arena _arena;
    private Action _everySecond = () => { };

    public ArenaFeatureTests()
    {
        var timers = Substitute.For<IGameTimers>();
        timers.Every(Arg.Any<TimeSpan>(), Arg.Do<Action>(a => _everySecond = a)).Returns(Substitute.For<IDisposable>());
        var options = new ArenaOptions { Season = { Open = true } };
        _world.GetPlayerByPid(Arg.Any<uint>()).Returns((IPlayerEntity?)null);
        _parties.GetPartyByMemberId(Arg.Any<uint>()).Returns((PartyData?)null);
        _scores.GetAsync(Arg.Any<uint>(), Arg.Any<CancellationToken>()).Returns(new Dictionary<string, int>());
        _arena = new Arena(Options.Create(options), timers, _world, _parties, _matches, _scores, _time, NullLogger<Arena>.Instance);
    }

    private void Online(params uint[] ids)
    {
        foreach (var id in ids)
        {
            var p = Substitute.For<IPlayerEntity>();
            p.Name.Returns("P" + id);
            p.Player.Returns(new Pallasite.API.Core.Models.PlayerData { Id = id, Level = 60, AccountId = Guid.CreateVersion7() });
            _world.GetPlayerByPid(id).Returns(p);
        }
    }

    private static ArenaMatchInfo Info() => new(1, false, new ArenaSide([1], [Guid.CreateVersion7()], 1000, 0), new ArenaSide([2], [Guid.CreateVersion7()], 1000, 0));

    private static MatchEnded Ended(int number) => new(number, [[1], [2]], 0, 2, [2, 0], [], false, true);

    [Fact]
    public void ThreeMatchesThatNeverEnded_CloseTheQueue_AndAnEndedOneIsNotOne()
    {
        for (var n = 1; n <= 3; n++) _arena.MatchStarted(n, Info());
        _arena.On(Ended(3)); // a result came: it is not stuck
        _time.Advance(TimeSpan.FromMinutes(11));
        _everySecond();
        _arena.Queue.Check(1, 1).Should().NotBe(new ArenaRefusal(ArenaTexts.Halted), "two are stuck, not three");

        _arena.MatchStarted(4, Info());
        _time.Advance(TimeSpan.FromMinutes(11));
        _everySecond();
        _arena.Queue.Check(1, 1).Should().Be(new ArenaRefusal(ArenaTexts.Halted));
    }

    [Fact]
    public async Task MeIsReadOncePerHalfMinute_ForEachPlayerAsync()
    {
        Online(1, 2);
        await _arena.MeAsync(1);
        await _arena.MeAsync(1);
        await _arena.MeAsync(2);
        await _scores.Received(2).GetAsync(Arg.Any<uint>(), Arg.Any<CancellationToken>());

        _time.Advance(TimeSpan.FromSeconds(31));
        await _arena.MeAsync(1);
        await _scores.Received(3).GetAsync(Arg.Any<uint>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AfterAMatchTheRememberedPointsGo_AndTheNextReadSeesTheNewOnesAsync()
    {
        Online(1, 2);
        var write = new TaskCompletionSource<bool>();
        _scores.AddAsync(Arg.Any<IReadOnlyCollection<ScoreChange>>(), Arg.Any<IReadOnlyCollection<ScoreEntry>>(), Arg.Any<CancellationToken>()).Returns(write.Task);
        await _arena.MeAsync(1);
        _arena.MatchStarted(1, Info());
        _arena.On(Ended(1));

        await _arena.MeAsync(1); // while the points are written: read, not remembered
        await _arena.MeAsync(1);
        await _scores.Received(3).GetAsync(Arg.Any<uint>(), Arg.Any<CancellationToken>());

        write.SetResult(true);
        await _arena.MeAsync(1);
        await _arena.MeAsync(1);
        await _scores.Received(4).GetAsync(Arg.Any<uint>(), Arg.Any<CancellationToken>()); // one read after the write, then remembered
    }

    [Fact]
    public async Task OneReadAtATime_ForAListThatExpired_AndTheOthersWaitForItAsync()
    {
        // the arena runs on the tick alone: one at a time here too, also after the await
        var tick = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;
        Online(1, 2, 3);
        var read = new TaskCompletionSource<IReadOnlyList<ScoreLine>>();
        _scores.TopAsync(Arg.Any<ScoreQuery>(), Arg.Any<CancellationToken>()).Returns(read.Task);

        var first = await Task.Factory.StartNew(() => _arena.TopAsync(1, 1), CancellationToken.None, TaskCreationOptions.None, tick);
        var second = await Task.Factory.StartNew(() => _arena.TopAsync(2, 1), CancellationToken.None, TaskCreationOptions.None, tick);
        await _scores.Received(1).TopAsync(Arg.Any<ScoreQuery>(), Arg.Any<CancellationToken>());

        read.SetResult([new ScoreLine(1, 9, "Ana", 60, 1100)]);
        await Task.WhenAll(first, second);
        await _arena.TopAsync(3, 1);
        await _scores.Received(1).TopAsync(Arg.Any<ScoreQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AListReadBeforeTheEndOfAMatchsWrite_IsNotKeptAfterItAsync()
    {
        Online(1, 2);
        var write = new TaskCompletionSource<bool>();
        _scores.AddAsync(Arg.Any<IReadOnlyCollection<ScoreChange>>(), Arg.Any<IReadOnlyCollection<ScoreEntry>>(), Arg.Any<CancellationToken>()).Returns(write.Task);
        _scores.TopAsync(Arg.Any<ScoreQuery>(), Arg.Any<CancellationToken>()).Returns([]);

        await _arena.TopAsync(1, 1); // kept, before any match
        _arena.MatchStarted(1, Info());
        _arena.On(Ended(1));
        _time.Advance(TimeSpan.FromSeconds(31));
        await _arena.TopAsync(1, 1); // while the points are written: read, not kept
        await _arena.TopAsync(1, 1);
        await _scores.Received(3).TopAsync(Arg.Any<ScoreQuery>(), Arg.Any<CancellationToken>());

        write.SetResult(true);
        await _arena.TopAsync(1, 1);
        await _arena.TopAsync(1, 1);
        await _scores.Received(4).TopAsync(Arg.Any<ScoreQuery>(), Arg.Any<CancellationToken>()); // one read after the write, then kept
    }

    [Fact]
    public async Task AKeptList_GoesWhenTheWriteOfAMatchEndsAsync()
    {
        Online(1, 2);
        _scores.TopAsync(Arg.Any<ScoreQuery>(), Arg.Any<CancellationToken>()).Returns([]);
        _scores.AddAsync(Arg.Any<IReadOnlyCollection<ScoreChange>>(), Arg.Any<IReadOnlyCollection<ScoreEntry>>(), Arg.Any<CancellationToken>()).Returns(true);
        await _arena.TopAsync(1, 1);
        _arena.MatchStarted(1, Info());
        _arena.On(Ended(1));

        await _arena.TopAsync(1, 1);
        await _scores.Received(2).TopAsync(Arg.Any<ScoreQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AReadThatAWholeWritePassed_IsNotKeptAsync()
    {
        // the arena runs on the tick alone: one at a time here too, also after the await
        var tick = new ConcurrentExclusiveSchedulerPair().ExclusiveScheduler;
        Online(1, 2);
        var read = new TaskCompletionSource<IReadOnlyList<ScoreLine>>();
        _scores.TopAsync(Arg.Any<ScoreQuery>(), Arg.Any<CancellationToken>()).Returns(read.Task, Task.FromResult<IReadOnlyList<ScoreLine>>([]));
        _scores.AddAsync(Arg.Any<IReadOnlyCollection<ScoreChange>>(), Arg.Any<IReadOnlyCollection<ScoreEntry>>(), Arg.Any<CancellationToken>()).Returns(true);

        var before = await Task.Factory.StartNew(() => _arena.TopAsync(1, 1), CancellationToken.None, TaskCreationOptions.None, tick);
        await Task.Factory.StartNew(() =>
        {
            _arena.MatchStarted(1, Info());
            _arena.On(Ended(1));
        }, CancellationToken.None, TaskCreationOptions.None, tick);
        read.SetResult([]);
        await before;

        await _arena.TopAsync(1, 1);
        await _scores.Received(2).TopAsync(Arg.Any<ScoreQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void WhoLeavesTheGame_IsForgottenByTheResultKept_AndLeavingAfterTheResultIsNotADefeat()
    {
        _matches.Leave(1).Returns(true);
        _arena.MatchStarted(1, Info());
        _arena.On(Ended(1));
        _arena.GiveUp(1, out var over).Should().BeTrue();
        over.Should().BeTrue("the result stands");

        _arena.On(new PlayerLeft(1, "P1"));
        _arena.GiveUp(1, out over);
        over.Should().BeFalse("a character who left the game is forgotten");
    }

    [Fact]
    public void TheResultState_KeepsTheFinalScore_OfTheLastRoundPlayed()
    {
        var told = new List<Pallasite.API.Packets.Notice>();
        Online(1);
        var player = _world.GetPlayerByPid(1)!;
        player.NoticesAsked.Returns(true);
        var connection = Substitute.For<Pallasite.API.IGameConnection>();
        connection.When(c => c.Send(Arg.Any<Pallasite.API.Packets.Notice>())).Do(c => told.Add(c.Arg<Pallasite.API.Packets.Notice>()));
        player.Connection.Returns(connection);

        _arena.MatchStarted(1, Info());
        _matches.ViewOf(1).Returns(new ArenaMatchView(2, 1, 0, 3, false));
        _everySecond();
        told.Last().Payload.ToArray()[0].Should().Be(3, "in the match, round 2 and 1 to 0");

        _matches.ViewOf(1).Returns((ArenaMatchView?)null); // the result is heard: the match is gone from the table
        _arena.On(Ended(1)); // 2 to 0 in two rounds
        _everySecond();

        var result = told.Last().Payload.ToArray();
        result[0].Should().Be(4);
        (result[10], result[11], result[12], result[13]).Should().Be(((byte)2, (byte)2, (byte)0, (byte)3), "round 2, 2 : 0, of at most 3 rounds");
    }
}

using AwesomeAssertions;
using Pallasite.Game.Matches;

namespace Game.Tests;

/// <summary>AR-03, the part that needs no copy: the states, the clock, the rounds, the ways out and the one end (docs/design/combat/arenas.md, section 2)</summary>
public class MatchManagerTests
{
    private sealed class FakeHost : IMatchHost
    {
        public Dictionary<uint, MatchFighter> Fighters { get; } = [];
        public List<MatchResult> Results { get; } = [];
        public List<uint> Released { get; } = [];
        public List<bool> Announced { get; } = [];
        public int Prepared, PrepareFails;
        public bool ThrowOnEnd;
        public int ReleaseFailures; // the first calls of Release that throw

        public MatchFighter Fighter(uint id) => Fighters.GetValueOrDefault(id);
        public void PrepareRound(Match match)
        {
            if (match.Number == PrepareFails) throw new InvalidOperationException("prepare");
            Prepared++;
        }
        public void Announce(Match match, bool on) => Announced.Add(on);
        public void Countdown(Match match, int seconds) { }

        public void Release(Match match, uint id)
        {
            if (ReleaseFailures-- > 0) throw new InvalidOperationException("release");
            Released.Add(id);
        }

        public void Ended(MatchResult result)
        {
            Results.Add(result);
            if (ThrowOnEnd) throw new InvalidOperationException("end");
        }

        public void Set(uint id, bool present = true, bool standing = true, long health = 100) => Fighters[id] = new(present, standing, health, 100);
    }

    private sealed class Rig
    {
        public readonly FakeHost Host = new();
        public readonly MatchRegistry Registry = new();
        public readonly MatchManager Manager;
        public readonly Match Match;
        public TimeSpan Now;

        public Rig(uint[]? a = null, uint[]? b = null, MatchSettings? settings = null, bool arrive = true)
        {
            a ??= [1];
            b ??= [2];
            Manager = new MatchManager(Registry, Host, settings);
            Match = new Match(1, a, b);
            foreach (var id in a.Concat(b)) Host.Set(id, present: arrive);
            Manager.Start(Match, Now).Should().BeTrue();
        }

        /// <summary>Whole seconds, one tick each</summary>
        public void Run(int seconds)
        {
            for (var i = 0; i < seconds; i++) Manager.Update(Now += TimeSpan.FromSeconds(1));
        }

        public void ToRound()
        {
            Manager.Update(Now);
            Match.State.Should().Be(MatchState.Countdown);
            Run(10);
            Match.State.Should().Be(MatchState.Round);
        }

        public void Dies(uint id) => Host.Set(id, standing: false, health: 0);

        /// <summary>The round of the first team: the other dies, the next countdown runs</summary>
        public void Wins(uint winner, uint loser)
        {
            Dies(loser);
            Run(1);
            Host.Set(loser); // stood up for the next round
            Host.Set(winner);
        }
    }

    [Fact]
    public void TwoToZero_TheFirstTeamWins_AndTheResultGoesOutOnce()
    {
        var r = new Rig();
        r.ToRound();
        r.Wins(1, 2);
        r.Match.State.Should().Be(MatchState.Countdown);
        r.Host.Prepared.Should().Be(2, "each round is prepared");
        r.Run(10);
        r.Wins(1, 2);

        r.Match.State.Should().Be(MatchState.Ended);
        r.Host.Results.Should().ContainSingle().Which.Should().Match<MatchResult>(x => x.Winner == 0 && x.Rounds == 2 && x.Wins[0] == 2 && x.Wins[1] == 0);
        r.Run(15);
        r.Match.State.Should().Be(MatchState.Closed);
        r.Host.Results.Should().HaveCount(1);
        r.Host.Released.Should().BeEquivalentTo([1u, 2u]);
        r.Registry.Of(1).Should().BeNull();
        r.Manager.Count.Should().Be(0);
    }

    [Fact]
    public void TwoToOne_TheSecondTeamWinsInTheThirdRound()
    {
        var r = new Rig();
        r.ToRound();
        r.Wins(1, 2);
        r.Run(10);
        r.Wins(2, 1);
        r.Run(10);
        r.Wins(2, 1);

        r.Host.Results.Should().ContainSingle().Which.Winner.Should().Be(1);
    }

    [Fact]
    public void OneToOne_AndADrawInTheThird_IsNoWinner_AndThreeDrawsToo()
    {
        var r = new Rig();
        r.ToRound();
        r.Wins(1, 2);
        r.Run(10);
        r.Wins(2, 1);
        r.Run(10);
        r.Run(90); // the third round: equal life, nobody
        r.Host.Results.Should().ContainSingle().Which.Should().Match<MatchResult>(x => x.Winner == -1 && x.Rounds == 3);

        var d = new Rig();
        d.ToRound();
        for (var i = 0; i < 3; i++)
        {
            d.Run(90);
            if (i < 2) d.Run(10);
        }

        d.Host.Results.Should().ContainSingle().Which.Should().Match<MatchResult>(x => x.Winner == -1 && x.Wins[0] == 0 && x.Wins[1] == 0);
    }

    [Fact]
    public void BothDieInTheSameTick_NobodyWinsTheRound()
    {
        var r = new Rig();
        r.ToRound();
        r.Dies(1);
        r.Dies(2);
        r.Run(1);

        r.Match.Wins.Should().Equal(0, 0);
        r.Match.State.Should().Be(MatchState.Countdown);
    }

    [Fact]
    public void TheTimeEnds_TheTeamWithMoreLifeInPercentWins()
    {
        var r = new Rig();
        r.ToRound();
        r.Host.Set(1, health: 40);
        r.Host.Set(2, health: 41);
        r.Run(89);
        r.Match.Wins.Should().Equal(0, 0);
        r.Run(1);

        r.Match.Wins.Should().Equal(0, 1);
    }

    [Fact]
    public void TheLifeOfAPair_IsAddedInPercentOfTheWholeMaximum()
    {
        var r = new Rig([1, 3], [2, 4]);
        r.ToRound();
        r.Host.Set(1, health: 100);
        r.Dies(3); // 100 of 200 for the first pair
        r.Host.Set(2, health: 60);
        r.Host.Set(4, health: 60); // 120 of 200 for the second
        r.Run(90);

        r.Match.Wins.Should().Equal(0, 1);
    }

    [Fact]
    public void TheLastOneAliveDiesOfPoisonAfterTheOpponentDied_TheRoundWasAlreadyHis()
    {
        var r = new Rig();
        r.ToRound();
        r.Dies(2);
        r.Run(1);
        r.Dies(1); // one tick later: the countdown of the next round is running

        r.Match.Wins.Should().Equal(1, 0);
    }

    [Fact]
    public void APairThatLosesOne_CanStillWinTheRound_AndTheMatch()
    {
        var r = new Rig([1, 3], [2]);
        r.ToRound();
        r.Dies(1);
        r.Run(5);
        r.Match.State.Should().Be(MatchState.Round, "the partner is standing");
        r.Dies(2);
        r.Run(1);

        r.Match.Wins.Should().Equal(1, 0);
    }

    [Fact]
    public void Announced_WhenARoundBegins_AndTakenBackWhenItEnds()
    {
        var r = new Rig();
        r.ToRound();
        r.Host.Announced.Should().Equal(true);
        r.Dies(2);
        r.Run(1);

        r.Host.Announced.Should().Equal(true, false);
    }

    [Theory]
    [InlineData("before")]
    [InlineData("countdown")]
    [InlineData("round")]
    public void Leaving_BeforeTheFirstRound_InTheCountdown_AndInTheMiddle_IsALoss_AndReleasesHim(string when)
    {
        var r = new Rig(arrive: false);
        r.Host.Set(1);
        r.Host.Set(2);
        r.Manager.Update(r.Now); // both came: the countdown
        if (when == "round") r.Run(10);
        else if (when == "before") r.Manager.Update(r.Now);
        r.Host.Fighters[1] = default; // the connection is lost
        r.Run(1);

        r.Host.Results.Should().ContainSingle().Which.Winner.Should().Be(1);
        r.Host.Released.Should().Contain(1u);
        r.Registry.Of(1).Should().BeNull();
    }

    [Fact]
    public void Leaving_InTheTenSecondsOfTheResult_DoesNotCount_AndAfterwardsNeither()
    {
        var r = new Rig();
        r.ToRound();
        r.Wins(1, 2);
        r.Run(10);
        r.Wins(1, 2); // ended: 1 won
        r.Manager.Leave(1, r.Now); // the winner leaves while reading the result

        r.Host.Results.Should().ContainSingle().Which.Winner.Should().Be(0);
        r.Run(15);
        r.Host.Results.Should().HaveCount(1);
        r.Host.Released.Should().BeEquivalentTo([1u, 2u]);
    }

    [Fact]
    public void ThePartnerGoesOnAlone_AndNobodyLeftIsALoss()
    {
        var r = new Rig([1, 3], [2]);
        r.ToRound();
        r.Manager.Leave(1, r.Now);
        r.Match.State.Should().Be(MatchState.Round);
        r.Manager.Leave(3, r.Now);

        r.Match.State.Should().Be(MatchState.Ended);
        r.Host.Results.Single().Winner.Should().Be(1);
        r.Host.Announced.Should().Equal(true, false);
    }

    [Fact]
    public void ATeamNeverArrives_TheOtherWins_AndNobodyArrives_NobodyDoes()
    {
        var r = new Rig(arrive: false);
        r.Host.Set(2);
        r.Run(60);
        r.Host.Results.Should().ContainSingle().Which.Winner.Should().Be(1);

        var n = new Rig(arrive: false);
        n.Run(60);
        n.Host.Results.Should().ContainSingle().Which.Winner.Should().Be(-1);
        n.Registry.Of(1).Should().BeNull();
    }

    [Fact]
    public void OnePartnerLate_TheMatchStartsWithThoseWhoCame()
    {
        var r = new Rig([1, 3], [2], arrive: true);
        r.Host.Set(3, present: false);
        r.Run(59);
        r.Match.State.Should().Be(MatchState.Waiting);
        r.Run(2);

        r.Match.State.Should().Be(MatchState.Countdown);
        r.Match.Left.Should().Contain(3u);
    }

    [Fact]
    public void BothTeamsGone_ItEndsAtOnce_WithNoWinner()
    {
        var r = new Rig();
        r.ToRound();
        r.Host.Fighters[1] = default;
        r.Host.Fighters[2] = default;
        r.Run(1);

        r.Host.Results.Should().ContainSingle().Which.Winner.Should().Be(-1);
        r.Host.Released.Should().BeEquivalentTo([1u, 2u]);
    }

    [Fact]
    public void TheServerStops_EveryMatchEnds_NoWinner_AndEverybodyIsFreed()
    {
        var r = new Rig();
        r.ToRound();
        r.Manager.Stop();

        r.Host.Results.Should().ContainSingle().Which.Should().Match<MatchResult>(x => x.Aborted && x.Winner == -1);
        r.Host.Released.Should().BeEquivalentTo([1u, 2u]);
        r.Host.Announced.Should().Equal(true, false);
        r.Registry.Of(1).Should().BeNull();
        r.Manager.Count.Should().Be(0);
        r.Manager.Stop();
        r.Host.Results.Should().HaveCount(1, "a second stop does nothing");
    }

    [Fact]
    public void AMatchHasALongestLife_ThenItIsClosed_WhateverTheState()
    {
        var settings = new MatchSettings();
        var r = new Rig(arrive: true, settings: settings);
        r.ToRound();
        r.Host.Set(1, health: 90); // nobody ever dies
        r.Now = settings.MaxLife - TimeSpan.FromSeconds(1);
        r.Run(1);
        r.Host.Results.Should().ContainSingle();
        r.Run(15);

        r.Match.State.Should().Be(MatchState.Closed);
        r.Host.Released.Should().BeEquivalentTo([1u, 2u]);
        r.Registry.Of(2).Should().BeNull();
    }

    [Fact]
    public void WhenTheHostFails_TheEndStillFreesEverybody_AndTheRegistry()
    {
        var r = new Rig();
        r.ToRound();
        r.Host.ThrowOnEnd = true;
        r.Host.ReleaseFailures = 1;
        r.Manager.Stop();

        r.Host.Released.Should().BeEquivalentTo([1u, 2u], "the failed release of the first is tried again at the close");
        r.Registry.Of(1).Should().BeNull();
        r.Manager.Count.Should().Be(0);
    }

    [Fact]
    public void ARegistry_RefusesAnEmptyTeam_ACharacterInBothTeams_AndTwoMatchesOfOne_AndCopiesTheLists()
    {
        var empty = () => new Match(1, [], [2]);
        empty.Should().Throw<ArgumentException>();
        var both = () => new Match(1, [1, 2], [2]);
        both.Should().Throw<ArgumentException>();

        var list = new List<uint> { 1 };
        var match = new Match(1, list, [2]);
        list.Add(99);
        match.Teams[0].Should().Equal(1u);
        var registry = new MatchRegistry();
        registry.Add(match).Should().BeTrue();
        registry.Add(new Match(2, [1], [3])).Should().BeFalse();
        registry.Of(3).Should().BeNull("nothing of the refused one stays");
        registry.Of(99).Should().BeNull();
    }

    [Fact]
    public void ARoundAndTheWaiting_AllocateNothingOnATick()
    {
        var waiting = new Rig(arrive: false);
        var round = new Rig();
        round.ToRound();
        waiting.Run(2);
        round.Run(2); // warmed up: the first calls compile and fill the sets

        // the probe may run it up to 10 times: 2 + 10 x 5 stays inside the waiting limit (60 s), 2 + 10 x 8 inside the round's (90 s)
        var bytes = AllocationProbe.Bytes(() =>
        {
            waiting.Run(5);
            round.Run(8);
        });

        waiting.Match.State.Should().Be(MatchState.Waiting);
        round.Match.State.Should().Be(MatchState.Round);
        bytes.Should().Be(0, "a match on a tick allocates nothing (rule 5)");
    }

    [Fact]
    public void AReleaseThatFailsOnLeaving_IsTriedAgainAtTheClose_AndLeaveNeverThrows()
    {
        var r = new Rig([1, 3], [2]);
        r.ToRound();
        r.Host.ReleaseFailures = 1;

        var leave = () => r.Manager.Leave(1, r.Now);
        leave.Should().NotThrow(); // the logout is not touched
        r.Host.Released.Should().NotContain(1u);
        r.Manager.Stop();

        r.Host.Released.Should().BeEquivalentTo([1u, 2u, 3u]);
    }

    [Fact]
    public void ADeadPartnerWhoLeaves_DoesNotRaiseThePercentOfHisTeam()
    {
        var r = new Rig([1, 3], [2, 4]);
        r.ToRound();
        r.Host.Set(1, health: 100);
        r.Dies(3); // the first pair: 100 of 200, 50 %
        r.Host.Set(2, health: 60);
        r.Host.Set(4, health: 60); // the second: 120 of 200, 60 %
        r.Manager.Leave(3, r.Now); // the dead partner leaves: his maximum stays in the sum
        r.Host.Fighters[3] = default;
        r.Run(90);

        r.Match.Wins.Should().Equal(0, 1);
    }

    [Fact]
    public void AnErrorInOneMatch_ClosesIt_AndTheOthersGoOnInTheSameTick()
    {
        var host = new FakeHost();
        var registry = new MatchRegistry();
        var manager = new MatchManager(registry, host);
        var (bad, good) = (new Match(1, [1], [2]), new Match(2, [3], [4]));
        foreach (var id in new uint[] { 1, 2, 3, 4 }) host.Set(id);
        manager.Start(bad, TimeSpan.Zero).Should().BeTrue();
        manager.Start(good, TimeSpan.Zero).Should().BeTrue();
        host.Fighters[1] = new MatchFighter(true, true, 100, 100);
        host.PrepareFails = bad.Number;

        manager.Update(TimeSpan.FromSeconds(1));

        bad.State.Should().Be(MatchState.Closed);
        good.State.Should().Be(MatchState.Countdown, "the other one went on in the same tick");
        host.Released.Should().Contain([1u, 2u]);
        registry.Of(3).Should().NotBeNull();
    }

    [Fact]
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5394", Justification = "a seeded test, not security")]
    public void Property_1000MatchesWithRandomDeathsExitsAndClocks_EndOnce_AndFreeEverybody()
    {
        var random = new Random(20261223);
        for (var n = 0; n < 1000; n++)
        {
            var size = random.Next(1, 3);
            uint[] a = size == 1 ? [1] : [1, 3], b = size == 1 ? [2] : [2, 4];
            var r = new Rig(a, b, arrive: false);
            var everybody = a.Concat(b).ToArray();
            for (var step = 0; step < 2000 && r.Match.State != MatchState.Closed; step++)
            {
                foreach (var id in everybody)
                {
                    switch (random.Next(60))
                    {
                        case 0: r.Host.Set(id, health: random.Next(0, 101)); break; // arrives, or his life changes
                        case 1: r.Dies(id); break;
                        case 2: r.Host.Fighters[id] = default; break; // lost connection
                        case 3: r.Manager.Leave(id, r.Now); break; // quit, /arena leave, a warp
                        case 4: r.Host.Set(id); break; // stood up
                    }
                }

                if (random.Next(500) == 0) r.Manager.Stop();
                r.Manager.Update(r.Now += TimeSpan.FromSeconds(random.Next(1, 8)));
            }

            r.Match.State.Should().Be(MatchState.Closed, "match {0}", n);
            r.Host.Results.Should().ContainSingle("match {0}: one result", n);
            r.Host.Released.OrderBy(x => x).Should().Equal(everybody.OrderBy(x => x), "match {0}: everybody freed once", n);
            r.Host.Announced.Count(x => x).Should().Be(r.Host.Announced.Count(x => !x), "match {0}: every announcement taken back", n);
            everybody.Should().OnlyContain(id => r.Registry.Of(id) == null);
            r.Manager.Count.Should().Be(0);
        }
    }

    [Fact]
    public void EveryRound_IsPrepared_BeforeItsCountdown_WhoeverIsStillAlive()
    {
        var r = new Rig();
        r.ToRound();
        r.Host.Prepared.Should().Be(1);
        r.Run(90); // the time of round 1 ends with both alive (poisoned, as far as the match sees)
        r.Match.State.Should().Be(MatchState.Countdown);
        r.Host.Prepared.Should().Be(2, "the clean-up of poison and life happens in the host, before each round");
    }
#if DEBUG
    [Fact]
    public void TheArenasCalls_OffTheTick_FailTheDebugCheck()
    {
        var simulation = new Pallasite.Game.SimulationThread();
        var arena = new ArenaService(NSubstitute.Substitute.For<Pallasite.API.Game.World.IWorld>(), new MatchManager(new MatchRegistry(), new FakeHost()),
            simulation: simulation);
        var entered = new Thread(simulation.Enter); // the tick is another thread
        entered.Start();
        entered.Join();
        try
        {
            ((Action)(() => arena.Leave(1))).Should().Throw<InvalidOperationException>().WithMessage("Leave ran on thread *");
            ((Action)(() => arena.TryStart([1], [2], 60, null))).Should().Throw<InvalidOperationException>().WithMessage("TryStart ran on thread *");
            ((Action)(() => arena.WhyNot(NSubstitute.Substitute.For<Pallasite.API.Game.World.IPlayerEntity>())))
                .Should().Throw<InvalidOperationException>().WithMessage("WhyNot ran on thread *");
        }
        finally
        {
            simulation.Exit();
        }

        arena.Leave(1).Should().BeFalse("no tick runs: allowed");
    }
#endif
}

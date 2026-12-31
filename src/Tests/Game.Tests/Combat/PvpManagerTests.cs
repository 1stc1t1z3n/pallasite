using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Core.Event;
using Pallasite.Game;
using Pallasite.Game.World.Entities;

namespace Game.Tests;

/// <summary>S1-11: /pvp asks and the other's /pvp accepts, like the original's duel manager</summary>
public class PvpManagerTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly ServerClock _clock;
    private readonly EventSystem _events = new();
    private readonly IWorld _world = Substitute.For<IWorld>();
    private readonly List<IPlayerEntity> _online = [];
    private readonly IMap _map = Substitute.For<IMap>();
    private readonly PvpManager _pvp;

    public PvpManagerTests()
    {
        _clock = new ServerClock(_time);
        _world.GetPlayers().Returns(_ => _online);
        _world.GetPlayerByPid(Arg.Any<uint>()).Returns(c => _online.FirstOrDefault(p => p.Player.Id == c.Arg<uint>()));
        _pvp = new PvpManager(_world, _events, _time);
    }

    private IPlayerEntity Player(uint id, EEmpire empire = EEmpire.SHINSOO)
    {
        var player = Substitute.For<IPlayerEntity>();
        player.Player.Returns(new PlayerData { Id = id, Name = $"p{id}" });
        player.Name.Returns($"p{id}");
        player.Vid.Returns(1000 + id);
        player.Empire.Returns(empire);
        player.Map.Returns(_map);
        player.Connection.Returns(Substitute.For<IGameConnection>());
        _online.Add(player);
        return player;
    }

    private void Wait(TimeSpan time)
    {
        _time.Advance(time);
        _events.Update(new TickContext(_clock, time, _clock.Now));
    }

    private static void ShouldHaveSeen(IPlayerEntity player, IPlayerEntity src, IPlayerEntity dst, byte mode) =>
        player.Connection.Received(1).Send(Arg.Is<Pvp>(p => p.VidSrc == src.Vid && p.VidDst == dst.Vid && p.Mode == mode));

    [Fact]
    public void Ask_DoesNotAllowHits_UntilTheOtherAccepts()
    {
        var (a, b, watcher) = (Player(1), Player(2), Player(3));

        _pvp.Request(a, b);

        _pvp.CanAttack(a, b).Should().BeFalse();
        _pvp.CanAttack(b, a).Should().BeFalse();
        ShouldHaveSeen(a, a, b, 1); // AGREE: a asked
        ShouldHaveSeen(b, a, b, 1);
        watcher.Connection.DidNotReceive().Send(Arg.Any<Pvp>()); // a waiting challenge is for the two

        _pvp.Request(b, a);

        _pvp.CanAttack(a, b).Should().BeTrue();
        _pvp.CanAttack(b, a).Should().BeTrue();
        ShouldHaveSeen(watcher, b, a, 2); // FIGHT, high pid first
    }

    [Fact]
    public void AskingTwice_DoesNotStartTheDuel()
    {
        var (a, b) = (Player(1), Player(2));

        _pvp.Request(a, b);
        _pvp.Request(a, b);

        _pvp.CanAttack(a, b).Should().BeFalse();
    }

    [Fact]
    public void SameEmpire_WithoutADuel_CannotHit_OtherEmpire_Can()
    {
        var (a, b, enemy) = (Player(1), Player(2), Player(3, EEmpire.CHUNJO));

        _pvp.CanAttack(a, b).Should().BeFalse();
        _pvp.CanAttack(a, a).Should().BeFalse();
        _pvp.CanAttack(a, enemy).Should().BeTrue();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheWinnerOfADuel_CanChallengeAgain_AndTheLoserAnswersIt(bool firstAskerWins)
    {
        var (a, b) = (Player(1), Player(2));
        var (winner, loser) = firstAskerWins ? (a, b) : (b, a);
        _pvp.Request(a, b);
        _pvp.Request(b, a);
        _pvp.Died(loser, winner);
        Wait(PvpManager.PairWait);

        _pvp.Request(winner, loser);

        ShouldHaveBeenToldTimes(winner, Say(winner, Texts.Duels.ChallengeSent, loser.Name), firstAskerWins ? 2 : 1);
        ShouldNotHaveBeenTold(winner, Say(winner, Texts.Duels.AlreadyAsked, loser.Name));
        ShouldHaveBeenTold(loser, Texts.Duels.Challenged.Format(loser.Language, winner.Name, (int)PvpManager.ChallengeExpiry.TotalMinutes));
        _pvp.CanAttack(winner, loser).Should().BeFalse("it waits for the loser's answer");

        _pvp.Request(loser, winner);

        _pvp.CanAttack(winner, loser).Should().BeTrue();
    }

    /// <summary>a asked, b accepted, a won; by default the wait between two asks of the pair has passed</summary>
    private (IPlayerEntity Winner, IPlayerEntity Loser) AFinishedDuel(bool pairWaitPassed = true)
    {
        var (a, b) = (Player(1), Player(2));
        _pvp.Request(a, b);
        _pvp.Request(b, a);
        _pvp.Died(b, a);
        if (pairWaitPassed) Wait(PvpManager.PairWait);
        return (a, b);
    }

    private static void ShouldHaveBeenToldTimes(IPlayerEntity player, string message, int times) =>
        player.Connection.Received(times).Send(Arg.Is<ChatOutcoming>(c => c.Message == message));

    [Fact]
    public void TheWinnersNewChallenge_IsRefusedByTheLosersBlock_AndTheRevengeStays()
    {
        var (winner, loser) = AFinishedDuel();
        Wait(PvpManager.AskerWait);
        _pvp.SetBlocked(loser, true);

        _pvp.Request(winner, loser);

        ShouldHaveBeenTold(winner, Say(winner, Texts.Duels.Blocked, loser.Name));
        _pvp.Request(loser, winner); // the loser's own revenge is not a challenge he is refused
        _pvp.CanAttack(winner, loser).Should().BeTrue();
    }

    [Fact]
    public void TheWinnersNewChallenge_DoesNotTakeTheRevengeAway_WhileItHasTime()
    {
        var watcher = Player(3);
        var (winner, loser) = AFinishedDuel();
        _pvp.Request(winner, loser);
        ShouldHaveBeenToldTimes(winner, Say(winner, Texts.Duels.ChallengeSent, loser.Name), 2);
        watcher.Connection.Received(1).Send(Arg.Is<Pvp>(p => p.Mode == PvpManager.MODE_AGREE)); // the onlookers of the fight hear the new state

        Wait(TimeSpan.FromMinutes(9)); // nobody answered yet: the one clock of 10 minutes of the fight is still running

        _pvp.Request(loser, winner);
        _pvp.CanAttack(winner, loser).Should().BeTrue("the loser's right to avenge stayed, whatever the winner did");
    }

    [Fact]
    public void TheLoserTurningTheNewChallengeDown_OrTheWinnerTakingItBack_AlsoLeavesTheRevenge()
    {
        var (winner, loser) = AFinishedDuel();
        _pvp.Request(winner, loser);
        _pvp.Refuse(winner, loser); // takes it back

        _pvp.Request(loser, winner);

        _pvp.CanAttack(winner, loser).Should().BeTrue();
    }

    [Fact]
    public void ANewFightOverARevenge_LeavesNothingOfTheOldRecord()
    {
        var (first, second) = AFinishedDuel();
        _pvp.Request(first, second);
        _pvp.Request(second, first); // accepted: they fight again
        _pvp.Died(first, second);
        _pvp.Refuse(first, second); // the new revenge is turned down
        Wait(PvpManager.AskerWait);

        _pvp.Request(second, first);

        _pvp.CanAttack(second, first).Should().BeFalse("a challenge waits for its answer, whatever was fought before");
    }

    [Fact]
    public void TheWinner_CannotTakeBackTheRevengeThatWaitsForTheLoser()
    {
        var (winner, loser) = AFinishedDuel();

        _pvp.Refuse(winner, loser);

        ShouldHaveBeenTold(winner, Say(winner, Texts.Duels.NothingToRefuse, loser.Name));
        _pvp.Request(loser, winner);
        _pvp.CanAttack(winner, loser).Should().BeTrue();
    }

    [Fact]
    public void TheWinnersNewChallenge_WaitsTheSamePaceAsAnyOther()
    {
        var (winner, loser) = AFinishedDuel(pairWaitPassed: false); // the winner asked a moment ago

        _pvp.Request(winner, loser);

        ShouldHaveBeenTold(winner, Say0(winner, Texts.Duels.AskerBusy));
    }

    [Fact]
    public void TheWinnersNewChallenge_CountsAmongHisWaitingOnes_AndTheOldTenMinuteEndDoesNotEndTheNewFight()
    {
        var (a, b) = (Player(1), Player(2));
        _pvp.Request(a, b);
        _pvp.Request(b, a);
        Wait(TimeSpan.FromSeconds(590)); // the first fight's ten minutes end 10 s from now
        _pvp.Died(b, a);
        Wait(PvpManager.PairWait);
        _pvp.Request(a, b); // a new record, a waiting challenge of a
        _pvp.Request(b, a); // answered at once: the new fight
        _pvp.CanAttack(a, b).Should().BeTrue();
        ShouldHaveBeenToldTimes(a, Say(a, Texts.Duels.ChallengeSent, b.Name), 2);

        Wait(TimeSpan.FromSeconds(20)); // the old record's ten minutes pass

        _pvp.CanAttack(a, b).Should().BeTrue("the new fight is a record of its own, not ended by the old one's timer");
        Wait(TimeSpan.FromMinutes(10));
        _pvp.CanAttack(a, b).Should().BeFalse("its own ten minutes are over");
    }

    [Fact]
    public void ADenial_CutsTheTypedNameToItsField()
    {
        var (a, b) = (Player(1), Player(2));
        a.NoticesAsked.Returns(true);
        _pvp.SetBlocked(b, true);

        _pvp.Request(a, b, new string('Z', 60));

        a.Connection.Received(1).Send(Arg.Is<Notice>(n => n.Payload.Count == Notice.DuelPayloadSize
            && n.Payload.Skip(5).Take(Notice.NameSize - 1).All(x => x == 'Z') && n.Payload[5 + Notice.NameSize - 1] == 0 && n.Payload[30] == 0));
    }

    [Fact]
    public void Kill_EndsTheFight_AndTheLoserTakesRevengeWithPvp()
    {
        var (a, b, watcher) = (Player(1), Player(2), Player(3));
        _pvp.Request(a, b);
        _pvp.Request(b, a);

        _pvp.Died(b, a);

        _pvp.CanAttack(a, b).Should().BeFalse();
        ShouldHaveSeen(watcher, a, b, 3); // REVENGE: a won and waits

        _pvp.Request(b, a);

        _pvp.CanAttack(b, a).Should().BeTrue();
    }

    [Fact]
    public void DeathByAMonster_ChangesNothing()
    {
        var (a, b) = (Player(1), Player(2));
        _pvp.Request(a, b);
        _pvp.Request(b, a);

        _pvp.Died(b, null);

        _pvp.CanAttack(a, b).Should().BeTrue();
    }

    [Fact]
    public void Duel_EndsAfterTenMinutesWithoutAHit_AndEachHitKeepsItAlive()
    {
        var (a, b, watcher) = (Player(1), Player(2), Player(3));
        _pvp.Request(a, b);
        _pvp.Request(b, a);

        Wait(TimeSpan.FromMinutes(9));
        _pvp.CanAttack(a, b).Should().BeTrue(); // the hit at 9 min
        Wait(TimeSpan.FromMinutes(9));
        _pvp.IsFight(1, 2).Should().BeTrue();

        Wait(TimeSpan.FromMinutes(1));
        _pvp.IsFight(1, 2).Should().BeFalse();
        ShouldHaveSeen(watcher, b, a, 0); // NONE
        _events.Count.Should().Be(0);
    }

    [Fact]
    public void WhoLeaves_WhileAChallengeWaits_TheOtherIsToldItEnded()
    {
        var (a, b) = (Player(1), Player(2));
        _pvp.Request(a, b);
        _online.Remove(a);

        _pvp.Leave(a);

        ShouldHaveBeenTold(b, Say(b, Texts.Duels.Left, a.Name));
        _pvp.IsFight(1, 2).Should().BeFalse();
    }

    [Fact]
    public void Leaving_EndsTheDuel()
    {
        var (a, b, watcher) = (Player(1), Player(2), Player(3));
        _pvp.Request(a, b);
        _pvp.Request(b, a);
        _online.Remove(a); // OnDespawn runs after the world dropped the player

        _pvp.Leave(a);

        _pvp.IsFight(1, 2).Should().BeFalse();
        ShouldHaveSeen(watcher, b, a, 0);
        Wait(PvpManager.Expiry);
        _events.Count.Should().Be(0);
    }

    private static void ShouldHaveBeenTold(IPlayerEntity player, string message) =>
        player.Connection.Received().Send(Arg.Is<ChatOutcoming>(c => c.Message == message));

    private static void ShouldNotHaveBeenTold(IPlayerEntity player, string message) =>
        player.Connection.DidNotReceive().Send(Arg.Is<ChatOutcoming>(c => c.Message == message));

    private static string Say0(IPlayerEntity to, Text text) => text.Format(to.Language);

    private static string Say<T0>(IPlayerEntity to, Text text, T0 arg0) => text.Format(to.Language, arg0);

    private void Duel(IPlayerEntity a, IPlayerEntity b)
    {
        _pvp.Request(a, b);
        _pvp.Request(b, a);
    }

    [Fact]
    public void Ask_OnAnotherMap_IsRefused_AndNothingIsBroadcast()
    {
        var (a, b, watcher) = (Player(1), Player(2), Player(3));
        b.Map.Returns(Substitute.For<IMap>());

        _pvp.Request(a, b);

        ShouldHaveBeenTold(a, Say(a, Texts.Duels.TooFar, b.Name));
        watcher.Connection.DidNotReceive().Send(Arg.Any<Pvp>());
        b.Connection.DidNotReceive().Send(Arg.Any<ChatOutcoming>());
        _pvp.Refuse(b, a);
        ShouldHaveBeenTold(b, Say(b, Texts.Duels.NothingToRefuse, a.Name));
    }

    [Theory]
    [InlineData(Entity.VIEW_DISTANCE, true)]
    [InlineData(Entity.VIEW_DISTANCE + 1, false)]
    public void Ask_NeedsTheOtherInView(int distance, bool allowed)
    {
        var (a, b, watcher) = (Player(1), Player(2), Player(3));
        b.PositionX.Returns(distance);

        _pvp.Request(a, b);

        if (allowed) ShouldHaveSeen(b, a, b, 1);
        else watcher.Connection.DidNotReceive().Send(Arg.Any<Pvp>());
    }

    [Fact]
    public void Answer_FromAfar_DoesNotStartTheFight()
    {
        var (a, b) = (Player(1), Player(2));
        _pvp.Request(a, b);
        b.Map.Returns(Substitute.For<IMap>()); // b went to another map meanwhile

        _pvp.Request(b, a);

        _pvp.IsFight(1, 2).Should().BeFalse();
        ShouldHaveBeenTold(b, Say(b, Texts.Duels.TooFar, a.Name));
    }

    [Fact]
    public void SameParty_CannotStartADuel()
    {
        var (a, b, watcher) = (Player(1), Player(2), Player(3));
        var party = new PartyData { LeaderId = 1 };
        a.Party.Returns(party);
        b.Party.Returns(party);

        _pvp.Request(a, b);
        _pvp.Request(b, a);

        ShouldHaveBeenTold(a, Say(a, Texts.Duels.SameParty, b.Name));
        ShouldHaveBeenTold(b, Say(b, Texts.Duels.SameParty, a.Name));
        watcher.Connection.DidNotReceive().Send(Arg.Any<Pvp>());
        _pvp.CanAttack(a, b).Should().BeFalse();
    }

    [Fact]
    public void ADuelBeingFought_SurvivesBothJoiningAParty()
    {
        var (a, b) = (Player(1), Player(2));
        Duel(a, b);
        var party = new PartyData { LeaderId = 1 };
        a.Party.Returns(party);
        b.Party.Returns(party);

        _pvp.CanAttack(a, b).Should().BeTrue("they can fight for as long as the duel lasts");
        _pvp.CanAttack(b, a).Should().BeTrue();
    }

    [Fact]
    public void TheChallenged_Refuses_AndTheChallengerIsTold()
    {
        var (a, b, watcher) = (Player(1), Player(2), Player(3));
        _pvp.Request(a, b);

        _pvp.Refuse(b, a);

        ShouldHaveBeenTold(a, Say(a, Texts.Duels.Refused, b.Name));
        ShouldHaveBeenTold(b, Say(b, Texts.Duels.RefusedYou, a.Name));
        ShouldHaveSeen(a, b, a, 0);
        watcher.Connection.DidNotReceive().Send(Arg.Is<Pvp>(p => p.Mode == 0));
        _pvp.Request(b, a); // starts a new challenge, not the fight
        _pvp.IsFight(1, 2).Should().BeFalse();
    }

    [Fact]
    public void TheChallenger_CanTakeTheChallengeBack()
    {
        var (a, b) = (Player(1), Player(2));
        _pvp.Request(a, b);

        _pvp.Refuse(a, b);

        ShouldHaveBeenTold(a, Say(a, Texts.Duels.WithdrawnYou, b.Name));
        ShouldHaveBeenTold(b, Say(b, Texts.Duels.Withdrawn, a.Name));
        _pvp.Request(b, a);
        _pvp.IsFight(1, 2).Should().BeFalse();
    }

    [Fact]
    public void Refuse_DoesNotEndADuelBeingFought_NorInventOne()
    {
        var (a, b, c) = (Player(1), Player(2), Player(3));
        Duel(a, b);

        _pvp.Refuse(b, a);
        _pvp.Refuse(a, c);

        _pvp.IsFight(1, 2).Should().BeTrue();
        ShouldHaveBeenTold(b, Say(b, Texts.Duels.NothingToRefuse, a.Name));
        ShouldHaveBeenTold(a, Say(a, Texts.Duels.NothingToRefuse, c.Name));
    }

    [Fact]
    public void AChallengeNobodyAnswers_LapsesAfterTenMinutes()
    {
        var (a, b, watcher) = (Player(1), Player(2), Player(3));
        _pvp.Request(a, b);

        Wait(PvpManager.ChallengeExpiry - TimeSpan.FromSeconds(1));
        ShouldNotHaveBeenTold(a, Say(a, Texts.Duels.Expired, b.Name));
        Wait(TimeSpan.FromSeconds(1));

        ShouldHaveSeen(b, b, a, 0);
        ShouldHaveBeenTold(a, Say(a, Texts.Duels.Expired, b.Name));
        ShouldHaveBeenTold(b, Say(b, Texts.Duels.Expired, a.Name));
        _pvp.Request(b, a); // too late to accept: it is a new challenge
        _pvp.IsFight(1, 2).Should().BeFalse();
    }

    /// <summary>The challenge is one clock of 10 minutes, one waiting for each pair, and only a fight is a duel</summary>
    [Fact]
    public void AChallengeLastsTenMinutes_OneForEachPair_AndOnlyTheAnswerMakesItADuel()
    {
        var (a, b) = (Player(1), Player(2));
        PvpManager.ChallengeExpiry.Should().Be(TimeSpan.FromMinutes(10));
        _pvp.Request(a, b);

        // sent only: no fight, no hit, no duel death (no alignment, no mark of a duel)
        _pvp.IsFight(1, 2).Should().BeFalse();
        _pvp.InDuel(a, b).Should().BeFalse();
        _pvp.CanAttack(a, b).Should().BeFalse();
        _pvp.CanAttack(b, a).Should().BeFalse();
        _pvp.Died(b, a).Should().BeFalse("a challenge that was only sent is not an agreed duel");

        Wait(TimeSpan.FromMinutes(9)); // far past the old 30 seconds
        _pvp.Request(a, b); // asked again: one waiting challenge for the pair
        ShouldHaveBeenTold(a, Say(a, Texts.Duels.AlreadyAsked, b.Name));
        _pvp.Request(b, a); // the answer, still in time
        _pvp.IsFight(1, 2).Should().BeTrue();
    }

    [Fact]
    public void WhoBlocksDuels_TurnsDownTheChallengesWaitingForHim_AndTheSendersAreTold()
    {
        var (a, b) = (Player(1), Player(2));
        _pvp.Request(a, b);

        _pvp.SetBlocked(b, true);

        ShouldHaveBeenTold(a, Say(a, Texts.Duels.BlockedNow, b.Name)); // not "refused this one": he takes no duels now
        _pvp.Request(b, a); // nothing waits any more: this is a new challenge, not an answer
        _pvp.IsFight(1, 2).Should().BeFalse();
    }

    [Fact]
    public void AtMostFiveChallengesWaitForTheAnswerOfOnePlayer()
    {
        var target = Player(1);
        for (uint id = 2; id <= 6; id++) _pvp.Request(Player(id), target);
        var sixth = Player(7);

        _pvp.Request(sixth, target);

        ShouldHaveBeenTold(sixth, Texts.Duels.TargetFull.Format(sixth.Language, target.Name, PvpManager.MaxWaitingFor));
        _pvp.IsFight(7, 1).Should().BeFalse();
    }

    [Fact]
    public void ADuelBeingFought_DoesNotLapseWithTheChallenge()
    {
        var (a, b) = (Player(1), Player(2));
        Duel(a, b);

        Wait(PvpManager.ChallengeExpiry - TimeSpan.FromSeconds(1)); // one clock of 10 minutes for the fight, which is not the challenge's lapse
        _pvp.CanAttack(a, b).Should().BeTrue();
    }

    [Fact]
    public void TheWaitForRevenge_DoesNotLapseWithTheChallenge()
    {
        var (a, b) = (Player(1), Player(2));
        Duel(a, b);
        _pvp.Died(b, a);

        Wait(PvpManager.ChallengeExpiry - TimeSpan.FromSeconds(1));
        _pvp.Request(b, a); // the loser takes revenge long after the old 30 seconds, inside the 10 minutes

        _pvp.CanAttack(b, a).Should().BeTrue();
    }

    [Fact]
    public void AnAsker_WaitsBetweenChallenges_WhoeverTheyAreFor()
    {
        var (a, b, c) = (Player(1), Player(2), Player(3));
        _pvp.Request(a, b);

        _pvp.Request(a, c);

        ShouldHaveBeenTold(a, Say0(a, Texts.Duels.AskerBusy));
        ShouldNotHaveBeenTold(a, Say(a, Texts.Duels.ChallengeSent, c.Name));

        Wait(PvpManager.AskerWait);
        _pvp.Request(a, c);
        ShouldHaveBeenTold(a, Say(a, Texts.Duels.ChallengeSent, c.Name));
    }

    [Fact]
    public void AChallenge_OfAnotherAsker_IsNotHeldBackByTheTargetsOthers()
    {
        var (a, b, c) = (Player(1), Player(2), Player(3));
        _pvp.Request(a, b);

        _pvp.Request(c, b);

        ShouldNotHaveBeenTold(c, Say(c, Texts.Duels.TargetBusy, b.Name));
        ShouldHaveBeenTold(c, Say(c, Texts.Duels.ChallengeSent, b.Name));
    }

    [Fact]
    public void TheSameAsker_CannotChallengeTheSameTargetAgain_ForThirtySeconds()
    {
        var (a, b) = (Player(1), Player(2));
        _pvp.Request(a, b);
        _pvp.Refuse(b, a);
        Wait(PvpManager.AskerWait);

        _pvp.Request(a, b);

        ShouldHaveBeenTold(a, Say(a, Texts.Duels.TargetBusy, b.Name));
        Wait(PvpManager.PairWait);
        _pvp.Request(a, b);
        ShouldHaveBeenTold(a, Say(a, Texts.Duels.ChallengeSent, b.Name));
    }

    [Fact]
    public void AnAsker_HasAtMostThreeChallengesWaiting_AndAnAnswerFreesAPlace()
    {
        var a = Player(1);
        var targets = new[] { Player(2), Player(3), Player(4), Player(5) };
        for (var i = 0; i < 3; i++)
        {
            _pvp.Request(a, targets[i]);
            Wait(PvpManager.AskerWait);
        }

        _pvp.Request(a, targets[3]);

        ShouldHaveBeenTold(a, Say(a, Texts.Duels.TooMany, PvpManager.MaxWaiting));
        ShouldNotHaveBeenTold(a, Say(a, Texts.Duels.ChallengeSent, targets[3].Name));
        _pvp.Request(targets[0], a); // answered: it is a fight now, not a waiting challenge
        _pvp.Request(a, targets[3]);
        ShouldHaveBeenTold(a, Say(a, Texts.Duels.ChallengeSent, targets[3].Name));
    }

    [Fact]
    public void ALapsedChallenge_FreesAPlaceOfTheCap()
    {
        var a = Player(1);
        var targets = new[] { Player(2), Player(3), Player(4), Player(5) };
        for (var i = 0; i < 3; i++)
        {
            _pvp.Request(a, targets[i]);
            Wait(PvpManager.AskerWait);
        }

        Wait(PvpManager.ChallengeExpiry);
        _pvp.Request(a, targets[3]);

        ShouldHaveBeenTold(a, Say(a, Texts.Duels.ChallengeSent, targets[3].Name));
    }

    [Fact]
    public void AskingAgain_WhileWaiting_IsOnePendingChallengePerPair()
    {
        var (a, b, watcher) = (Player(1), Player(2), Player(3));
        _pvp.Request(a, b);

        _pvp.Request(a, b);

        ShouldHaveBeenTold(a, Say(a, Texts.Duels.AlreadyAsked, b.Name));
        b.Connection.Received(1).Send(Arg.Any<Pvp>());
        b.Connection.Received(1).Send(Arg.Is<ChatOutcoming>(m => m.Message.Contains(a.Name)));
    }

    [Fact]
    public void DeathBySomebodyElse_LeavesTheDuelAsItWas()
    {
        var (a, b, c) = (Player(1), Player(2), Player(3));
        Duel(a, b);

        _pvp.Died(b, c).Should().BeFalse();

        _pvp.CanAttack(a, b).Should().BeTrue();
    }

    [Fact]
    public void Leaving_EndsAWaitingChallengeToo()
    {
        var (a, b, watcher) = (Player(1), Player(2), Player(3));
        _pvp.Request(a, b);
        _online.Remove(b);

        _pvp.Leave(b);

        ShouldHaveSeen(a, b, a, 0);
        Wait(PvpManager.Expiry);
        _events.Count.Should().Be(0);
    }

    [Fact]
    public void AChallengeNobodyAnswers_LeavesNoTenMinuteEventBehind()
    {
        var (a, b) = (Player(1), Player(2));

        _pvp.Request(a, b);

        _events.Count.Should().Be(1, "only the 30 seconds lapse");
        Wait(PvpManager.ChallengeExpiry);
        _events.Count.Should().Be(0);
    }

    [Fact]
    public void TheTenMinutes_StartWithTheFight_AndAreScheduledOnce_AlsoAcrossRevenge()
    {
        var (a, b) = (Player(1), Player(2));
        _pvp.Request(a, b);
        Wait(TimeSpan.FromSeconds(20));
        _pvp.Request(b, a);
        _events.Count.Should().Be(2, "the lapse of the challenge and the idle expiry of the fight");
        _pvp.Died(b, a);

        _pvp.Request(b, a); // revenge

        _events.Count.Should().Be(2, "the revenge does not schedule a second expiry");
        Wait(PvpManager.Expiry);
        _pvp.IsFight(1, 2).Should().BeFalse();
        _events.Count.Should().Be(0);
    }

    [Fact]
    public void AfterTheFightBegan_TheOnlookersHearHowItEnds_ButNotTheWaitingChallenge()
    {
        var (a, b, watcher) = (Player(1), Player(2), Player(3));
        _pvp.Request(a, b);
        watcher.Connection.DidNotReceive().Send(Arg.Any<Pvp>());
        _pvp.Request(b, a);
        _pvp.Died(b, a);

        ShouldHaveSeen(watcher, b, a, 2);
        ShouldHaveSeen(watcher, a, b, 3); // REVENGE: the loser's turn to ask
    }

    [Fact]
    public void AWaitingChallenge_RefusedOrLapsed_IsToldToTheTwoOnly()
    {
        var (a, b, watcher) = (Player(1), Player(2), Player(3));
        _pvp.Request(a, b);
        _pvp.Refuse(b, a);

        ShouldHaveSeen(b, b, a, 0);
        watcher.Connection.DidNotReceive().Send(Arg.Any<Pvp>());
    }

    [Fact]
    public void ABlockedPlayer_GetsNoChallenge_AndTheAskerIsTold()
    {
        var (a, b, watcher) = (Player(1), Player(2), Player(3));
        _pvp.SetBlocked(b, true).Should().BeTrue();

        _pvp.Request(a, b);

        ShouldHaveBeenTold(a, Say(a, Texts.Duels.Blocked, b.Name));
        ShouldNotHaveBeenTold(a, Say(a, Texts.Duels.ChallengeSent, b.Name));
        b.Connection.DidNotReceive().Send(Arg.Any<Pvp>());
        watcher.Connection.DidNotReceive().Send(Arg.Any<Pvp>());
        _events.Count.Should().Be(0);
        Wait(PvpManager.AskerWait);
        _pvp.SetBlocked(b).Should().BeFalse("without a word it switches");
        _pvp.Request(a, b);
        ShouldHaveBeenTold(a, Say(a, Texts.Duels.ChallengeSent, b.Name));
    }

    [Fact]
    public void TheBlock_ChangesOnlyOncePerPace_AndAnUnchangedValueChangesNothing()
    {
        var b = Player(2);
        _pvp.SetBlocked(b, true).Should().BeTrue();
        _pvp.SetBlocked(b, true).Should().BeTrue("the same value: nothing to write");

        _pvp.SetBlocked(b, false).Should().BeTrue("inside the pace: refused, the state stays");
        _pvp.IsBlocked(2).Should().BeTrue();

        Wait(PvpManager.BlockPace);
        _pvp.SetBlocked(b, false).Should().BeFalse();
    }

    [Fact]
    public void ALogoutOfAnOlderSession_DoesNotDropTheBlockOfTheNewOne()
    {
        var (old, fresh) = (Player(2), Player(2));
        _pvp.SetBlocked(old, true);
        _pvp.LoadBlocked(fresh); // the login of the same character, before the old logout finished

        _pvp.Forget(old);

        _pvp.IsBlocked(2).Should().BeTrue();
        _pvp.Forget(fresh);
        _pvp.IsBlocked(2).Should().BeFalse();
    }

    [Fact]
    public void ADenial_CarriesTheReasonAndTheNameAsTyped_NoVidNoLevel()
    {
        var (a, b) = (Player(1), Player(2));
        a.NoticesAsked.Returns(true);
        _pvp.SetBlocked(b, true);

        _pvp.Request(a, b, "Zed");

        a.Connection.Received(1).Send(Arg.Is<Notice>(n => n.Kind == Notice.KindDuel && n.Payload[0] == Notice.Denied && n.Payload[34] == DuelReason.TakesNoDuels
            && n.Payload.Skip(1).Take(4).All(x => x == 0) && n.Payload[30] == 0 && n.Payload[31] == 0 && n.Payload[32] == 0
            && System.Text.Encoding.ASCII.GetString(n.Payload.Skip(5).Take(3).ToArray()) == "Zed"));
    }

    [Fact]
    public void TheBlock_IsKeptWhenAPlayerLeavesTheMap_AndForgottenWhenTheSessionEnds()
    {
        var (a, b) = (Player(1), Player(2));
        _pvp.SetBlocked(b, true);

        _pvp.Leave(b); // every despawn, a warp too

        _pvp.IsBlocked(2).Should().BeTrue();
        _pvp.Forget(b); // logout, quit, lost connection
        _pvp.IsBlocked(2).Should().BeFalse();
        _pvp.Request(a, b);
        ShouldHaveBeenTold(a, Say(a, Texts.Duels.ChallengeSent, b.Name));
    }

    [Fact]
    public void ABlockedPlayer_CanStillChallenge_ButTheOneWaitingForHimWasTurnedDown()
    {
        var (a, b) = (Player(1), Player(2));
        _pvp.Request(a, b);
        _pvp.SetBlocked(b, true);

        _pvp.Request(b, a); // his own challenge: a new one, not the answer to the old

        _pvp.CanAttack(a, b).Should().BeFalse();
        _pvp.IsFight(1, 2).Should().BeFalse();
    }

    [Fact]
    public void TheSamePartyCheck_RunsAgainWhenTheChallengeIsAccepted()
    {
        var (a, b) = (Player(1), Player(2));
        _pvp.Request(a, b);
        var party = new PartyData { LeaderId = 1 };
        a.Party.Returns(party);
        b.Party.Returns(party); // they joined one party while the challenge waited

        _pvp.Request(b, a);

        ShouldHaveBeenTold(b, Say(b, Texts.Duels.SameParty, a.Name));
        _pvp.CanAttack(a, b).Should().BeFalse();
        _pvp.IsFight(1, 2).Should().BeFalse();
    }
}

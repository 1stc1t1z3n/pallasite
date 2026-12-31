using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Matches;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>AR-02, the part that needs no warp: who may hit and help whom in a match, what a death in it scores, what it refuses</summary>
public class MatchRulesTests
{
    private static (TickWorld World, MatchRegistry Registry, Match Match, PlayerEntity A1, PlayerEntity A2, PlayerEntity B1) NewMatch(Random? dice = null)
    {
        var world = new TickWorld(mobs: 1, players: 3, dice: dice);
        var (a1, a2, b1) = (world.Players[0], world.Players[1], world.Players[2]);
        world.Tick(0);
        for (var i = 0; i < world.Players.Count; i++) world.Players[i].Player.Id = (uint)(101 + i); // the test world gives all the same id
        var match = new Match(1, [a1.Player.Id, a2.Player.Id], [b1.Player.Id]) { State = MatchState.Round };
        var registry = world.Get<MatchRegistry>();
        registry.Add(match).Should().BeTrue();
        return (world, registry, match, a1, a2, b1);
    }

    [Fact]
    public void InARound_OnlyTheOpponentsMayHit_WhateverTheKingdom()
    {
        var (world, _, _, a1, a2, b1) = NewMatch();
        using var _w = world;
        var pvp = world.Get<PvpManager>();
        a1.Player.Empire = b1.Player.Empire = a2.Player.Empire; // one kingdom for all of them

        pvp.CanAttack(a1, b1).Should().BeTrue("opposite teams, same kingdom");
        pvp.CanAttack(b1, a2).Should().BeTrue();
        pvp.CanAttack(a1, a2).Should().BeFalse("the partner");
        a2.Player.Empire = EEmpire.JINNO;
        b1.Player.Empire = EEmpire.JINNO;
        a1.Player.Empire = EEmpire.SHINSOO;
        pvp.CanAttack(a1, a2).Should().BeFalse("another kingdom, the same team: the match decides");
    }

    [Theory]
    [InlineData(MatchState.Waiting)]
    [InlineData(MatchState.Countdown)]
    [InlineData(MatchState.Ended)]
    public void OutsideARound_NobodyMayHit(MatchState state)
    {
        var (world, _, match, a1, _, b1) = NewMatch();
        using var _w = world;
        match.State = state;

        world.Get<PvpManager>().CanAttack(a1, b1).Should().BeFalse();
    }

    [Fact]
    public void ADeadPlayerCannotBeHit_OrHit_AndOneInAMatchWithOneOutsideIsRefused()
    {
        var (world, registry, _, a1, _, b1) = NewMatch();
        using var _w = world;
        var pvp = world.Get<PvpManager>();
        var monster = world.AnyMonster;

        b1.Damage(monster, EDamageType.NORMAL, int.MaxValue);
        b1.Dead.Should().BeTrue();
        pvp.CanAttack(a1, b1).Should().BeFalse("one dead");
        pvp.CanAttack(b1, a1).Should().BeFalse();

        registry.Remove(registry.Of(a1.Player.Id)!);
        pvp.InMatch(a1).Should().BeFalse();
        pvp.CanAttack(a1, b1).Should().BeFalse("outside a match the usual rules: the same kingdom, no duel");
    }

    [Fact]
    public void AKillInAMatch_IsNoMurder_NoDuel_NoAlignmentLost_AndNoLuckyLine()
    {
        var (world, _, _, a1, _, b1) = NewMatch(new FixedRandom((_, max) => max)); // nobody is spared by a roll
        using var _w = world;
        a1.Player.Empire = b1.Player.Empire;
        var before = (a1.Alignment, b1.Alignment);

        b1.Damage(a1, EDamageType.NORMAL, int.MaxValue);

        b1.Dead.Should().BeTrue();
        (a1.Alignment, b1.Alignment).Should().Be(before, "one kingdom, no duel: outside a match this is a murder");
        world.Get<PvpManager>().InDuel(a1, b1).Should().BeFalse();
    }

    [Fact]
    public void AHealOrABuff_GoesToTheOwnTeamOnly_NotToAnOpponentOfTheSameKingdom()
    {
        var (world, _, _, a1, a2, b1) = NewMatch();
        using var _w = world;
        foreach (var p in new[] { a1, a2, b1 }) (p.PositionX, p.PositionY, p.Player.Empire) = (a1.PositionX, a1.PositionY, a1.Player.Empire);
        world.Tick(0);
        var skill = new SkillData { Id = (Pallasite.API.Game.Types.Skills.ESkill)1 };

        a1.CanSupport(a2, skill).Should().BeTrue("the partner");
        a1.CanSupport(b1, skill).Should().BeFalse("the opponent of the same kingdom");
        a2.Player.Empire = EEmpire.JINNO;
        a1.Player.Empire = EEmpire.SHINSOO;
        a1.CanSupport(a2, skill).Should().BeTrue("another kingdom, the same team");
    }

    [Fact]
    public void TheTwoRestarts_AreRefusedInAMatch_WithAText_AndGoOnOutside()
    {
        var (world, registry, match, a1, _, b1) = NewMatch();
        using var _w = world;
        b1.Damage(a1, EDamageType.NORMAL, int.MaxValue);
        world.Connections[2].Log = [];

        b1.Respawn(false);
        b1.Respawn(true);

        b1.Dead.Should().BeTrue("both restarts are refused");
        world.Connections[2].Log!.Count(t => t == typeof(ChatOutcoming)).Should().Be(2);

        registry.Remove(match);
        world.Tick(10_000); // outside, the wait after the death of Game:Restart counts as for anybody
        b1.Respawn(false);
        b1.Dead.Should().BeFalse();
    }

    [Fact]
    public void TheOpponentsAreAnnouncedWithTheDuelPacket_AtTheStartOfARound_AndTakenBackAtTheEnd()
    {
        var (world, _, match, a1, a2, b1) = NewMatch();
        using var _w = world;
        foreach (var c in world.Connections) c.Log = [];

        MatchRules.AnnounceOpponents(match, world.World, on: true);

        world.Connections[0].Log!.Count(t => t == typeof(Pvp)).Should().Be(1, "one opponent");
        world.Connections[1].Log!.Count(t => t == typeof(Pvp)).Should().Be(1);
        world.Connections[2].Log!.Count(t => t == typeof(Pvp)).Should().Be(2, "two opponents");
        foreach (var c in world.Connections) c.Log = [];

        MatchRules.AnnounceOpponents(match, world.World, on: false);

        world.Connections.Sum(c => c.Log!.Count(t => t == typeof(Pvp))).Should().Be(4);
        _ = (a1, a2, b1);
    }

    [Fact]
    public void ACharacterCannotBeInTwoMatches()
    {
        var (world, registry, _, a1, _, _) = NewMatch();
        using var _w = world;

        registry.Add(new Match(2, [a1.Player.Id], [999])).Should().BeFalse();
        registry.Of(999).Should().BeNull("nothing of the refused one stays");
    }

    [Fact]
    public void Any_CountsTheCharactersIn_ARefusedMatchAddsNone_EachWayOutTakesOne()
    {
        var registry = new MatchRegistry();
        registry.Any.Should().BeFalse("with nobody in a match a hit asks nothing of the matches");
        var match = new Match(1, [1, 2], [3]);
        registry.Add(match).Should().BeTrue();
        registry.Add(new Match(2, [3], [4])).Should().BeFalse();
        registry.Any.Should().BeTrue();

        registry.Remove(match, 1);
        registry.Remove(match, 1); // gone already: not counted twice
        registry.Remove(match);
        registry.Any.Should().BeFalse();
        registry.Add(new Match(2, [3], [4])).Should().BeTrue();
        registry.Any.Should().BeTrue();
    }

    [Theory]
    [InlineData(MatchState.Waiting, true)]
    [InlineData(MatchState.Countdown, true)]
    [InlineData(MatchState.Round, true)]
    [InlineData(MatchState.Ended, false)]
    public void ItemsAndRestarts_AreRefusedFromTheWaitingOn_NotInTheResult(MatchState state, bool refused)
    {
        var (world, _, match, a1, _, _) = NewMatch();
        using var _w = world;
        match.State = state;

        a1.InRound.Should().Be(refused);
    }

    [Fact]
    public async Task InAMatch_NothingChangesHands_NoGoldNoItemNoPickUp()
    {
        var (world, _, _, a1, _, _) = NewMatch();
        using var _w = world;
        a1.Player.Gold = 1000;
        world.Connections[0].Log = [];
        var ground = NSubstitute.Substitute.For<Pallasite.API.IGroundItem>();

        await a1.DropGoldAsync(100);
        a1.Player.Gold.Should().Be(1000, "no yang is dropped in a match");
        await a1.PickupAsync(ground);
        world.Connections[0].Log!.Count(t => t == typeof(ChatOutcoming)).Should().Be(2, "each refusal is told: the yang and the pick up");
        await a1.DropItemAsync(new Pallasite.API.Core.Models.ItemInstance { Count = 5 }, 1);
        world.Connections[0].Log!.Count(t => t == typeof(ChatOutcoming)).Should().Be(3, "and the item");
    }

    [Theory]
    [InlineData(2, 1, 0, "2-1")]
    [InlineData(1, 2, 1, "2-1")] // the second team is named: its number comes first
    [InlineData(0, 1, -1, "0-1")] // a drawn round: nobody is named, the order of the teams stays
    [InlineData(1, 1, -1, "1-1")] // a drawn match
    public void TheScore_HasTheNamedTeamsNumberFirst(int first, int second, int winner, string expected) =>
        WorldMatchHost.Standing([first, second], winner).Should().Be(expected);
}

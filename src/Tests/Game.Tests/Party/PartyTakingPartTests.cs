#pragma warning disable CA5394 // a seeded, repeatable simulation: not security
using AwesomeAssertions;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>S2-68: who shares the experience of a party's kill: the ones that took part in the last minutes (docs/design/social/party-taking-part.md)</summary>
public class PartyTakingPartTests
{
    internal static TickWorld Party(int members = 3)
    {
        var world = new TickWorld(mobs: 1, players: members);
        var mob = (MonsterEntity)world.AnyMonster;
        for (var i = 0; i < members; i++) world.Players[i].Player.Id = (uint)(i + 1);
        var party = new PartyData
        {
            LeaderId = 1,
            Members = [.. world.Players.Select(p => new PartyMember(p.Player.Id, p.Name))],
        };
        foreach (var player in world.Players)
        {
            player.SetParty(party);
            player.Map = mob.Map;
            player.PositionX = mob.PositionX;
            player.PositionY = mob.PositionY;
        }

        return world;
    }

    private static int Sharing(TickWorld world)
    {
        var killer = world.Players[0];
        var count = killer.NearPartyMembers(world.AnyMonster, killer.NearBuffer);
        for (var i = 0; i < count; i++) killer.NearBuffer[i] = null;
        return count;
    }

    [Fact]
    public void TheDefaults_AreTwoMinutesAndFiveMinutes_AndAreValidated()
    {
        var rates = new RatesOptions();
        (rates.PartyTakePartSeconds, rates.PartyBlessingMaxSeconds).Should().Be((120, 300));
        rates.IsValid.Should().BeTrue();
        new RatesOptions { PartyTakePartSeconds = -1 }.IsValid.Should().BeFalse();
        new RatesOptions { PartyBlessingMaxSeconds = 3601 }.IsValid.Should().BeFalse();
        new RatesOptions { PartyTakePartSeconds = 0 }.IsValid.Should().BeTrue("0 turns the rule off");
    }

    [Fact]
    public void WhoDidNothing_SharesNothing_AndTheKillerIsAlwaysThere()
    {
        using var world = Party();
        world.Players[0].TookPart();
        Sharing(world).Should().Be(1);
    }

    [Fact]
    public void WhoJustArrived_ShareNothing_AndIsToldOnlyAfterTheTwoMinutes()
    {
        using var world = Party();
        world.Connections[1].Packets = [];
        world.Players[0].TookPart();
        world.Players[1].JustArrived(); // came to this map or copy now
        Sharing(world).Should().Be(1, "he has done nothing: no share, not even in the first seconds");
        world.Tick(119_000);
        world.Players[0].TookPart();
        Sharing(world).Should().Be(1);
        Told(world, 1).Should().Be(0, "it would not be true yet");

        world.Tick(2_000);
        world.Players[0].TookPart();
        Sharing(world).Should().Be(1);
        Told(world, 1).Should().Be(1, "two minutes have passed since he came");
    }

    [Fact]
    public void WhoJoinsAPartyAgain_StartsTheCountAgain_ButTheSameOneDoesNot()
    {
        using var world = Party();
        world.Connections[2].Packets = [];
        world.Tick(300_000);
        world.Players[0].TookPart();
        var other = new PartyData { LeaderId = 1, Members = [.. world.Players.Select(p => new PartyMember(p.Player.Id, p.Name))] };
        world.Players[2].SetParty(other);
        Sharing(world).Should().Be(1);
        Told(world, 2).Should().Be(0, "he has just joined");
        world.Tick(60_000);
        world.Players[2].SetParty(other); // the same party again is not a new joining
        world.Tick(61_000);
        world.Players[0].TookPart();
        Sharing(world).Should().Be(1);
        Told(world, 2).Should().Be(1);
    }

    private static int Told(TickWorld world, int player) =>
        world.Connections[player].Packets!.OfType<ChatOutcoming>().Count(m => m.Message.Contains("2 min", StringComparison.Ordinal));

    [Fact]
    public void WhoTookPartInTheLastTwoMinutes_Shares_AndStopsAfterThem()
    {
        using var world = Party();
        foreach (var p in world.Players) p.TookPart();
        Sharing(world).Should().Be(3);

        world.Tick(119_000);
        Sharing(world).Should().Be(3, "119 seconds after");
        world.Tick(2_000);
        Sharing(world).Should().Be(1, "121 seconds after only the killer is left");
    }

    [Fact]
    public void WhoIsStillTakingPart_StaysInTheCount_AndTheBonusSeesIt()
    {
        using var world = Party();
        world.Players[0].TookPart();
        world.Players[1].TookPart();
        Sharing(world).Should().Be(2, "the third took no part and does not count for the bonus");
    }

    [Fact]
    public void AHitOnAMonster_IsTakingPart_AHitOnAPlayer_IsNot()
    {
        using var world = Party();
        var mob = (MonsterEntity)world.AnyMonster;
        world.Players[1].IsTakingPart.Should().BeFalse();

        mob.Damage(world.Players[1], EDamageType.NORMAL, 1);

        world.Players[1].IsTakingPart.Should().BeTrue();
        world.Players[2].Damage(world.Players[0], EDamageType.NORMAL, 1);
        world.Players[0].IsTakingPart.Should().BeFalse("hitting or being hit by a player is not taking part");
        world.Players[2].IsTakingPart.Should().BeFalse();
    }

    [Fact]
    public void BeingHitByAMonster_IsTakingPart()
    {
        using var world = Party();
        var mob = (MonsterEntity)world.AnyMonster;

        world.Players[2].Damage(mob, EDamageType.NORMAL, 1);

        world.Players[2].IsTakingPart.Should().BeTrue();
    }

    [Fact]
    public void ABlessing_CountsForItsTime_BetweenTheUsualAndTheLongest()
    {
        using var world = Party();
        var p = world.Players[1];
        p.TookPartByBlessing(30);
        world.Tick(119_000);
        p.IsTakingPart.Should().BeTrue("at least the usual time");
        world.Tick(2_000);
        p.IsTakingPart.Should().BeFalse();

        p.TookPartByBlessing(10_000);
        world.Tick(299_000);
        p.IsTakingPart.Should().BeTrue("at most five minutes, however long the blessing is");
        world.Tick(2_000);
        p.IsTakingPart.Should().BeFalse();
    }

    [Fact]
    public void ASmallerAct_DoesNotShortenALongerOne()
    {
        using var world = Party();
        var p = world.Players[1];
        p.TookPartByBlessing(250);
        p.TookPart();
        world.Tick(200_000);
        p.IsTakingPart.Should().BeTrue();
    }

    [Fact]
    public void WithTheRuleOff_EverybodyNearShares()
    {
        using var world = Party();
        var rates = typeof(PlayerEntity).GetField("_rates", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        foreach (var p in world.Players) ((RatesOptions)rates.GetValue(p)!).PartyTakePartSeconds = 0;

        Sharing(world).Should().Be(3);
    }

    [Fact]
    public void WhoIsNotTakingPart_IsToldOnce_UntilItTakesPartAgain()
    {
        using var world = Party();
        var killer = world.Players[0];
        killer.TookPart();
        var other = world.Players[1];
        world.Connections[1].Packets = [];
        var told = () => world.Connections[1].Packets!.Count;
        world.Tick(121_000); // the two minutes since he joined have passed: only then is it true
        killer.TookPart();
        var before = told();

        Sharing(world);
        var first = told();
        Sharing(world);

        first.Should().BeGreaterThan(before, "told the first time");
        told().Should().Be(first, "and not again");

        other.TookPart();
        world.Tick(121_000);
        killer.TookPart();
        Sharing(world);
        told().Should().BeGreaterThan(first, "told again after taking part in between");
    }

    [Fact]
    public void ChangingMap_AndLeavingTheGame_ForgetWhatWasDone()
    {
        using var world = Party();
        var (a, b) = (world.Players[1], world.Players[2]);
        a.TookPart();
        b.TookPart();

        a.EnterAt(null);
        b.Disconnect();

        a.IsTakingPart.Should().BeFalse("a new map");
        b.IsTakingPart.Should().BeFalse("a logout");
    }

    [Fact]
    public void AMemberWhoStoodStill_IsToldOnceInTwoMinutes_AndNotAgainByTheNextKill()
    {
        using var world = Party();
        world.Connections[1].Packets = [];
        foreach (var p in world.Players) p.TookPart();
        world.Tick(121_000); // two minutes and a second on a false clock
        world.Players[0].TookPart(); // only the killer fights on

        Sharing(world).Should().Be(1);
        var first = world.Connections[1].Packets!.Count;
        Sharing(world);
        Sharing(world);

        first.Should().BeGreaterThan(0);
        world.Connections[1].Packets!.Count.Should().Be(first);
    }

    [Fact]
    public void WhoIsTakingPart_FollowsTheLatestEnd_OverARandomListOfActsAndWaits()
    {
        var random = new Random(68);
        for (var round = 0; round < 50; round++)
        {
            using var world = Party(1);
            var p = world.Players[0];
            double now = 0, until = double.NegativeInfinity;
            for (var step = 0; step < 40; step++)
            {
                switch (random.Next(3))
                {
                    case 0:
                        p.TookPart();
                        until = Math.Max(until, now + 120_000);
                        break;
                    case 1:
                        var s = random.Next(0, 2000);
                        p.TookPartByBlessing(s);
                        until = Math.Max(until, now + Math.Clamp(s, 120, 300) * 1000);
                        break;
                    default:
                        var ms = random.Next(1, 150_000);
                        world.Tick(ms);
                        now += ms;
                        break;
                }

                p.IsTakingPart.Should().Be(now <= until, $"round {round} step {step}");
            }
        }
    }

    [Fact]
    public void ADeadMember_DoesNotLoseWhatItDid()
    {
        using var world = Party();
        var p = world.Players[1];
        p.TookPart();
        p.IsTakingPart.Should().BeTrue();
        // dying does not clear it: only a change of map or leaving the game does (the entity ends there)
        p.Health = 0;
        p.IsTakingPart.Should().BeTrue();
    }
}

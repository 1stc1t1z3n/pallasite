using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>A duel is not asked nor accepted while either player stands in a zone without PvP: nobody could strike in it</summary>
public class DuelSafeZoneTests
{
    private static string Refusal(PlayerEntity to) => Texts.Duels.SafeZone.Format(to.Language);

    private static bool Told(PlayerEntity player, string line) =>
        ((FakeConnection)player.Connection).Packets!.OfType<ChatOutcoming>().Any(c => c.Message == line);

    private static TickWorld World(Func<Coordinates, EMapAttributes> ground)
    {
        var world = new TickWorld(mobs: 0, players: 2, ground: ground, firstPlayerId: 1000);
        foreach (var p in world.Players) ((FakeConnection)p.Connection).Packets = [];
        var (a, b) = (world.Players[0], world.Players[1]);
        (b.PositionX, b.PositionY) = (a.PositionX + 100, a.PositionY);
        return world;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NoDuelIsAsked_WhicheverOfTheTwoStandsInTheZone(bool askerInside)
    {
        var zoneX = int.MaxValue; // east of it: no PvP
        using var world = World(c => c.X >= zoneX ? EMapAttributes.NON_PVP : EMapAttributes.NONE);
        var (asker, other) = (world.Players[0], world.Players[1]);
        var start = asker.PositionX;
        zoneX = start + 50;
        (asker.PositionX, other.PositionX) = askerInside ? (start + 100, start) : (start, start + 100);
        other.PositionY = asker.PositionY;
        var pvp = world.Get<PvpManager>();

        pvp.Request(asker, other);
        pvp.Request(other, asker);

        pvp.IsDueling(asker).Should().BeFalse();
        Told(asker, Refusal(asker)).Should().BeTrue("the asker is told why");
        Told(other, Refusal(other)).Should().BeTrue("so is the one who tried to answer");
    }

    [Fact]
    public void AChallengeIsNotAccepted_OnceOneWalkedIntoTheZone_AndIsAfterHeLeaves()
    {
        var zone = false;
        using var world = World(_ => zone ? EMapAttributes.NON_PVP : EMapAttributes.NONE);
        var (asker, other) = (world.Players[0], world.Players[1]);
        var pvp = world.Get<PvpManager>();
        pvp.Request(asker, other);

        zone = true; // he walks in before answering
        pvp.Request(other, asker);
        pvp.IsDueling(asker).Should().BeFalse("the answer is refused");
        Told(other, Refusal(other)).Should().BeTrue();

        zone = false; // and out again: the ask still stands
        pvp.Request(other, asker);
        pvp.IsDueling(asker).Should().BeTrue();
    }
}

using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.Game.PlayerUtils;
using Pallasite.API.Packets;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The push (docs/design/monsters/monster-skills.md): the server moves an entity along a line and the place where it ends is always the server's</summary>
public class PushTests
{
    private static (TickWorld World, PlayerEntity Victim, Map Map) Setup(Func<Coordinates, EMapAttributes>? ground = null)
    {
        var world = new TickWorld(mobs: 0, players: 2, ground: ground);
        var victim = world.Players[0];
        victim.Health = int.MaxValue;
        world.Tick(0);
        foreach (var c in world.Connections) c.Packets = [];
        return (world, victim, (Map)victim.Map!);
    }

    private static int OriginX => 50000;

    [Fact]
    public void AFreeLine_ThrowsTheVictimTheWholeDistance_AndTellsTheOthers()
    {
        var (world, victim, _) = Setup();
        using var _w = world;
        var (x, y) = (victim.PositionX, victim.PositionY);

        victim.Push(x - 100, y, 200).Should().BeTrue();

        (victim.PositionX, victim.PositionY).Should().Be((x + 200, y));
        foreach (var connection in world.Connections)
        {
            var packet = connection.Packets!.OfType<SyncPositionOut>().Should().ContainSingle().Which;
            BinaryPrimitives.ReadUInt32LittleEndian(packet.Data).Should().Be(victim.Vid);
            BinaryPrimitives.ReadInt32LittleEndian(packet.Data.AsSpan(4)).Should().Be(x + 200);
        }
    }

    [Fact]
    public void AThinWall_StopsTheVictimBeforeIt()
    {
        var (world, victim, _) = Setup(c => c.X >= OriginX + 100 && c.X < OriginX + 150 ? EMapAttributes.BLOCK : EMapAttributes.NONE);
        using var _w = world;
        victim.Move(OriginX, 50000);

        victim.Push(OriginX - 100, 50000, 300).Should().BeTrue();

        victim.PositionX.Should().Be(OriginX + 75, "the last step before the wall");
    }

    [Fact]
    public void AWallRightNextToTheVictim_MeansNoPush_AndNothingIsSent()
    {
        var (world, victim, _) = Setup(c => c.X >= OriginX + 20 && c.X < OriginX + 200 ? EMapAttributes.BLOCK : EMapAttributes.NONE);
        using var _w = world;
        victim.Move(OriginX, 50000);

        victim.Push(OriginX - 100, 50000, 300).Should().BeFalse();

        victim.PositionX.Should().Be(OriginX);
        world.Connections.Should().OnlyContain(c => !c.Packets!.OfType<SyncPositionOut>().Any());
    }

    [Fact]
    public void AZoneWithoutPvp_IsNeverEntered()
    {
        var (world, victim, _) = Setup(c => c.X >= OriginX + 100 ? EMapAttributes.NON_PVP : EMapAttributes.NONE);
        using var _w = world;
        victim.Move(OriginX, 50000);

        victim.Push(OriginX - 100, 50000, 300);

        victim.PositionX.Should().Be(OriginX + 75);
    }

    [Fact]
    public void APlayerWhoTradesOrKeepsAShop_IsNotPushed()
    {
        var (world, victim, _) = Setup();
        using var _w = world;
        var x = victim.PositionX;

        victim.Trade = (Trade)RuntimeHelpers.GetUninitializedObject(typeof(Trade));
        victim.Push(x - 100, victim.PositionY, 200).Should().BeFalse();
        victim.Trade = null;

        victim.OwnShop = (Pallasite.Game.Shops.PrivateShop)RuntimeHelpers.GetUninitializedObject(typeof(Pallasite.Game.Shops.PrivateShop));
        victim.Push(x - 100, victim.PositionY, 200).Should().BeFalse();
        victim.OwnShop = null;

        victim.Visiting = (Pallasite.Game.Shops.PrivateShop)RuntimeHelpers.GetUninitializedObject(typeof(Pallasite.Game.Shops.PrivateShop));
        victim.Push(x - 100, victim.PositionY, 200).Should().BeFalse();
        victim.PositionX.Should().Be(x);
        victim.Visiting = null;
    }

    [Fact]
    public void OnePushInATick_AndTheCooldownOfTheBosses()
    {
        var (world, victim, _) = Setup();
        using var _w = world;
        var x = victim.PositionX;

        victim.Push(x - 100, victim.PositionY, 100).Should().BeTrue();
        victim.Push(x - 100, victim.PositionY, 100).Should().BeFalse("a second one in the same tick");
        world.Tick(0);
        victim.Push(x - 100, victim.PositionY, 100).Should().BeTrue("the next tick, for a push without a cooldown");

        var wait = TimeSpan.FromSeconds(1);
        world.Tick(0);
        victim.Push(0, victim.PositionY, 100, cooldown: wait, now: world.NextContext(1100).Timestamp).Should().BeTrue("the last push was over a second ago");
        world.Tick(0);
        victim.Push(0, victim.PositionY, 100, cooldown: wait, now: world.NextContext(500).Timestamp).Should().BeFalse("0.5 s after the last one");
        world.Tick(0);
        victim.Push(0, victim.PositionY, 100, cooldown: wait, now: world.NextContext(600).Timestamp).Should().BeTrue("1.1 s after");
    }

    [Fact]
    public void APushWithoutATime_StillCountsForTheCooldownOfTheNextBossPush()
    {
        var (world, victim, _) = Setup();
        using var _w = world;
        var wait = TimeSpan.FromSeconds(1);
        victim.Push(0, victim.PositionY, 100, cooldown: wait, now: world.NextContext(0).Timestamp).Should().BeTrue();
        world.Tick(0);
        world.NextContext(400);
        victim.Push(0, victim.PositionY, 100).Should().BeTrue("a player's skill has no cooldown");
        world.Tick(0);

        victim.Push(0, victim.PositionY, 100, cooldown: wait, now: world.NextContext(600).Timestamp).Should().BeFalse("0.6 s after the skill's push");
    }

    [Fact]
    public void InACopy_NeverIntoTheNeighbourhoodOfTheEntry_AndAwayFromItIsFree()
    {
        var (world, victim, map) = Setup();
        using var _w = world;
        victim.Move(OriginX, 50000);
        victim.CopyPlace = new Place(1, map, (OriginX + 600, 50000), (0, 0));

        victim.Push(OriginX - 100, 50000, 500).Should().BeTrue();
        victim.PositionX.Should().Be(OriginX + 300, "300 from the entry and no closer");

        world.Tick(0);
        victim.Push(OriginX + 500, 50000, 100).Should().BeTrue("away from the entry, inside its neighbourhood, nothing stops it");
        victim.PositionX.Should().BeLessThan(OriginX + 300);
    }

    [Fact]
    public void ThePushedMovement_KeepsItsBudget_AndTheReportsInFlightAreNotCounted()
    {
        var check = new MovementValidator(0, 0);
        check.Check(250, 0, 0, 0.1, null).Should().Be(MovementVerdict.Accepted); // budget 300 -> 50
        check.Pushed(250, 0, 1000, 0, 0);
        check.AnchorX.Should().Be(1000);

        // the client still reports from before the push: too far for the budget, but inside the window: dropped, not a correction
        check.Check(250, 0, 100, 0.1, null).Should().Be(MovementVerdict.Ignored);
        // a report from afar is not one of those in flight: it counts, the window or not
        check.Check(250, 4000, 200, 0.1, null).Should().Be(MovementVerdict.Corrected);
        // no free budget: a hop of 800 from the pushed place is refused all the same, for good once the window is over
        check.Check(1800, 0, 3000, 0.1, null).Should().Be(MovementVerdict.Corrected);
    }

    [Fact]
    public void AfterOneThrowAndAfterTwo_TheLateReportsAreNotCounted()
    {
        var check = new MovementValidator(0, 0);
        check.Check(250, 0, 0, 0.01, null).Should().Be(MovementVerdict.Accepted);
        check.Pushed(250, 0, 1000, 0, 0);
        check.Thrown(0);
        check.Check(250, 0, 1400, 0.01, null).Should().Be(MovementVerdict.Ignored);

        check.Pushed(1000, 0, 1600, 0, 1000); // the next move of the boss, one hold later
        check.Thrown(1000);
        check.Check(250, 0, 1100, 0.01, null).Should().Be(MovementVerdict.Ignored, "from before the first throw");
        check.Check(1000, 0, 2400, 0.001, null).Should().Be(MovementVerdict.Ignored, "from between the two, and the window of the second throw is its own");
        check.Check(250, 0, 2600, 0.001, null).Should().Be(MovementVerdict.Corrected, "after it, it counts");
    }

    /// <summary>Two throws that turn a corner: only the line before covers a report from the first one, and nothing covers one far from both</summary>
    [Theory]
    [InlineData(1000, true)] // the first window is open: its line is kept
    [InlineData(5000, false)] // it is long over: there is no line before
    public void TheLineBefore_CountsOnlyWhenItsWindowWasOpen(int secondAt, bool kept)
    {
        var check = new MovementValidator(0, 0);
        check.Check(250, 0, 0, 0.001, null).Should().Be(MovementVerdict.Accepted);
        check.Pushed(250, 0, 1000, 0, 0);
        check.Thrown(0);
        check.Pushed(1000, 0, 1000, 1000, secondAt);
        check.Thrown(secondAt);

        check.Check(400, 0, secondAt + 100, 0.0001, null).Should().Be(kept ? MovementVerdict.Ignored : MovementVerdict.Corrected);
        if (!kept) return; // the correction just made drops what follows
        check.Check(-3000, 3000, secondAt + 200, 0.0001, null).Should().Be(MovementVerdict.Corrected, "far from both lines, the window open or not");
    }

    [Fact]
    public void AChainOfPushes_DoesNotKeepTheWindowOpen()
    {
        var check = new MovementValidator(0, 0);
        check.Check(250, 0, 0, 0.01, null).Should().Be(MovementVerdict.Accepted);
        check.Pushed(250, 0, 1000, 0, 0);
        check.Pushed(1000, 0, 1600, 0, 1000); // hit again inside the window: the line is the new one, the end is not later
        check.Check(1000, 0, 1400, 0.01, null).Should().Be(MovementVerdict.Ignored, "near the line of the second push, inside the window");
        check.Check(1000, 0, 1600, 0.01, null).Should().Be(MovementVerdict.Corrected, "the window of the first push is over: a push does not renew it");
    }
}

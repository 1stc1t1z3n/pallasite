using AwesomeAssertions;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>S2-114: how long the body of a monster stays on the map (docs/project/classic-parity.md: 5 s, our choice)</summary>
public sealed class BodyStaysTests
{
    [Fact]
    public void ABody_StaysFor5Seconds_AndThenLeavesTheMap()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var monster = world.Monsters[0];
        bool OnTheMap() => world.Players[0].Map!.Entities.Contains(monster);
        monster.Die();
        world.Tick(10); // the body is timed from the first tick that finds it dead

        // a removal is done by the tick after the one that asks for it: each look is one tick later than the time it is about
        world.Tick(4980);
        world.Tick(10);
        OnTheMap().Should().BeTrue("nothing had asked for its removal 4.98 s after it began to lie");

        world.Tick(10); // 5 s
        world.Tick(10);
        OnTheMap().Should().BeFalse("5 s are over");
    }
}

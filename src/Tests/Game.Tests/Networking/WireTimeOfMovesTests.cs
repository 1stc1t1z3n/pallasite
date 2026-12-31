using AwesomeAssertions;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Packets;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>A monster's step carries the 32-bit wire time, which wraps after 2^32 ms of uptime; it stopped at uint.MaxValue</summary>
public class WireTimeOfMovesTests
{
    private const long Wrap = 1L << 32;

    [Theory]
    [InlineData(-1000, uint.MaxValue - 999)]
    [InlineData(1000, 1000u)]
    public void AMonstersStep_CarriesTheWrappedTime(long fromTheWrapMs, uint expected)
    {
        using var world = new TickWorld(mobs: 1, players: 1, spreadMobs: true, dice: new Random(1));
        var mob = world.Monsters[0];
        world.Players[0].Move(mob.PositionX + 100, mob.PositionY); // in its view: the step is sent to it
        world.Tick(10);
        var seen = world.Connections[0];
        seen.Packets = [];
        world.NextContext(Wrap + fromTheWrapMs - world.Get<ServerClock>().Elapsed.TotalMilliseconds);

        mob.Goto(mob.PositionX + 300, mob.PositionY, world.Now);

        var step = seen.Packets!.OfType<CharacterMoveOut>().Last(p => p.Vid == mob.Vid);
        ((long)step.Time).Should().BeCloseTo(expected, 1);
    }
}

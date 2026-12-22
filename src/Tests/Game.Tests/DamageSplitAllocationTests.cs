using AwesomeAssertions;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// Allocation guard for the damage split (rule 5), in the style of <see cref="PartyExperienceAllocationTests"/>: the table is in
/// the monster, so a hit that is recorded and the working out of who owns the drops allocate nothing, in short runs of hits
/// and resolutions alternated (the way a fight goes).
/// </summary>
public class DamageSplitAllocationTests
{
    [Fact]
    public void RecordingHits_AndWorkingOutTheOwner_AllocateNothing_InAlternatedShortRuns()
    {
        using var world = new TickWorld(mobs: 1, players: 3);
        var mob = (MonsterEntity)world.AnyMonster;
        for (var i = 0; i < world.Players.Count; i++)
        {
            var p = world.Players[i];
            p.Player.Id = (uint)(i + 1);
            p.Map = mob.Map;
            p.PositionX = mob.PositionX;
            p.PositionY = mob.PositionY;
        }

        void Fight()
        {
            for (var run = 0; run < 3; run++)
            {
                for (var i = 0; i < 4; i++)
                {
                    mob.RecordHit(world.Players[(run + i) % 3]);
                    mob.OnDamageDealt(world.Players[(run + i) % 3], 1);
                }

                mob.DropOwner();
            }
        }

        for (var i = 0; i < 100; i++) Fight(); // JIT
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) Fight();
        (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
        mob.DropOwner().Should().NotBeNull();
    }
}

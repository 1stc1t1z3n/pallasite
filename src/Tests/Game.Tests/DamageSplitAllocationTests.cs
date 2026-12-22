using AwesomeAssertions;
using Pallasite.API.Game.Party;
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
    public void ABigFight_TwentyAttackersOnAStone_AllocatesNothingPerHitOnceItsTableIsThere()
    {
        var table = new Pallasite.Game.DamageTable();
        for (uint i = 0; i < 20; i++) table.Add(i, i % 3, 1); // the bigger table is rented once, here
        for (var i = 0; i < 100; i++) table.Add((uint)(i % 20), (uint)(i % 20) % 3, 1);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 100_000; i++) table.Add((uint)(i % 40), (uint)(i % 40) % 3, 1, i % 1000 == 0);
        (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
        table.Release();
    }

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
                    mob.OnDamageDealt(world.Players[(run + i) % 3], 1, false);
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

    [Fact]
    public void AParty_FormedAfterTheDamage_DoesNotChangeWhoDidTheMost()
    {
        using var world = new TickWorld(mobs: 1, players: 3);
        var mob = (MonsterEntity)world.AnyMonster;
        var (a, b, c) = (world.Players[0], world.Players[1], world.Players[2]);
        for (var i = 0; i < 3; i++)
        {
            var p = world.Players[i];
            p.Player.Id = (uint)(i + 1);
            p.Map = mob.Map;
            p.PositionX = mob.PositionX;
            p.PositionY = mob.PositionY;
        }

        void Hit(PlayerEntity p, int damage)
        {
            mob.RecordHit(p);
            mob.OnDamageDealt(p, damage, false);
        }

        Hit(a, 100);
        Hit(b, 60);
        Hit(c, 60);
        var party = new PartyData
        {
            LeaderId = b.Player.Id,
            Members = [new PartyMember(b.Player.Id, b.Name), new PartyMember(c.Player.Id, c.Name)],
        };
        b.SetParty(party);
        c.SetParty(party);
        Hit(b, 10);
        Hit(c, 10);

        // by the party it is now: 140 against A's 100; by the party it was when the damage was done, A did the most
        mob.DropOwner().Should().BeSameAs(a);
    }
}

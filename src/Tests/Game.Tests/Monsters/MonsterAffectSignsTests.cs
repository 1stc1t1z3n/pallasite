using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>What is on a monster (poison, fire, stun, slow) goes to the players in view as affect flags: once when it changes, nothing when it does not</summary>
public class MonsterAffectSignsTests
{
    private static (TickWorld World, MonsterEntity Mob, FakeConnection Seen) Scene()
    {
        var world = new TickWorld(mobs: 1, players: 1, spreadMobs: true);
        var mob = world.Monsters[0];
        var player = world.Players[0];
        player.Move(mob.PositionX + 100, mob.PositionY);
        world.Tick(10);
        var seen = world.Connections[0];
        seen.Packets = [];
        return (world, mob, seen);
    }

    // without the birth mark, which a monster keeps for life and is no sign of a state
    private const ulong States = ~(ulong)EAffectFlags.SPAWN;

    private static List<ulong> Flags(FakeConnection seen, MonsterEntity mob) =>
        seen.Packets!.OfType<CharacterUpdate>().Where(u => u.Vid == mob.Vid).Select(u => u.Affects & States).ToList();

    [Fact]
    public void AStun_IsToldWhenItBegins_NotAgain_AndWhenItEnds()
    {
        var (world, mob, seen) = Scene();
        using var _ = world;

        mob.StartStun(TimeSpan.FromSeconds(1));
        mob.StartStun(TimeSpan.FromMilliseconds(500)); // shorter than what is on: nothing begins
        Flags(seen, mob).Should().Equal([(ulong)EAffectFlags.STUN]);

        world.Tick(1_200);
        Flags(seen, mob).Should().Equal([(ulong)EAffectFlags.STUN, 0UL], "told once more when it ends");
        world.Tick(1_000);
        Flags(seen, mob).Should().HaveCount(2, "nothing for a monster with no change");
    }

    [Fact]
    public void APoisonAndASlow_ShowTogether_AndAPlayerWhoComesLaterSeesThemFromTheFirstPicture()
    {
        var (world, mob, seen) = Scene();
        using var _ = world;
        mob.StartDamageOverTime(EDamageType.POISON, world.Players[0], 1, 5, TimeSpan.FromSeconds(1));
        mob.StartSlow(TimeSpan.FromSeconds(10), 30);
        Flags(seen, mob).Should().Equal([(ulong)EAffectFlags.POISON, (ulong)(EAffectFlags.POISON | EAffectFlags.SLOW)]);

        var late = new FakeConnection(world.Connections[0].Server) { Packets = [] };
        mob.ShowEntity(late);

        (late.Packets!.OfType<SpawnCharacter>().Single(s => s.Vid == mob.Vid).Affects & States)
            .Should().Be((ulong)(EAffectFlags.POISON | EAffectFlags.SLOW));
    }

    [Fact]
    public void ACuredMonster_IsToldItIsClean_AndAQuietOneIsToldNothing()
    {
        var (world, mob, seen) = Scene();
        using var _ = world;
        world.Tick(1_000);
        Flags(seen, mob).Should().BeEmpty("nothing on it, nothing sent");

        mob.StartStun(TimeSpan.FromSeconds(30));
        mob.RemoveBadStatus();
        Flags(seen, mob).Should().Equal([(ulong)EAffectFlags.STUN, 0UL]);
    }
}

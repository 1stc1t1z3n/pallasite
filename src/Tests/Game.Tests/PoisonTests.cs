using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>Poison and burning: poison hurts to the last life point and no further</summary>
public class PoisonTests
{
    [Theory]
    [InlineData(EDamageType.POISON, true)]
    [InlineData(EDamageType.FIRE, false)]
    public void PoisonNeverKills_ButBurningDoes(EDamageType type, bool alive)
    {
        using var world = new TickWorld(mobs: 1, players: 1, firstPlayerId: 1000);
        var (source, victim) = (world.AnyMonster, world.Players[0]); // a monster's poison: players do not hurt each other here
        victim.Health = 10;

        victim.StartDamageOverTime(type, source, 4, 10, TimeSpan.FromSeconds(1));
        for (var i = 0; i < 1300; i++) world.ServerTick(10);

        victim.Dead.Should().Be(!alive);
        if (alive) victim.Health.Should().Be(1, "10 life, 4 a tick: 6, 2, 1 and then nothing more");
    }

    [Fact]
    public void PoisonOnAMonster_LeavesItOneLife()
    {
        using var world = new TickWorld(mobs: 1, players: 1, firstPlayerId: 1000);
        var mob = (MonsterEntity)world.AnyMonster;
        mob.Health = 3;

        mob.StartDamageOverTime(EDamageType.POISON, world.Players[0], 5, 3, TimeSpan.FromSeconds(1));
        for (var i = 0; i < 500; i++) world.ServerTick(10);

        mob.Dead.Should().BeFalse();
        mob.Health.Should().Be(1);
    }
}

using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.Game.World;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>A tick of poison or fire with nobody behind it (docs/design/damage-split.md)</summary>
public class OrphanTickTests
{
    [Theory]
    [InlineData(false, 90)]
    [InlineData(true, -1)]
    public void ItAsksForASafeZone_AndForNothingOfTheLevelOfWhoItHurts(bool safe, int expected)
    {
        using var world = new TickWorld(0, 1, ground: _ => safe ? EMapAttributes.NON_PVP : EMapAttributes.NONE);
        var player = world.Players[0];
        player.Player.Level = 1;
        player.RefreshPvpMode();
        player.Health = 100;

        var dealt = player.Damage(null, EDamageType.FIRE, 10);

        (safe ? dealt : (int)player.Health).Should().Be(expected);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnAWarGround_ItDoesNothingToAPlayer_AndGoesOut(bool guildWar)
    {
        using var world = new TickWorld(1, 2);
        var (victim, giver) = (world.Players[0], world.Players[1]);
        giver.Player.Id = 99;
        var map = (Map)victim.Map!;
        map.DespawnEntity(giver);
        _ = world.World.DespawnPlayerAsync(giver);
        world.Tick(10);
        (map.ForGuildWar, map.ForWar) = (guildWar, !guildWar);
        victim.Health = 100;
        victim.StartDamageOverTime(EDamageType.FIRE, giver, 500, 3, TimeSpan.FromSeconds(1)).Should().BeTrue();

        victim.UpdateStatus(world.NextContext(1000));

        (victim.Health, victim.IsBurning).Should().Be((100L, false));
    }
}

using AwesomeAssertions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>A player on a map of another kingdom causes 90 % of the damage, cut down, whatever the kind of damage; monsters never</summary>
public sealed class ForeignMapDamageTests
{
    private static (TickWorld World, PlayerEntity Player, MonsterEntity Mob) Start(EEmpire mapOf, EEmpire playerOf, string percent = "90", bool listed = true)
    {
        var settings = new Dictionary<string, string?> { ["Game:Pvp:ForeignMapDamagePercent"] = percent };
        if (listed) settings["Game:Pvp:HomeMaps:test_map"] = mapOf.ToString();
        var world = new TickWorld(mobs: 1, players: 1, firstPlayerId: 1, settings: settings);
        var player = world.Players[0];
        player.Empire = player.Player.Empire = playerOf;
        var mob = (MonsterEntity)world.AnyMonster;
        mob.Stop();
        mob.Health = 1_000_000;
        return (world, player, mob);
    }

    [Theory]
    [InlineData(1000, 900)]
    [InlineData(15, 13)] // 13.5, cut down
    [InlineData(10, 9)]
    [InlineData(1, 0)]
    public void OnAForeignMap_TheHitDoes90Percent(int damage, int expected)
    {
        var (world, player, mob) = Start(EEmpire.JINNO, EEmpire.SHINSOO);
        using var _ = world;

        mob.Damage(player, EDamageType.NORMAL, damage);

        (1_000_000 - mob.Health).Should().Be(expected);
    }

    [Theory]
    [InlineData(EDamageType.NORMAL)]
    [InlineData(EDamageType.NORMAL_RANGE)]
    [InlineData(EDamageType.MELEE)]
    [InlineData(EDamageType.RANGE)]
    [InlineData(EDamageType.POISON)]
    [InlineData(EDamageType.FIRE)]
    [InlineData(EDamageType.SPECIAL)] // the damage a reflecting player sends back
    public void EveryKindOfDamageOfAPlayer_IsCut(EDamageType type)
    {
        var (world, player, mob) = Start(EEmpire.JINNO, EEmpire.SHINSOO);
        using var _ = world;

        mob.Damage(player, type, 1000);

        (1_000_000 - mob.Health).Should().Be(900);
    }

    [Theory]
    [InlineData(EEmpire.SHINSOO, false, "90", 1000)] // his own kingdom's map
    [InlineData(EEmpire.JINNO, false, "100", 1000)] // switched off
    [InlineData(EEmpire.JINNO, true, "90", 1000)] // a map that is not listed: neutral
    [InlineData(EEmpire.JINNO, false, "80", 800)] // an operator's number
    public void OnAHomeMap_OnANeutralOne_OrSwitchedOff_NothingIsCut(EEmpire mapOf, bool neutral, string percent, int expected)
    {
        var (world, player, mob) = Start(mapOf, EEmpire.SHINSOO, percent, listed: !neutral);
        using var _ = world;

        mob.Damage(player, EDamageType.NORMAL, 1000);

        (1_000_000 - mob.Health).Should().Be(expected);
    }

    [Fact]
    public void AMonsterIsNeverCut_AndAPlayerOnAForeignMapIsHitInFull()
    {
        var (world, player, mob) = Start(EEmpire.JINNO, EEmpire.SHINSOO);
        using var _ = world;
        player.Health = 100_000;

        player.Damage(mob, EDamageType.NORMAL, 1000);

        (100_000 - player.Health).Should().Be(1000);
    }
}

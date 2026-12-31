using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pallasite.API.Game.Types.Players;
using Pallasite.Game.GuildWars;
using Pallasite.Game.World.Entities;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.Game.World;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>A tick of poison or fire with nobody behind it (docs/design/combat/damage-split.md)</summary>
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
    [InlineData("arena", false)]
    [InlineData("kingdom war", false)]
    [InlineData("guild war", false)]
    [InlineData("wedding", false)]
    [InlineData("quiz", false)]
    [InlineData("arena", true)]
    [InlineData("kingdom war", true)]
    [InlineData("guild war", true)]
    [InlineData("wedding", true)]
    [InlineData("quiz", true)]
    public void OnAGroundWithItsOwnRules_ItHurtsOnlyWhileTheGiverIsThere(string ground, bool gone)
    {
        using var world = new TickWorld(1, 2, firstPlayerId: 10);
        var (victim, giver) = Pair(world);
        victim.Player.Empire = EEmpire.CHUNJO;
        giver.Player.Empire = EEmpire.SHINSOO;
        var map = (Map)victim.Map!;
        victim.Health = 100;
        victim.StartDamageOverTime(EDamageType.FIRE, giver, 500, 3, TimeSpan.FromSeconds(1)).Should().BeTrue();
        Leave(world, giver, gone);
        (map.ForArena, map.ForWar, map.ForGuildWar, map.ForWedding, map.ForQuiz) =
            (ground == "arena", ground == "kingdom war", ground == "guild war", ground == "wedding", ground == "quiz");

        victim.UpdateStatus(world.NextContext(1000));

        (victim.Health, victim.IsBurning).Should().Be((100L, false));
    }

    [Fact]
    public void WhatOnlyAGuildWarAllowed_DoesNoMoreWhenItHasEnded_AndTheGiverIsElsewhere()
    {
        var wars = Substitute.For<IGuildWarRules>();
        using var world = new TickWorld(1, 2, firstPlayerId: 10, configure: s => s.AddSingleton(wars));
        var (victim, giver) = Pair(world);
        wars.AreEnemies(default!, default!).ReturnsForAnyArgs(true);
        victim.Health = 100;
        victim.StartDamageOverTime(EDamageType.FIRE, giver, 40, 3, TimeSpan.FromSeconds(1)).Should().BeTrue();
        Leave(world, giver, gone: false);
        victim.UpdateStatus(world.NextContext(1000));
        var during = victim.Health;

        wars.AreEnemies(default!, default!).ReturnsForAnyArgs(false);
        victim.UpdateStatus(world.NextContext(1000));

        (during < 100, victim.Health >= during).Should().Be((true, true));
    }

    private static (PlayerEntity Victim, PlayerEntity Giver) Pair(TickWorld world)
    {
        var (victim, giver) = (world.Players[0], world.Players[1]);
        foreach (var player in world.Players)
        {
            player.Player.Level = 30;
            player.RefreshPvpMode();
        }

        return (victim, giver);
    }

    /// <summary>Out of the game, or in it on another map</summary>
    private static void Leave(TickWorld world, PlayerEntity giver, bool gone)
    {
        var map = (Map)giver.Map!;
        if (gone)
        {
            map.DespawnEntity(giver);
            _ = world.World.DespawnPlayerAsync(giver);
            world.Tick(10);
        }
        else
        {
            giver.Map = Map.CopyOf(map, 1);
        }
    }
}

using AwesomeAssertions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>The natural recovery of a player: every 3 seconds, a flat part and a percent by what he did in the last 3 seconds</summary>
public class NaturalRecoveryTests
{
    [Theory]
    [InlineData(1000, RecoveryState.Resting, 65)]
    [InlineData(1000, RecoveryState.Moving, 25)]
    [InlineData(1000, RecoveryState.Attacking, 25)] // life: attacking is the same as moving
    [InlineData(1999, RecoveryState.Resting, 114)] // 5 % of 1999 is 99, cut down
    [InlineData(1999, RecoveryState.Moving, 34)]
    [InlineData(60, RecoveryState.Resting, 18)]
    public void TheLife_RecoversFifteenAndAPercent(long max, RecoveryState state, int expected) => NaturalRecovery.Hp(max, state).Should().Be(expected);

    // magic: a shaman or a sura of the black path
    [Theory]
    [InlineData(1000, RecoveryState.Attacking, true, false, 12)]
    [InlineData(1000, RecoveryState.Moving, true, false, 23)]
    [InlineData(1000, RecoveryState.Resting, true, false, 40)]
    [InlineData(1000, RecoveryState.Resting, true, true, 40)] // the life does not matter to them
    // the others
    [InlineData(1000, RecoveryState.Attacking, false, false, 7)] // 2 + 0.5 %
    [InlineData(1000, RecoveryState.Moving, false, false, 12)]
    [InlineData(1000, RecoveryState.Resting, false, false, 12)]
    [InlineData(1000, RecoveryState.Resting, false, true, 19)] // life full: 9 + 1 %
    [InlineData(1999, RecoveryState.Attacking, false, false, 11)] // 0.5 % of 1999 is 9, cut down
    [InlineData(250, RecoveryState.Attacking, false, false, 3)]
    public void TheSpirit_RecoversByTheKindOfClassAndWhatHeDid(long max, RecoveryState state, bool magic, bool hpFull, int expected) =>
        NaturalRecovery.Sp(max, state, magic, hpFull).Should().Be(expected);

    private static (long Hp, long Sp) FirstRecovery(TickWorld world, PlayerEntity player, Action<PlayerEntity>? doing, int seconds = 4)
    {
        var index = world.Players.ToList().IndexOf(player);
        world.Connections[index].Packets = [];
        (player.Health, player.Mana) = (1, 1);
        // the clocks begin when the bar drops: the first tick starts them
        for (var i = 0; i < seconds * 100; i++)
        {
            doing?.Invoke(player);
            world.ServerTick(10);
            var changes = world.Connections[index].Packets!.OfType<CharacterPointChange>().ToList();
            if (changes.Count > 0 && player.Health > 1) return (player.Health - 1, player.Mana - 1);
        }

        return (0, 0);
    }

    private static (TickWorld World, PlayerEntity Player) NewWorld()
    {
        var world = new TickWorld(mobs: 0, players: 1, firstPlayerId: 1000);
        var player = world.Players[0];
        player.AddAffect(300, EApplyType.MAX_HP, 1_000_000, 0, 0, 0);
        player.AddAffect(301, EApplyType.MAX_SP, 1_000_000, 0, 0, 0);
        return (world, player);
    }

    [Fact]
    public void ARestingPlayer_RecoversMore_AndBeingHitOrWalkingOnlyGivesTheSmallerAmount()
    {
        var (rest, resting) = NewWorld();
        var (busy, walking) = NewWorld();
        using var _ = rest;
        using var __ = busy;
        var max = (int)resting.GetPoint(EPoint.MAX_HP);
        var (restHp, _) = FirstRecovery(rest, resting, null);
        var (busyHp, _) = FirstRecovery(busy, walking, p => p.NoteAct()); // a step, or a blow taken, each tick: never combat that pauses

        restHp.Should().Be(15 + max * 5 / 100, "resting: 15 + 5 %");
        busyHp.Should().Be(15 + max / 100, "moving or being hit: 15 + 1 %, and it never stops");
    }

    [Fact]
    public void AnAttackingShaman_RecoversTheSmallSpirit_AndOneThatRestsTheLargeOne()
    {
        var (rest, resting) = NewWorld();
        var (fight, fighting) = NewWorld();
        using var _ = rest;
        using var __ = fight;
        foreach (var p in new[] { resting, fighting }) p.Player.PlayerClass = Pallasite.API.Game.Types.Players.EPlayerClassGendered.SHAMAN_FEMALE;
        var max = (int)resting.GetPoint(EPoint.MAX_SP);
        var (_, restSp) = FirstRecovery(rest, resting, null);
        var (_, fightSp) = FirstRecovery(fight, fighting, p => p.NoteAttack());

        restSp.Should().Be(10 + max * 3 / 100);
        fightSp.Should().Be(2 + max / 100);
    }

    [Fact]
    public void Poison_StopsTheRecovery_OfTheLifeAndTheSpirit()
    {
        var (world, player) = NewWorld();
        using var _ = world;
        player.StartDamageOverTime(EDamageType.POISON, player, 0, 100, TimeSpan.FromSeconds(3));
        var (hp, sp) = FirstRecovery(world, player, null, 10);

        (hp, sp).Should().Be((0, 0), "no life and no spirit while the poison lasts");
    }
}

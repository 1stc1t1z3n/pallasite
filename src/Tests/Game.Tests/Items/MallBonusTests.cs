using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>The shop potions (affect 510) count in the fight: a share of the hit, a share of the defence</summary>
public sealed class MallBonusTests
{
    [Fact]
    public void TheAttackPotion_AddsItsShareToTheWholeHit()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var player = world.Players[0];
        world.Tick(10);
        var plain = player.CalculateAttackBonus(world.Monsters[0], 1000);

        player.AddAffect(510, EApplyType.MALL_ATTACK_BONUS, 20, 0, 600, 0);

        player.CalculateAttackBonus(world.Monsters[0], 1000).Should().Be(plain + plain * 20 / 100);
    }

    [Theory]
    [InlineData(EApplyType.MAX_HP_PCT)]
    [InlineData(EApplyType.MAX_SP_PCT)]
    [InlineData(EApplyType.MAX_HP)]
    [InlineData(EApplyType.MAX_SP)]
    public void AnEffectThatRaisesAMaximum_TakesLifeAndSpBackToTheNormalOneWhenItEnds(EApplyType apply)
    {
        using var world = new TickWorld(mobs: 0, players: 1);
        var player = world.Players[0];
        world.Tick(10);
        (player.Player.MaxHp, player.Player.MaxSp) = (1000, 500); // a percentage of nothing is nothing
        player.MaxChanged();
        var (maxHp, maxSp) = (player.GetPoint(EPoint.MAX_HP), player.GetPoint(EPoint.MAX_SP));
        player.Health = maxHp;
        player.Mana = maxSp;

        player.AddAffect(300, apply, 50, 0, 600, 0);
        var raised = (player.GetPoint(EPoint.MAX_HP), player.GetPoint(EPoint.MAX_SP));
        raised.Should().NotBe((maxHp, maxSp));
        player.Health = raised.Item1;
        player.Mana = raised.Item2; // healed to the higher maximum

        player.RemoveAffects(300);

        (player.GetPoint(EPoint.MAX_HP), player.GetPoint(EPoint.MAX_SP)).Should().Be((maxHp, maxSp));
        player.Health.Should().BeLessThanOrEqualTo(maxHp);
        player.Mana.Should().BeLessThanOrEqualTo(maxSp);
    }

    [Fact]
    public void TheDefencePotion_AddsItsShareToTheDefence_AndTakesItOffWhenItEnds()
    {
        using var world = new TickWorld(mobs: 1, players: 1);
        var player = world.Players[0];
        world.Tick(10);
        player.Player.Ht = 100; // the base defence has a share of it
        player.MaxChanged();
        player.AddAffect(94, EApplyType.DEF_GRADE_BONUS, 10, 0, 600, 0); // any change of the defence counts it again
        var plain = player.GetPoint(EPoint.DEFENCE);
        plain.Should().BeGreaterThan(50u);

        player.AddAffect(510, EApplyType.MALL_DEF_BONUS, 50, 0, 600, 0);
        var raised = player.GetPoint(EPoint.DEFENCE);
        raised.Should().BeGreaterThan(plain);

        player.RemoveAffects(510);
        player.GetPoint(EPoint.DEFENCE).Should().Be(plain);
    }
}

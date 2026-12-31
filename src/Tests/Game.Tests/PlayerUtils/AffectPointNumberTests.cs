using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.PlayerUtils;
using Xunit;

namespace Game.Tests;

/// <summary>The client's affect row is found by the number of the point, not of the apply: the shop's bonus of attack is apply 64 and point 114</summary>
public class AffectPointNumberTests
{
    [Theory]
    [InlineData(EApplyType.MALL_ATTACK_BONUS, 114)]
    [InlineData(EApplyType.MALL_DEF_BONUS, 115)]
    [InlineData(EApplyType.MALL_EXP_BONUS, 116)]
    [InlineData(EApplyType.MALL_ITEM_BONUS, 117)]
    [InlineData(EApplyType.MALL_GOLD_BONUS, 118)]
    [InlineData(EApplyType.MAX_HP_PCT, 119)]
    [InlineData(EApplyType.MAX_SP_PCT, 120)]
    [InlineData(EApplyType.CRITICAL_PCT, 40)]
    [InlineData(EApplyType.PENETRATE_PCT, 41)]
    [InlineData(EApplyType.STR, 12)]
    [InlineData(EApplyType.NONE, 0)]
    [InlineData(EApplyType.CAST_SPEED, 21)]
    public void TheNumberSentIsThePoint(EApplyType apply, int point) => ItemEffects.PointOf(apply).Should().Be((byte)point);

    [Fact]
    public void TheNumberIsNeverTheApplysOwnForTheShopBonuses()
    {
        foreach (var apply in new[] { EApplyType.MALL_ATTACK_BONUS, EApplyType.MALL_DEF_BONUS, EApplyType.MALL_EXP_BONUS, EApplyType.MALL_ITEM_BONUS, EApplyType.MALL_GOLD_BONUS })
        {
            ItemEffects.PointOf(apply).Should().NotBe((byte)apply);
        }
    }
}

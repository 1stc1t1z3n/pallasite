using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.Game;

namespace Game.Tests;

/// <summary>F2-20: the start warns once per item proto with an element apply above the cap (spec section 1, risks)</summary>
public class ElementApplyCapTests
{
    [Fact]
    public void AboveTheCap_OneWarningPerProto_WithItsHighestElementApply()
    {
        var logger = new ListLogger<ItemManager>();
        ItemData[] items =
        [
            // two element applies above 20: one warning, with the higher one
            Proto(1001, (EApplyType.RESIST_FIRE, 25), (EApplyType.ATTACK_BONUS_ELEC, 30)),
            Proto(1002, (EApplyType.RESIST_FIRE, 20), (EApplyType.ATTACK_BONUS_DARK, 20)), // at the cap: fine
            Proto(1003, (EApplyType.ATTACK_BONUS_MONSTER, 55), (EApplyType.RESIST_MAGIC, 100)), // not elements
            Proto(1004, (EApplyType.RESIST_DARK, 21)),
            Proto(1005, (EApplyType.ATTACK_BONUS_FIRE, 21)),
        ];

        ItemManager.WarnElementAppliesAboveCap(logger, items, 20);

        logger.Messages.Should().SatisfyRespectively(
            x => x.Should().Contain("1001").And.Contain("ATTACK_BONUS_ELEC 30").And.Contain("cap 20"),
            x => x.Should().Contain("1004").And.Contain("RESIST_DARK 21"),
            x => x.Should().Contain("1005").And.Contain("ATTACK_BONUS_FIRE 21"));
    }

    [Theory]
    [InlineData(EApplyType.RESIST_FIRE)]
    [InlineData(EApplyType.RESIST_ELEC)]
    [InlineData(EApplyType.RESIST_WIND)]
    [InlineData(EApplyType.RESIST_ICE)]
    [InlineData(EApplyType.RESIST_EARTH)]
    [InlineData(EApplyType.RESIST_DARK)]
    [InlineData(EApplyType.ATTACK_BONUS_ELEC)]
    [InlineData(EApplyType.ATTACK_BONUS_FIRE)]
    [InlineData(EApplyType.ATTACK_BONUS_ICE)]
    [InlineData(EApplyType.ATTACK_BONUS_WIND)]
    [InlineData(EApplyType.ATTACK_BONUS_EARTH)]
    [InlineData(EApplyType.ATTACK_BONUS_DARK)]
    public void EachElementApply_IsChecked(EApplyType type)
    {
        var logger = new ListLogger<ItemManager>();

        ItemManager.WarnElementAppliesAboveCap(logger, [Proto(1, (type, 11))], 10);

        logger.Messages.Should().ContainSingle();
    }

    private static ItemData Proto(uint id, params (EApplyType Type, uint Value)[] applies) => new()
    {
        Id = id, Name = $"item {id}",
        Applies = [.. applies.Select(x => new ItemApplyData { Type = (byte)x.Type, Value = x.Value })],
    };

    [Fact]
    public void AGuardItemThatNeverFalls_IsWarnedAtTheStart()
    {
        var logger = new ListLogger<ItemManager>();
        var table = new Dictionary<uint, ItemData>
        {
            [70049] = Proto(70049),
            [1] = new() { Id = 1, AntiFlags = (uint)EAntiFlags.PK_DROP },
            [2] = new() { Id = 2, Type = (byte)EItemType.QUEST },
        };

        ItemManager.WarnGuardNeverFalls(logger, table, [70049, 999]);
        logger.Messages.Should().BeEmpty("one that falls, and one that is not in the table");

        ItemManager.WarnGuardNeverFalls(logger, table, [1, 2]);
        logger.Messages.Should().SatisfyRespectively(x => x.Should().Contain("Guard item 1 ").And.Contain("GuardItems"), x => x.Should().Contain("Guard item 2 "));
    }

    [Fact]
    public void ARequiredShopItemThatIsNotInTheTable_IsWarnedAtTheStart()
    {
        var logger = new ListLogger<ItemManager>();
        var table = new Dictionary<uint, ItemData> { [50200] = Proto(50200) };

        ItemManager.WarnShopItemMissing(logger, table, 50200);
        ItemManager.WarnShopItemMissing(logger, table, 0);
        logger.Messages.Should().BeEmpty("it is there, or none is asked");

        ItemManager.WarnShopItemMissing(logger, table, 71049);
        logger.Messages.Should().ContainSingle().Which.Should().Contain("71049").And.Contain("PrivateShops:RequiredItem");
    }
}

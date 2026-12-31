using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Xunit;

namespace Game.Tests;

#pragma warning disable CA5394 // seeded draws of a test

/// <summary>The average and skill damage some weapons are made with (docs/design/items/item-bonuses.md)</summary>
public class DamagePairTests
{
    private const byte Hit = (byte)EApplyType.NORMAL_HIT_DAMAGE_BONUS, Skill = (byte)EApplyType.SKILL_DAMAGE_BONUS;

    private static ItemData Weapon(uint id) => new() { Id = id, Type = (byte)EItemType.WEAPON };

    private static ItemManager Items(int seed = 7) => new(NullLogger<ItemManager>.Instance, Substitute.For<IFileProvider>(),
        Options.Create(new GameOptions()), random: new Random(seed));

    private static short Value(ItemInstance item, byte type) => item.Attributes.FirstOrDefault(a => a.Type == type).Value;

    [Fact]
    public void EveryNewWeaponOfTheFamilies_HasItsPair_AndNoOtherItem()
    {
        var items = Items();
        uint[] families = [180, 190, 290, 1130, 1170, 2150, 2170, 3160, 3210, 5110, 5120, 7160];

        foreach (var id in families.SelectMany(first => Enumerable.Range(0, 10).Select(plus => first + (uint)plus)))
            items.CreateItem(Weapon(id)).Attributes[0].Type.Should().BeOneOf([Hit, Skill], $"{id}");
        foreach (var id in families.SelectMany(first => new[] { first - 1, first + 10 }).Where(id => !families.Contains(id / 10 * 10)))
            items.CreateItem(Weapon(id)).Attributes.Should().OnlyContain(a => a.Type == 0, $"{id}");
    }

    [Fact]
    public void ThePair_HasTheAverageFirst_AndTheSharesOfTheHighOnes()
    {
        const int draws = 200_000;
        var items = Items();
        var proto = Weapon(180);
        int twenty = 0, thirty = 0;
        for (var i = 0; i < draws; i++)
        {
            var item = items.CreateItem(proto);
            var (average, skill) = (Value(item, Hit), Value(item, Skill));
            ((int)skill).Should().BeInRange(-30, 30);
            var extra = average + 2 * skill;
            extra.Should().BeInRange(1, Math.Abs(skill) <= 20 ? 20 : 5);
            item.Attributes[0].Type.Should().Be(average != 0 ? Hit : Skill, "a 0 takes no place");
            item.Attributes.Count(a => a.Type != 0).Should().Be((average != 0 ? 1 : 0) + (skill != 0 ? 1 : 0));
            if (average >= 20) twenty++;
            if (average >= 30) thirty++;
        }

        (100.0 * twenty / draws).Should().BeApproximately(11, 1);
        (100.0 * thirty / draws).Should().BeApproximately(1.6, 0.3);
    }

    // one row of every weight: the two damage kinds first, so a draw that allowed them would take them
    private static readonly ItemAttributeRow[] Table =
        [.. new[] { Hit, Skill, (byte)1, (byte)2, (byte)3, (byte)4, (byte)5 }.Select(apply => new ItemAttributeRow(apply, 10, [1, 2, 3, 4, 5], [5, 5, 5, 5, 5, 5, 5, 5]))];

    private static Func<int, int, int> Roll(int seed)
    {
        var random = new Random(seed);
        return (min, max) => random.Next(min, max + 1);
    }

    [Fact]
    public void TheChangeItem_DrawsANewPair_AndFillsUpToTheNumberThereWas()
    {
        var roll = Roll(3);
        var item = Items().CreateItem(Weapon(180));
        ItemBonuses.Add(Table, Weapon(180), item.Attributes, roll);
        ItemBonuses.Add(Table, Weapon(180), item.Attributes, roll);
        var count = ItemBonuses.Count(item.Attributes);
        item.Attributes[ItemBonuses.NORMAL] = new ItemAttribute(1, 99); // a rare one stays
        var pairs = new HashSet<(short, short)>();

        for (var i = 0; i < 200; i++)
        {
            ItemBonuses.Change(Table, Weapon(180), item.Attributes, ItemBonuses.ChangeLevels, roll);

            ItemBonuses.Count(item.Attributes).Should().Be(count);
            item.Attributes.Take(count).Select(a => a.Type).Should().OnlyHaveUniqueItems();
            item.Attributes[0].Type.Should().BeOneOf(Hit, Skill);
            item.Attributes[ItemBonuses.NORMAL].Should().Be(new ItemAttribute(1, 99));
            pairs.Add((Value(item, Hit), Value(item, Skill)));
        }

        pairs.Should().HaveCountGreaterThan(20, "each change draws it again");
    }

    [Fact]
    public void TheChangeItem_DrawsThePairWhole_AlsoOverOneBonus_AndNothingOverNone()
    {
        var roll = Roll(11);
        var item = new ItemInstance();
        ItemBonuses.Change(Table, Weapon(180), item.Attributes, ItemBonuses.ChangeLevels, roll);
        item.Attributes.Should().OnlyContain(a => a.Type == 0, "a weapon with none gets nothing");

        var two = 0;
        for (var i = 0; i < 200; i++)
        {
            Array.Clear(item.Attributes);
            item.Attributes[0] = new ItemAttribute(1, 1);

            ItemBonuses.Change(Table, Weapon(180), item.Attributes, ItemBonuses.ChangeLevels, roll);

            item.Attributes.Where(a => a.Type != 0).Should().OnlyContain(a => a.Type == Hit || a.Type == Skill);
            if (ItemBonuses.Count(item.Attributes) == 2) two++;
        }

        two.Should().BeGreaterThan(150, "both values are rarely 0");
    }

    [Fact]
    public void TheAddItem_LeavesThePair_AndNeverGivesTheTwoKindsToAWeapon()
    {
        var roll = Roll(5);
        var family = Items().CreateItem(Weapon(180));
        var pair = family.Attributes.Where(a => a.Type != 0).ToArray();
        var plain = new ItemInstance();

        for (var i = 0; i < ItemBonuses.NORMAL; i++)
        {
            ItemBonuses.Add(Table, Weapon(180), family.Attributes, roll);
            ItemBonuses.Add(Table, Weapon(10), plain.Attributes, roll);
        }

        family.Attributes.Take(pair.Length).Should().Equal(pair);
        ItemBonuses.Count(family.Attributes).Should().Be(5, "the pair counts towards the five");
        family.Attributes.Skip(pair.Length).Should().NotContain(a => a.Type == Hit || a.Type == Skill);
        plain.Attributes.Should().NotContain(a => a.Type == Hit || a.Type == Skill);
    }
}

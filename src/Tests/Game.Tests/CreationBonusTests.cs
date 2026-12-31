using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.PlayerUtils;
using Xunit;

namespace Game.Tests;

/// <summary>The bonuses a new item comes with (docs/design/items/item-bonuses.md)</summary>
public class CreationBonusTests
{
    private const int Draws = 200_000;

    // five bonuses for every kind of item; the value of each is its level, so a value says which level was drawn
    private static readonly ItemAttributeRow[] Table =
        [.. Enumerable.Range(1, 5).Select(apply => new ItemAttributeRow((byte)apply, 10, [1, 2, 3, 4, 5], [5, 5, 5, 5, 5, 5, 5, 5]))];

    private static ItemData Proto(EItemType type, byte subtype = 0, byte percent = 100) =>
        new() { Id = 1, Type = (byte)type, Subtype = subtype, MagicItemPercentage = percent };

    private static CreationBonuses Creation(IReadOnlyList<ItemAttributeRow> table, int seed = 7)
    {
        var tables = new ItemAttributeTables(NullLogger<ItemAttributeTables>.Instance, Substitute.For<IFileProvider>()) { Normal = table };
        return new CreationBonuses(tables, new Random(seed));
    }

    [Theory]
    [InlineData(EItemType.WEAPON, 0, 76.0, 23.0, 1.0)] // a second 20 %, a third 5 %, each on its own
    [InlineData(EItemType.ARMOR, 0, 88.2, 11.6, 0.2)] // a body armour: 10 and 2 %
    [InlineData(EItemType.ARMOR, 1, 89.1, 10.8, 0.1)] // the other pieces: 10 and 1 %
    [InlineData(EItemType.COSTUME, 0, 89.1, 10.8, 0.1)]
    public void AHit_GivesOneBonus_AndSometimesASecondAndAThird(EItemType type, byte subtype, double one, double two, double three)
    {
        var creation = Creation(Table);
        var proto = Proto(type, subtype);
        var counts = new int[4];
        var firstLevels = new int[6];
        var otherLevels = new int[6];
        var item = new ItemInstance();

        for (var i = 0; i < Draws; i++)
        {
            Array.Clear(item.Attributes);
            creation.Draw(proto, item);
            var count = ItemBonuses.Count(item.Attributes);
            counts[count]++;
            firstLevels[item.Attributes[0].Value]++;
            for (var k = 1; k < count; k++) otherLevels[item.Attributes[k].Value]++;
            item.Attributes.Take(count).Select(b => b.Type).Should().OnlyHaveUniqueItems();
            item.Attributes.Skip(ItemBonuses.NORMAL).Should().OnlyContain(b => b.Type == 0, "never a rare bonus");
        }

        counts[0].Should().Be(0, "the chance is 100: one bonus for certain");
        Percent(counts[1], Draws).Should().BeApproximately(one, 0.5);
        Percent(counts[2], Draws).Should().BeApproximately(two, 0.5);
        Percent(counts[3], Draws).Should().BeApproximately(three, 0.15);
        double[] first = [30, 40, 20, 8, 2], other = [50, 40, 10, 0, 0];
        for (var level = 1; level <= 5; level++)
        {
            Percent(firstLevels[level], Draws).Should().BeApproximately(first[level - 1], 0.5, $"level {level} of the first");
            Percent(otherLevels[level], otherLevels.Sum()).Should().BeApproximately(other[level - 1], 1, $"level {level} of the others");
        }

        static double Percent(int part, int all) => 100.0 * part / all;
    }

    [Fact]
    public void TheChance_IsTheItemsOwn_UnlessAnotherIsGiven()
    {
        var creation = Creation(Table);
        int Hits(byte own, int? given)
        {
            var item = new ItemInstance();
            var hits = 0;
            for (var i = 0; i < Draws; i++)
            {
                Array.Clear(item.Attributes);
                creation.Draw(Proto(EItemType.WEAPON, percent: own), item, given);
                if (item.Attributes[0].Type != 0) hits++;
            }

            return hits;
        }

        (100.0 * Hits(15, null) / Draws).Should().BeApproximately(15, 0.5);
        (100.0 * Hits(15, 60) / Draws).Should().BeApproximately(60, 0.5);
        Hits(0, null).Should().Be(0);
        Hits(100, 0).Should().Be(0);
    }

    [Theory]
    [InlineData(EItemType.WEAPON, 6)] // arrows
    [InlineData((EItemType)34, 0)] // a belt
    [InlineData(EItemType.USE, 0)]
    [InlineData(EItemType.METIN, 0)]
    public void WhatTakesNoBonus_GetsNone(EItemType type, byte subtype)
    {
        var item = new ItemInstance();

        Creation(Table).Draw(Proto(type, subtype), item);

        item.Attributes.Should().OnlyContain(b => b.Type == 0);
    }

    [Fact]
    public void WithoutTheTable_NothingIsDrawn()
    {
        var item = new ItemInstance();

        Creation([]).Draw(Proto(EItemType.WEAPON), item);

        item.Attributes.Should().OnlyContain(b => b.Type == 0);
    }

    [Fact]
    public void AMiss_AllocatesNothing()
    {
        var creation = Creation(Table);
        var proto = Proto(EItemType.WEAPON, percent: 1);
        var never = Proto(EItemType.WEAPON, percent: 0);
        var item = new ItemInstance();
        var misses = Enumerable.Range(0, 200).First(seed => { var i = new ItemInstance(); Creation(Table, seed).Draw(proto, i); return i.Attributes[0].Type == 0; });
        creation = Creation(Table, misses);
        creation.Draw(never, item); // warm up

        var before = GC.GetAllocatedBytesForCurrentThread();
        creation.Draw(proto, item);
        creation.Draw(never, item);

        (GC.GetAllocatedBytesForCurrentThread() - before).Should().Be(0);
        item.Attributes[0].Type.Should().Be(0);
    }
}

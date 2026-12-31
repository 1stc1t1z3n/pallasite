using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.Game;
using Pallasite.Game.Alchemist;
using Xunit;

namespace Game.Tests;

/// <summary>The Alchemist's rules (docs/design/items/alchemist.md): the roll, the bands, the kinds, the file and the warning for a keeper</summary>
public sealed class AlchemistRulesTests
{
    private const string Good = """
        { "npcs": [ 9001 ], "fragment": 27500, "playerLevel": 35,
          "amounts": [ 1, 2, 3, 4, 6, 8, 10, 15 ],
          "bands": [ { "fromLevel": 35, "percent": [ 20, 12, 8, 5, 3, 1, 1, 0 ] },
                     { "fromLevel": 50, "percent": [ 12, 13, 12, 10, 8, 5, 3, 2 ] },
                     { "fromLevel": 70, "percent": [ 5, 8, 12, 15, 15, 12, 8, 5 ] } ] }
        """;

    private static AlchemistFile File()
    {
        AlchemistFile.TryParse(Good, out var file, out var error).Should().BeTrue(error);
        return file;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void TheRoll_GivesEachAmountItsShareOfTheHundred_AndNothingAbove(int index)
    {
        var file = File();
        var band = file.Bands[index];
        var drawn = Enumerable.Range(0, 100).Select(r => AlchemistRules.Amount(file, band, r)).ToArray();

        // in the order of the amounts: the first and the last value of each share, then nothing to the last value
        var expected = file.Amounts.Zip(band.Percent).SelectMany(x => Enumerable.Repeat(x.First, x.Second)).ToList();
        expected.AddRange(Enumerable.Repeat(0, 100 - expected.Count));
        drawn.Should().Equal(expected);
    }

    [Theory]
    [InlineData(34u, null)]
    [InlineData(35u, 35u)]
    [InlineData(49u, 35u)]
    [InlineData(50u, 50u)]
    [InlineData(69u, 50u)]
    [InlineData(70u, 70u)]
    [InlineData(250u, 70u)]
    public void TheBandOfAPiece_IsTheOneOfItsLevel(uint level, uint? from) =>
        (AlchemistRules.BandOf(File(), level)?.FromLevel).Should().Be(from);

    [Theory]
    [InlineData(10, 10, 1)]
    [InlineData(9, 10, 0)]
    [InlineData(1, 10, 0)]
    [InlineData(19, 10, 1)]
    [InlineData(-9, 10, 0)]
    [InlineData(-19, 10, -1)]
    [InlineData(100, 7, 7)]
    public void TheShareOfASum_IsCutTowardsZero(int sum, int percent, int share) => AlchemistRules.Share(sum, percent).Should().Be(share);

    [Fact]
    public void TheStrengthsOfACrystal_ComeByTheirShares()
    {
        var drawn = Enumerable.Range(0, 100).Select(r => AlchemistRules.Strength(new CrystalFile { Item = 1 }, r)).CountBy(p => p).ToDictionary();

        drawn.Should().BeEquivalentTo(new Dictionary<int, int> { [1] = 5, [3] = 10, [5] = 45, [7] = 25, [10] = 15 });
    }

    [Theory]
    [InlineData("\"item\": 0")]
    [InlineData("\"item\": 1, \"fragments\": 0")]
    [InlineData("\"item\": 1, \"yang\": -1")]
    [InlineData("\"item\": 1, \"chance\": 101")]
    [InlineData("\"item\": 1, \"seconds\": 0")]
    [InlineData("\"item\": 1, \"strengths\": []")]
    [InlineData("\"item\": 1, \"strengths\": [ { \"percent\": 5, \"share\": 99 } ]")]
    [InlineData("\"item\": 1, \"strengths\": [ { \"percent\": 200, \"share\": 100 } ]")]
    [InlineData("\"item\": 1, \"strengths\": [ { \"percent\": 5, \"share\": 50 }, { \"percent\": 5, \"share\": 50 } ]")]
    public void ACrystalPartWithAMistake_IsRefused(string crystal)
    {
        var text = Good.TrimEnd().TrimEnd('}') + $", \"crystal\": {{ {crystal} }} }}";

        AlchemistFile.TryParse(text, out _, out var error).Should().BeFalse();
        error.Should().StartWith("crystal.");
    }

    [Fact]
    public void ACrystalPartWithOnlyItsItem_IsAsInTheOriginal()
    {
        AlchemistFile.TryParse(Good.TrimEnd().TrimEnd('}') + ", \"crystal\": { \"item\": 51002 } }", out var file, out var error).Should().BeTrue(error);

        file.Crystal.Should().BeEquivalentTo(new { Item = 51002u, Fragments = 30, Yang = 1000, Chance = 30, Seconds = 7200 });
    }

    private static ItemData Proto(EItemType type, int subtype, uint level = 0) => new()
    {
        Type = (byte)type, Subtype = (byte)subtype, BuyPrice = 1000, Limits = [new ItemLimitData { Type = (byte)ELimitType.LEVEL, Value = level }],
    };

    [Theory]
    [InlineData(EItemType.WEAPON, (int)EWeaponType.SWORD, true)]
    [InlineData(EItemType.ARMOR, 0, true)] // armour
    [InlineData(EItemType.ARMOR, 1, true)] // helmet
    [InlineData(EItemType.ARMOR, 2, true)] // shield
    [InlineData(EItemType.ARMOR, 3, true)] // bracelet
    [InlineData(EItemType.ARMOR, 4, true)] // shoes
    [InlineData(EItemType.ARMOR, 5, true)] // necklace
    [InlineData(EItemType.ARMOR, 6, true)] // earring
    [InlineData(EItemType.WEAPON, (int)EWeaponType.ARROW, false)]
    [InlineData(EItemType.ARMOR, 7, false)]
    [InlineData(EItemType.ROD, 0, false)]
    [InlineData(EItemType.COSTUME, 0, false)]
    [InlineData(EItemType.USE, 0, false)]
    public void TheKinds(EItemType type, int subtype, bool taken) => AlchemistRules.IsKind(Proto(type, subtype)).Should().Be(taken);

    [Theory]
    [InlineData("\"npcs\": [ 9001 ]", "\"npcs\": []", "npcs")]
    [InlineData("\"fragment\": 27500", "\"fragment\": 0", "fragment")]
    [InlineData("\"playerLevel\": 35", "\"playerLevel\": 0", "playerLevel")]
    [InlineData("10, 15 ]", "10, 201 ]", "amounts")]
    [InlineData("[ 1, 2,", "[ 0, 2,", "amounts")]
    [InlineData("20, 12, 8, 5, 3, 1, 1, 0", "20, 12, 8, 5, 3, 1, 1", "percentages")]
    [InlineData("20, 12, 8, 5, 3, 1, 1, 0", "60, 12, 8, 15, 3, 1, 1, 1", "sum")]
    [InlineData("20, 12, 8, 5, 3, 1, 1, 0", "-1, 12, 8, 5, 3, 1, 1, 0", "negative")]
    [InlineData("\"fromLevel\": 50", "\"fromLevel\": 35", "rise")]
    [InlineData("\"playerLevel\"", "\"level\"", "level")]
    public void ABadFile_IsRefusedWithItsFault(string good, string bad, string says)
    {
        AlchemistFile.TryParse(Good.Replace(good, bad, StringComparison.Ordinal), out _, out var error).Should().BeFalse();
        error.Should().Contain(says);
    }

    [Fact]
    public void AKeeperThatSellsAPieceHeTakes_IsWarnedWithTheYangOfOneFragment()
    {
        var protos = new Dictionary<uint, ItemData>
        {
            [1] = Proto(EItemType.WEAPON, 0, level: 35),
            [2] = Proto(EItemType.WEAPON, 0, level: 34),
            [3] = Proto(EItemType.USE, 0, level: 35),
        };

        var warned = AlchemistRules.CheapFragments(File(), [new ShopMonsterInfo(7, [new ShopItemInfo(1), new ShopItemInfo(2), new ShopItemInfo(3)])], protos.GetValueOrDefault);

        // 1000 yang over the 1.24 fragments a piece of the first band gives on average
        warned.Should().Equal((7u, 1u, 806L));
    }

    [Theory]
    [InlineData(false, true, 4, "fragment")]
    [InlineData(true, false, 4, "NPC")]
    [InlineData(true, true, 0, "stack")] // the fragment does not stack
    public void AFragmentOrAPersonThatTheTablesDoNotHave_StopsTheStart(bool fragment, bool person, int flags, string says)
    {
        var items = Substitute.For<IItemManager>();
        items.GetItem(27500u).Returns(fragment ? new ItemData { Id = 27500, Flags = (uint)flags } : null);
        var monsters = Substitute.For<IMonsterManager>();
        monsters.GetMonster(9001).Returns(person ? new MonsterData { Id = 9001 } : null);
        var service = new AlchemistService(NullLogger<AlchemistService>.Instance, Substitute.For<IFileProvider>(), items);
        service.Set(File());

        var validating = () => service.Validate(monsters, []);

        validating.Should().Throw<FatalLoadException>().WithMessage($"*{says}*");
    }
}

using System.Collections.Immutable;
using AwesomeAssertions;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Core.Models;
using Pallasite.Game;
using Pallasite.Game.Market;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;

namespace Game.Tests;

public sealed class LycanRulesTests
{
    private const EAntiFlags All = EAntiFlags.WARRIOR | EAntiFlags.ASSASSIN | EAntiFlags.SURA | EAntiFlags.SHAMAN;

    [Theory]
    [InlineData(1u, 6u, 6u, 2u, 0, 0u, 16u)] // 2 + 6 + 6 + 2
    [InlineData(120u, 90u, 90u, 90u, 0, 0u, 510u)] // the attack behind the public skill tables at level 120
    [InlineData(105u, 90u, 90u, 90u, 0, 0u, 480u)] // and at level 105
    [InlineData(99u, 90u, 90u, 90u, 10, 0u, 478u)] // the bonus on top
    [InlineData(30u, 10u, 10u, 10u, 0, 30u, 180u)] // mounted: 90 + 90 x 30 / 30
    [InlineData(1u, 0u, 0u, 0u, -100, 0u, 0u)]
    public void AttackGrade(uint level, uint ht, uint dx, uint iq, int bonus, uint horse, uint expected) =>
        PlayerEntity.LycanAttackGrade(level, ht, dx, iq, bonus, horse).Should().Be(expected);

    /// <summary>
    /// The horse's level adds to the Lycan's attack as to a warrior's, a ninja's or a shaman's: a thirtieth of it a level
    /// (a sura of skill group 1 gets a sixtieth). Each has 226 on foot at level 50.
    /// </summary>
    [Theory]
    [InlineData(0u, 226u, 226u)]
    [InlineData(1u, 233u, 229u)]
    [InlineData(11u, 308u, 267u)]
    [InlineData(30u, 452u, 339u)]
    public void AttackGrade_Mounted_TakesTheHorseAsTheFourClassesDo(uint horse, uint others, uint suraGroup1)
    {
        PlayerEntity.LycanAttackGrade(50, 42, 42, 42, 0, horse).Should().Be(others);
        PlayerEntity.AttackGrade(50, 63, 63, 0, mounted: horse > 0, horse).Should().Be(others);
        PlayerEntity.AttackGrade(50, 63, 63, 0, mounted: horse > 0, horse, suraGroup1: true).Should().Be(suraGroup1);
    }

    [Theory]
    [InlineData((EAntiFlags)0, EItemType.ARMOR, true)] // open to all
    [InlineData(EAntiFlags.SHAMAN, EItemType.WEAPON, false)] // closed to one of the four
    [InlineData(All & ~EAntiFlags.ASSASSIN, EItemType.ARMOR, false)] // closed to three
    [InlineData(All, EItemType.WEAPON, false)] // closed to all four: it may mean that nobody wears it
    [InlineData((EAntiFlags)0, EItemType.COSTUME, false)] // no costume has a look for him
    [InlineData(All | EAntiFlags.LYCAN, EItemType.ARMOR, true)] // his own, by the mark
    public void WhatHeMayWear(EAntiFlags anti, EItemType type, bool may) =>
        ClassRules.Of(EPlayerClass.LYCAN).CanUse((uint)anti, (byte)type, 0, lycan: true).Should().Be(may);

    [Theory]
    [InlineData(EWeaponType.CLAW, (EAntiFlags)0, true)]
    [InlineData(EWeaponType.CLAW, All | EAntiFlags.LYCAN, true)]
    [InlineData(EWeaponType.SWORD, (EAntiFlags)0, false)] // a sword open to all four is still not for claws
    [InlineData(EWeaponType.ARROW, (EAntiFlags)0, false)]
    [InlineData(EWeaponType.WEDDING, (EAntiFlags)0, true)]
    public void HisWeapons(EWeaponType weapon, EAntiFlags anti, bool may) =>
        ClassRules.Of(EPlayerClass.LYCAN).CanUse((uint)anti, (byte)EItemType.WEAPON, (byte)weapon, lycan: true).Should().Be(may);

    [Theory]
    [InlineData(EPlayerClass.WARRIOR)]
    [InlineData(EPlayerClass.NINJA)]
    [InlineData(EPlayerClass.SURA)]
    [InlineData(EPlayerClass.SHAMAN)]
    public void NoClassicClass_WearsAClawOrWhatIsMarkedHis(EPlayerClass @class)
    {
        var rules = ClassRules.Of(@class);
        rules.CanUse(0, (byte)EItemType.WEAPON, (byte)EWeaponType.CLAW, lycan: true).Should().BeFalse();
        rules.CanUse((uint)EAntiFlags.LYCAN, (byte)EItemType.ARMOR, 0, lycan: true).Should().BeFalse();
        rules.CanUse((uint)EAntiFlags.LYCAN, (byte)EItemType.ARMOR, 1, lycan: true).Should().BeFalse();
        rules.CanUse(0, (byte)EItemType.WEAPON, (byte)EWeaponType.SWORD, lycan: true).Should().BeTrue();

        // the mark closes armour and helmets only: an ordinary item with the flag is worn as before
        rules.CanUse((uint)EAntiFlags.LYCAN, (byte)EItemType.ARMOR, 2, lycan: true).Should().BeTrue(); // a shield
        rules.CanUse((uint)EAntiFlags.LYCAN, (byte)EItemType.WEAPON, (byte)EWeaponType.SWORD, lycan: true).Should().BeTrue();
        rules.CanUse((uint)EAntiFlags.LYCAN, (byte)EItemType.COSTUME, 0, lycan: true).Should().BeTrue();

        // with the class off neither the flag nor the claw's kind says anything
        rules.CanUse((uint)EAntiFlags.LYCAN, (byte)EItemType.ARMOR, 0, lycan: false).Should().BeTrue();
        rules.CanUse(0, (byte)EItemType.WEAPON, (byte)EWeaponType.CLAW, lycan: false).Should().BeTrue();
    }

    /// <summary>A costume has no look for him, marked or not; with the class off his mark is nobody's and opens nothing</summary>
    [Fact]
    public void TheMark_OpensNoCostume_AndNothingWithTheClassOff()
    {
        var his = ClassRules.Of(EPlayerClass.LYCAN);
        var marked = (uint)(All | EAntiFlags.LYCAN);
        his.CanUse((uint)EAntiFlags.LYCAN, (byte)EItemType.COSTUME, 0, lycan: true).Should().BeFalse();
        his.CanUse(marked, (byte)EItemType.COSTUME, 0, lycan: true).Should().BeFalse();
        his.CanUse(marked, (byte)EItemType.ARMOR, 1, lycan: true).Should().BeTrue();
        his.CanUse(marked, (byte)EItemType.ARMOR, 0, lycan: false).Should().BeFalse();
        his.CanUse((uint)EAntiFlags.LYCAN, (byte)EItemType.ARMOR, 0, lycan: false).Should().BeTrue(); // closed to none of the four
    }

    [Fact]
    public void TheMarkOnOtherKinds_IsSaidOnce_WithTheFirstNumbers()
    {
        static ItemData Item(uint id, EItemType type, byte subtype, EAntiFlags anti) =>
            new() { Id = id, Type = (byte)type, Subtype = subtype, AntiFlags = (uint)anti };
        var logger = new ListLogger<ItemManager>();
        ItemManager.WarnLycanMarkElsewhere(logger,
        [
            Item(10, EItemType.WEAPON, (byte)EWeaponType.SWORD, EAntiFlags.LYCAN), Item(11, EItemType.ARMOR, 0, EAntiFlags.LYCAN),
            Item(12, EItemType.ARMOR, 2, EAntiFlags.LYCAN), Item(13, EItemType.WEAPON, (byte)EWeaponType.CLAW, EAntiFlags.LYCAN),
            Item(14, EItemType.USE, 0, 0)
        ]);
        logger.Messages.Should().ContainSingle().Which.Should().StartWith("2 item(s)").And.Contain("10, 12");
    }

    /// <summary>The item data may define the types of the classic table and the ones for and against Lycans, not the server's own</summary>
    [Theory]
    [InlineData(EApplyType.ATTACK_BONUS_DARK, true, true)]
    [InlineData(EApplyType.MANASHIELD, false, false)]
    [InlineData(EApplyType.SKILL_HIT_SP, false, false)]
    [InlineData(EApplyType.ATTACK_BONUS_LYCAN, true, false)]
    [InlineData(EApplyType.BLEEDING_REDUCE, true, false)]
    [InlineData((EApplyType)108, false, false)]
    public void TheTypesOfTheTables(EApplyType type, bool on, bool off)
    {
        ApplyTypes.OfTheTables((byte)type, lycan: true).Should().Be(on);
        ApplyTypes.OfTheTables((byte)type, lycan: false).Should().Be(off);
    }

    /// <summary>With the class off the item and bonus tables leave out the five types with the warnings they had</summary>
    [Fact]
    public void WithTheClassOff_TheTablesLeaveTheFiveTypesOut()
    {
        var logger = new ListLogger<ItemManager>();
        var applies = new ItemApplyData[] { new() { Type = (byte)EApplyType.BLEEDING_PCT, Value = 5 } };
        ItemManager.TableApplies(logger, 7, applies).Should().BeEmpty();
        logger.Messages.Should().ContainSingle().Which.Should().Contain("does not define: left out");
        ItemManager.TableApplies(logger, 7, applies, lycan: true).Should().HaveCount(1);

        const string row = "BLEEDING_PCT 10 1 2 3 4 5 1 1 1 1 1 1 1 1";
        var skipped = 0;
        ItemAttributeTables.Parse(row, (_, _) => skipped++).Should().BeEmpty();
        skipped.Should().Be(1);
        ItemAttributeTables.Parse(row, lycan: true).Should().HaveCount(1);
    }

    [Fact]
    public void TheMarketFilter_WithAByteThatIsNoClassInPlay_FiltersNothing()
    {
        var now = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        IndexRow Row(uint number, EAntiFlags anti) => new(
            new MarketListing { Number = number, Price = 10, Count = 1, VisibleAt = now, EndsAt = now.AddDays(1) },
            "item", (byte)EItemType.ARMOR, 0, 0, (uint)anti, 10);
        var copy = new MarketCopy(ImmutableArray.Create(Row(1, EAntiFlags.SHAMAN), Row(2, 0)), ImmutableDictionary<uint, uint>.Empty);
        List<uint> Found(int job, bool lycan) => MarketIndex
            .Search(copy, new MarketFilter((byte)job, 255, 255, 0, 255, 0, uint.MaxValue, "", lycan), Guid.NewGuid(), now, null)
            .Select(x => x.Number).ToList();

        for (var job = 4; job <= 254; job++)
        {
            Found(job, lycan: false).Should().Equal([1u, 2u], $"job {job}, the Lycan off");
            Found(job, lycan: true).Should().Equal(job == (int)EPlayerClass.LYCAN ? [2u] : [1u, 2u], $"job {job}, the Lycan on");
        }
    }
}

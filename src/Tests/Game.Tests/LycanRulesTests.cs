using System.Collections.Immutable;
using AwesomeAssertions;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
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
        ClassRules.Of(EPlayerClass.LYCAN).CanUse((uint)anti, (byte)type, 0).Should().Be(may);

    [Theory]
    [InlineData(EWeaponType.CLAW, (EAntiFlags)0, true)]
    [InlineData(EWeaponType.CLAW, All | EAntiFlags.LYCAN, true)]
    [InlineData(EWeaponType.SWORD, (EAntiFlags)0, false)] // a sword open to all four is still not for claws
    [InlineData(EWeaponType.ARROW, (EAntiFlags)0, false)]
    [InlineData(EWeaponType.WEDDING, (EAntiFlags)0, true)]
    public void HisWeapons(EWeaponType weapon, EAntiFlags anti, bool may) =>
        ClassRules.Of(EPlayerClass.LYCAN).CanUse((uint)anti, (byte)EItemType.WEAPON, (byte)weapon).Should().Be(may);

    [Theory]
    [InlineData(EPlayerClass.WARRIOR)]
    [InlineData(EPlayerClass.NINJA)]
    [InlineData(EPlayerClass.SURA)]
    [InlineData(EPlayerClass.SHAMAN)]
    public void NoClassicClass_WearsAClawOrWhatIsMarkedHis(EPlayerClass @class)
    {
        var rules = ClassRules.Of(@class);
        rules.CanUse(0, (byte)EItemType.WEAPON, (byte)EWeaponType.CLAW).Should().BeFalse();
        rules.CanUse((uint)EAntiFlags.LYCAN, (byte)EItemType.ARMOR, 0).Should().BeFalse();
        rules.CanUse(0, (byte)EItemType.WEAPON, (byte)EWeaponType.SWORD).Should().BeTrue();
    }

    /// <summary>The item data may define the types of the classic table and the ones for and against Lycans, not the server's own</summary>
    [Theory]
    [InlineData(EApplyType.ATTACK_BONUS_DARK, true)]
    [InlineData(EApplyType.MANASHIELD, false)]
    [InlineData(EApplyType.SKILL_HIT_SP, false)]
    [InlineData(EApplyType.ATTACK_BONUS_LYCAN, true)]
    [InlineData(EApplyType.BLEEDING_REDUCE, true)]
    [InlineData((EApplyType)108, false)]
    public void TheTypesOfTheTables(EApplyType type, bool may) => ApplyTypes.OfTheTables((byte)type).Should().Be(may);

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

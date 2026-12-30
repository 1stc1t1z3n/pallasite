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

    [Theory]
    [InlineData((EAntiFlags)0, EItemType.ARMOR, true)] // open to everybody
    [InlineData(EAntiFlags.SHAMAN, EItemType.WEAPON, false)] // closed to one of the four
    [InlineData(EAntiFlags.WARRIOR | EAntiFlags.SURA, EItemType.WEAPON, false)]
    [InlineData(All & ~EAntiFlags.ASSASSIN, EItemType.ARMOR, false)]
    [InlineData(All, EItemType.WEAPON, true)] // closed to all four: his
    [InlineData((EAntiFlags)0, EItemType.COSTUME, false)] // no costume has a look for him
    public void WhatHeMayWear(EAntiFlags anti, EItemType type, bool may) =>
        ClassRules.Of(EPlayerClass.LYCAN).CanUse((uint)anti, (byte)type).Should().Be(may);

    [Fact]
    public void TheMarketFilter_WithAByteThatIsNoClassInPlay_FiltersNothing()
    {
        var now = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        IndexRow Row(uint number, EAntiFlags anti) => new(
            new MarketListing { Number = number, Price = 10, Count = 1, VisibleAt = now, EndsAt = now.AddDays(1) },
            "item", (byte)EItemType.WEAPON, 0, 0, (uint)anti, 10);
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

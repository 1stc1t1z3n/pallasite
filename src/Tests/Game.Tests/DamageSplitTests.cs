using AwesomeAssertions;
using Pallasite.Game;
using Xunit;

#pragma warning disable CA5394 // seeded, for a reproducible property test

namespace Game.Tests;

/// <summary>BAL-05, second half: the split of a monster's experience and drops by the damage done (docs/design/damage-split.md)</summary>
public class DamageSplitTests
{
    private static readonly object PartyOne = new(), PartyTwo = new();

    private static (int[] Experience, int Owner) Split(int monsterExperience, int[] damage, object?[] party, bool[]? eligible = null,
        long extraTotal = 0)
    {
        var n = damage.Length;
        eligible ??= Enumerable.Repeat(true, n).ToArray();
        var leader = new int[n];
        var groupDamage = new long[n];
        var owner = DamageSplit.Group(damage, party, eligible, leader, groupDamage);
        var total = damage.Sum(d => (long)d) + extraTotal;
        var experience = new int[n];
        for (var i = 0; i < n; i++)
        {
            if (leader[i] == i) experience[i] = DamageSplit.Experience(monsterExperience, groupDamage[i], total);
        }

        return (experience, owner);
    }

    [Fact]
    public void Alone_TakesAll_AndOwnsTheDrops()
    {
        var (exp, owner) = Split(1000, [100], [null]);
        (exp[0], owner).Should().Be((1000, 0));
    }

    [Fact]
    public void TwoOutsideAParty_SplitByDamage_TheMostOwnsTheDrops()
    {
        var (exp, owner) = Split(1000, [300, 100], [null, null]);
        (exp[0], exp[1], owner).Should().Be((750, 250, 0));
    }

    [Fact]
    public void ATieOnDamage_GoesToTheFirstToHit()
    {
        var (exp, owner) = Split(1000, [50, 50], [null, null]);
        (exp[0], exp[1], owner).Should().Be((500, 500, 0));
    }

    [Fact]
    public void AParty_IsOneAttacker_TheDropsGoToItsBestMember()
    {
        // A alone 200, the party 100 + 100 + 150: the party did 350 and wins; its member that did 150 owns the drops
        var (exp, owner) = Split(1100, [200, 100, 100, 150], [null, PartyOne, PartyOne, PartyOne]);
        exp[0].Should().Be(400);
        exp[1].Should().Be(700, "the party's part, 350 of 550, goes to its leader entry");
        (exp[2], exp[3]).Should().Be((0, 0), "not leaders: the party shares its part as the party rule says");
        owner.Should().Be(3);
    }

    [Fact]
    public void TwoParties_AreTwoAttackers()
    {
        var (exp, owner) = Split(1000, [100, 100, 100, 300], [PartyOne, PartyOne, PartyTwo, PartyTwo]);
        (exp[0], exp[2], owner).Should().Be((333, 666, 3));
    }

    [Fact]
    public void AnAttackerWhoLeft_IsNotRewarded_AndHisPartIsLost()
    {
        var (exp, owner) = Split(1000, [300, 100], [null, null], [true, false]);
        (exp[0], exp[1], owner).Should().Be((750, 0, 0));
    }

    [Fact]
    public void ThePartyMemberWhoLeft_TakesHisDamageOffTheGroup()
    {
        // B and C are in a party, C is far away: the group is B's 100 alone of a total of 500
        var (exp, owner) = Split(1000, [300, 100, 100], [null, PartyOne, PartyOne], [true, true, false]);
        (exp[0], exp[1], exp[2], owner).Should().Be((600, 200, 0, 0));
    }

    [Fact]
    public void WhenNobodyIsRewarded_NobodyOwnsTheDrops()
    {
        var (exp, owner) = Split(1000, [10], [null], [false]);
        (exp[0], owner).Should().Be((0, -1));
    }

    [Fact]
    public void WhatTheTableCouldNotKeep_IsInTheTotal_SoTheSharesOnlyShrink()
    {
        var (exp, _) = Split(1000, [100, 100], [null, null], extraTotal: 200);
        exp.Sum().Should().Be(500);
    }

    [Fact]
    public void TheTable_CountsEachPlayerOnce_AndKeepsTheTotal()
    {
        var table = new DamageTable();
        table.Add(7, 30);
        table.Add(8, 10);
        table.Add(7, 5);
        table.Add(9, 0); // nothing taken: not an attacker
        (table.Count, table.Total, table[0].Damage, table[1].Damage).Should().Be((2, 45L, 35, 10));
    }

    [Fact]
    public void ATableThatIsFull_LetsABiggerNewcomerReplaceTheSmallest_AndKeepsEveryPointInTheTotal()
    {
        var table = new DamageTable();
        for (uint i = 1; i <= DamageTable.Slots; i++) table.Add(i, (int)i * 10); // 10 .. 80
        table.Add(100, 5);   // smaller than the smallest: only in the total
        table.Add(101, 50);  // replaces the 10
        table.Count.Should().Be(DamageTable.Slots);
        var ids = Enumerable.Range(0, table.Count).Select(i => table[i].PlayerId).ToArray();
        ids.Should().NotContain(1u).And.Contain(101u).And.NotContain(100u);
        table.Total.Should().Be(360 + 5 + 50);
    }

    [Fact]
    public void TheSharesNeverAddUpToMoreThanTheWhole_WhateverTheCase()
    {
        var random = new Random(12345);
        var objects = new object?[] { null, PartyOne, PartyTwo };
        for (var round = 0; round < 5000; round++)
        {
            var n = random.Next(1, DamageTable.Slots + 1);
            var damage = Enumerable.Range(0, n).Select(_ => random.Next(1, 100_000)).ToArray();
            var party = Enumerable.Range(0, n).Select(_ => objects[random.Next(objects.Length)]).ToArray();
            var eligible = Enumerable.Range(0, n).Select(_ => random.Next(4) != 0).ToArray();
            var monster = random.Next(0, 50_000_000);
            var (exp, owner) = Split(monster, damage, party, eligible, extraTotal: random.Next(0, 10_000));
            exp.Sum(e => (long)e).Should().BeLessThanOrEqualTo(monster, "round {0}", round);
            exp.Should().OnlyContain(e => e >= 0);
            if (eligible.Any(e => e)) owner.Should().BeGreaterThanOrEqualTo(0);
            else owner.Should().Be(-1);
        }
    }

    [Fact]
    public void TheTableAndTheTotal_NeverDisagree_UnderRandomHits()
    {
        var random = new Random(99);
        var table = new DamageTable();
        long expected = 0;
        for (var i = 0; i < 10_000; i++)
        {
            var dealt = random.Next(0, 5000);
            table.Add((uint)random.Next(1, 20), dealt);
            expected += dealt;
        }

        table.Total.Should().Be(expected);
        Enumerable.Range(0, table.Count).Sum(i => (long)table[i].Damage).Should().BeLessThanOrEqualTo(table.Total);
    }
}

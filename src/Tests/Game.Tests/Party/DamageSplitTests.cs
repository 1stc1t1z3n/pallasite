using AwesomeAssertions;
using Pallasite.Game;
using Xunit;

#pragma warning disable CA5394 // seeded, for a reproducible property test

namespace Game.Tests;

/// <summary>BAL-05, second half: the split of a monster's experience and drops by the damage done (docs/design/combat/damage-split.md)</summary>
public class DamageSplitTests
{
    private static readonly object PartyOne = new(), PartyTwo = new();

    private static (int[] Experience, int Owner) Split(int monsterExperience, long[] damage, object?[] party, bool[]? eligible = null)
    {
        var n = damage.Length;
        eligible ??= Enumerable.Repeat(true, n).ToArray();
        var leader = new int[n];
        var groupDamage = new long[n];
        var owner = DamageSplit.Group(damage, party, eligible, leader, groupDamage, out var rewarded, out var top);
        var experience = new int[n];
        for (var i = 0; i < n; i++)
        {
            if (leader[i] == i) experience[i] = DamageSplit.Experience(monsterExperience, groupDamage[i], rewarded, i == top);
        }

        return (experience, owner);
    }

    [Fact]
    public void Alone_TakesAll_AndOwnsTheDrops()
    {
        var (exp, owner) = Split(1000, [100], [null]);
        (exp[0], owner).Should().Be((1000, 0));
    }

    [Theory]
    [InlineData(1000, 840, 160)]
    [InlineData(5, 4, 0)]
    [InlineData(4, 3, 0)]
    public void TheFirstTakesAFifthCutDown_ThenTheDamageShareOfTheRest(int monster, int first, int second)
    {
        // 100 and 25: the first has 4/5 of the damage; 20 % of 5 is 1 (cut), of 4 is 0
        var (exp, _) = Split(monster, [100, 25], [null, null]);
        (exp[0] + exp[1]).Should().BeLessThanOrEqualTo(monster);
        (exp[0], exp[1]).Should().Be((first, second));
    }

    [Fact]
    public void TwoOutsideAParty_SplitByDamage_TheMostOwnsTheDrops()
    {
        var (exp, owner) = Split(1000, [300, 100], [null, null]);
        (exp[0], exp[1], owner).Should().Be((800, 200, 0), "the one with the most damage takes 20 % first, then 80 % by the damage: 200 + 600, 200");
    }

    [Fact]
    public void ATieOnDamage_GoesToTheFirstToHit()
    {
        var (exp, owner) = Split(1000, [50, 50], [null, null]);
        (exp[0], exp[1], owner).Should().Be((600, 400, 0), "a tie on damage: the 20 % goes to the first");
    }

    [Fact]
    public void AParty_IsOneAttacker_TheDropsGoToItsBestMember()
    {
        // A alone 200, the party 100 + 100 + 150: the party did 350 and wins; its member that did 150 owns the drops
        var (exp, owner) = Split(1100, [200, 100, 100, 150], [null, PartyOne, PartyOne, PartyOne]);
        exp[0].Should().Be(320);
        exp[1].Should().Be(780, "the party's 350 of 550 is the most: 20 % of 1100 and 350/550 of the rest, to its leader entry");
        (exp[2], exp[3]).Should().Be((0, 0), "not leaders: the party shares its part as the party rule says");
        owner.Should().Be(3);
    }

    [Fact]
    public void TwoParties_AreTwoAttackers()
    {
        var (exp, owner) = Split(1000, [100, 100, 100, 300], [PartyOne, PartyOne, PartyTwo, PartyTwo]);
        (exp[0], exp[2], owner).Should().Be((266, 733, 3));
    }

    [Fact]
    public void AnAttackerWhoLeft_IsNotRewarded_AndHisDamageComesOutOfTheTotal()
    {
        // B's 100 is not in the total any more: A, who did 300 of the 300 that can be rewarded, takes the whole experience
        var (exp, owner) = Split(1000, [300, 100], [null, null], [true, false]);
        (exp[0], exp[1], owner).Should().Be((1000, 0, 0));
    }

    [Fact]
    public void ThePartyMemberWhoLeft_TakesHisDamageOffTheGroup_AndOffTheTotal()
    {
        // B and C are in a party, C is far away: the group is B's 100 and the total 400 (A 300 + B 100)
        var (exp, owner) = Split(1000, [300, 100, 100], [null, PartyOne, PartyOne], [true, true, false]);
        (exp[0], exp[1], exp[2], owner).Should().Be((800, 200, 0, 0));
    }

    [Fact]
    public void WhenNobodyIsRewarded_NobodyOwnsTheDrops()
    {
        var (exp, owner) = Split(1000, [10], [null], [false]);
        (exp[0], owner).Should().Be((0, -1));
    }

    [Fact]
    public void TheTable_CountsEachPlayerAndPartyOnce_AndKeepsTheTotal()
    {
        var table = new DamageTable();
        table.Add(7, 0, 30);
        table.Add(8, 0, 10);
        table.Add(7, 0, 5);
        table.Add(7, 3, 20); // the same player, now in party 3: a line of its own, what was done before stays alone
        table.Add(9, 0, 0);  // nothing taken: not an attacker
        (table.Count, table.Total, table.Remainder).Should().Be((3, 65L, 0L));
        (table[0].Damage, table[1].Damage, table[2].Damage, table[2].PartyId).Should().Be((35L, 10L, 20L, 3L));
    }

    [Fact]
    public void MoreThanEightAttackers_TakeTheBiggerTable_NobodyIsLeftOut()
    {
        var table = new DamageTable();
        for (uint i = 1; i <= 30; i++) table.Add(i, 0, i);
        (table.Count, table.Remainder, table.Total).Should().Be((30, 0L, 465L));
        table.Release();
        table.Count.Should().Be(DamageTable.Inline);
    }

    private static DamageTable Full()
    {
        var table = new DamageTable();
        for (uint i = 1; i <= DamageTable.MaxLines; i++) table.Add(i, 0, i * 10L); // 10 .. 720; the last hitter is the 720
        return table;
    }

    [Fact]
    public void AFullTable_AHitSmallerThanTheSmallest_GoesToTheRemainder()
    {
        var table = Full();
        table.Add(1000, 0, 5);
        (table.Count, table.Remainder).Should().Be((DamageTable.MaxLines, 5L));
        Enumerable.Range(0, table.Count).Should().NotContain(i => table[i].PlayerId == 1000);
    }

    [Fact]
    public void AFullTable_ABiggerNewcomerReplacesTheSmallest_ItsDamageGoesToTheRemainder()
    {
        var table = Full();
        table.Add(1000, 0, 50);
        table.Remainder.Should().Be(10);
        var ids = Enumerable.Range(0, table.Count).Select(i => table[i].PlayerId).ToArray();
        ids.Should().Contain(1000u).And.NotContain(1u);
    }

    [Fact]
    public void AFullTable_TheKillersHit_AlwaysGetsALine_AndNeverPushesOutTheLatestAttacker()
    {
        var table = Full();
        table.Add(1000, 0, 1, lethal: true); // the smallest line is the 10 of player 1
        var ids = Enumerable.Range(0, table.Count).Select(i => table[i].PlayerId).ToArray();
        ids.Should().Contain(1000u).And.NotContain(1u);

        // the latest attacker (the 720) is protected even when it is the smallest
        var small = new DamageTable();
        for (uint i = 1; i <= DamageTable.MaxLines - 1; i++) small.Add(i, 0, 100 + i);
        small.Add(500, 0, 1); // the smallest of all, and the latest
        small.Add(501, 0, 1, lethal: true);
        Enumerable.Range(0, small.Count).Select(i => small[i].PlayerId).Should().Contain(500u).And.Contain(501u);
    }

    [Fact]
    public void TheTotal_IsAlwaysTheLinesPlusTheRemainder_UnderRandomHits()
    {
        var random = new Random(99);
        var table = new DamageTable();
        for (var i = 0; i < 20_000; i++)
        {
            table.Add((uint)random.Next(1, 200), random.Next(0, 3) == 0 ? random.Next(1, 4) : 0, random.Next(0, 5000), random.Next(50) == 0);
        }

        var lines = Enumerable.Range(0, table.Count).Sum(i => table[i].Damage);
        table.Total.Should().Be(lines + table.Remainder);
        table.Count.Should().BeLessThanOrEqualTo(DamageTable.MaxLines);
    }

    [Fact]
    public void TheSharesNeverAddUpToMoreThanTheWhole_AndNobodyOutsideAGroupLosesWhenAnotherIsNotRewarded()
    {
        var random = new Random(12345);
        var objects = new object?[] { null, PartyOne, PartyTwo };
        for (var round = 0; round < 5000; round++)
        {
            var n = random.Next(1, 12);
            var damage = Enumerable.Range(0, n).Select(_ => (long)random.Next(1, 100_000)).ToArray();
            var party = Enumerable.Range(0, n).Select(_ => objects[random.Next(objects.Length)]).ToArray();
            var eligible = Enumerable.Range(0, n).Select(_ => random.Next(4) != 0).ToArray();
            var monster = random.Next(0, int.MaxValue);
            var (exp, owner) = Split(monster, damage, party, eligible);
            exp.Sum(e => (long)e).Should().BeLessThanOrEqualTo(monster, "round {0}", round);
            exp.Should().OnlyContain(e => e >= 0);
            if (eligible.Any(e => e)) owner.Should().BeGreaterThanOrEqualTo(0);
            else owner.Should().Be(-1);

            // one more line that is not rewarded changes nothing for anybody: it is outside the total
            var (more, _) = Split(monster, [.. damage, 999_999], [.. party, null], [.. eligible, false]);
            more[..n].Should().Equal(exp);

            // when a line is not rewarded any more, no group that does not hold it gets less
            var k = random.Next(n);
            if (!eligible[k]) continue;
            var fewer = (bool[])eligible.Clone();
            fewer[k] = false;
            var (after, _) = Split(monster, damage, party, fewer);
            var leader = new int[n];
            DamageSplit.Group(damage, party, eligible, leader, new long[n], out _);
            for (var i = 0; i < n; i++)
            {
                if (leader[i] == i && leader[k] != i) after[i].Should().BeGreaterThanOrEqualTo(exp[i], "round {0}, line {1}", round, i);
            }
        }
    }
}

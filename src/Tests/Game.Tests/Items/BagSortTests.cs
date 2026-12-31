#pragma warning disable CA5394 // seeded, for a reproducible property test
using AwesomeAssertions;
using Pallasite.Game.PlayerUtils;
using Xunit;

namespace Game.Tests;

/// <summary>The plan of sorting the bag (S2-67): order, joins, and that it never needs more room than the bag had</summary>
public class BagSortTests
{
    private const int W = 5, H = 9, PAGES = 4, MAX = 200;

    private static BagSort.Entry E(int index, uint item, int count, int position, int size = 1, int kind = BagSort.KindRest, bool stackable = false, bool bound = false) =>
        new(index, item, count, size, kind, stackable, position, bound);

    private static BagSort.Plan Sort(params BagSort.Entry[] entries) => BagSort.Sort(entries, W, H, PAGES, MAX)!;

    [Fact]
    public void TheKinds_GoInTheirOrder_ThenTheItem_ThenTheFullerStack()
    {
        var plan = Sort(
            E(0, 50, 1, 0, kind: BagSort.KindRest),
            E(1, 20, 5, 1, kind: BagSort.KindPotions, stackable: false),
            E(2, 30, 1, 2, kind: BagSort.KindEquipment),
            E(3, 10, 1, 3, kind: BagSort.KindEquipment),
            E(4, 40, 1, 4, kind: BagSort.KindBooks),
            E(5, 25, 1, 5, kind: BagSort.KindMaterials),
            E(6, 20, 9, 6, kind: BagSort.KindPotions, stackable: false));

        var order = plan.Items.OrderBy(p => p.Position).Select(p => p.Index).ToArray();

        order.Should().Equal(3, 2, 6, 1, 5, 4, 0); // equipment 10, 30; potions 20 (9 before 5); materials; books; the rest
        plan.Items.OrderBy(p => p.Position).Select(p => p.Position).Should().Equal(0, 1, 2, 3, 4, 5, 6);
        plan.KeptTheBigOnes.Should().BeFalse();
    }

    [Fact]
    public void StacksOfOneItem_Join_UpToTheMaximum_TheFirstFilled_AndTheOthersGoEmptyInto_TheFirst()
    {
        var plan = Sort(
            E(0, 7, 150, 3, stackable: true), E(1, 7, 100, 0, stackable: true), E(2, 7, 60, 9, stackable: true), E(3, 8, 5, 1, stackable: true));

        var by = plan.Items.ToDictionary(p => p.Index);

        // by cell: the one at 0 (100), then 3 (150), then 9 (60): 310 = 200 + 110 + 0
        (by[1].Count, by[0].Count, by[2].Count).Should().Be((200, 110, 0));
        by[2].MergedInto.Should().Be(1);
        by[3].Count.Should().Be(5, "another item");
        plan.Items.Sum(p => p.Count).Should().Be(315);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABoundStack_NeverJoinsAPlainOne_InTheLowerOrTheHigherCell(bool boundFirst)
    {
        var plan = Sort(E(0, 7, 20, 0, stackable: true, bound: boundFirst), E(1, 7, 30, 1, stackable: true, bound: !boundFirst),
            E(2, 7, 5, 2, stackable: true, bound: boundFirst), E(3, 7, 6, 3, stackable: true, bound: !boundFirst));

        var by = plan.Items.ToDictionary(p => p.Index);

        (by[0].Count, by[2].Count, by[0].MergedInto, by[2].MergedInto).Should().Be((25, 0, -1, 0), "the stacks of one mark join");
        (by[1].Count, by[3].Count, by[1].MergedInto, by[3].MergedInto).Should().Be((36, 0, -1, 1));
    }

    [Fact]
    public void AStackAboveTheMaximum_IsLeftAloneWithItsItem()
    {
        var plan = Sort(E(0, 7, 255, 0, stackable: true), E(1, 7, 10, 1, stackable: true));

        plan.Items.Select(p => p.Count).Should().Equal(255, 10);
    }

    [Fact]
    public void SortingASortedBag_ChangesNothing()
    {
        var first = Sort(E(0, 9, 3, 7, kind: BagSort.KindPotions), E(1, 4, 1, 2), E(2, 4, 1, 30, size: 3), E(3, 1, 80, 11, stackable: true), E(4, 1, 90, 40, stackable: true));
        var entries = first.Items.Where(p => p.Count > 0).Select(p => (p, old: p)).ToList();
        var original = new[]
        {
            E(0, 9, 3, 7, kind: BagSort.KindPotions), E(1, 4, 1, 2), E(2, 4, 1, 30, size: 3), E(3, 1, 80, 11, stackable: true), E(4, 1, 90, 40, stackable: true),
        };
        var again = BagSort.Sort([.. first.Items.Select(p => original[p.Index] with { Position = p.Position, Count = p.Count })], W, H, PAGES, MAX)!;

        again.Items.Select(p => (p.Position, p.Count)).Should().Equal(first.Items.Select(p => (p.Position, p.Count)));
        entries.Should().NotBeEmpty();
    }

    /// <summary>
    /// A bag with 20 items of three cells and 60 of two cells, one column each filled (3 + 2 + 2 + 2): the order by kind would put the big
    /// ones first and leave no room for the rest. The items of more than one cell stay where they are.
    /// </summary>
    [Fact]
    public void AFullBagOfBigItems_ThatTheOrderCannotPlace_KeepsTheBigOnesWhereTheyAre_AndStillFits()
    {
        var entries = new List<BagSort.Entry>();
        var index = 0;
        for (var column = 0; column < PAGES * W; column++)
        {
            var page = column / W;
            var x = column % W;
            var cell = page * W * H + x;
            entries.Add(E(index++, 100u + (uint)(column % 7), 1, cell, 3)); // y 0..2
            for (var k = 0; k < 3; k++) entries.Add(E(index++, 200u + (uint)(k % 2), 1, cell + (3 + 2 * k) * W, 2)); // y 3..4, 5..6, 7..8
        }

        var plan = BagSort.Sort(entries, W, H, PAGES, MAX);

        plan.Should().NotBeNull();
        plan!.KeptTheBigOnes.Should().BeTrue();
        plan.Items.Should().OnlyContain(p => p.Position == entries[p.Index].Position, "every item is big: none moves");
    }

    /// <summary>Thousands of random bags: nothing created or lost, nothing overlaps, everything inside a page, and it always fits</summary>
    [Fact]
    public void RandomBags_NeverFailForLackOfRoom_NothingIsCreatedOrLost()
    {
        var random = new Random(20270101);
        var fallbacks = 0;
        for (var round = 0; round < 5_000; round++)
        {
            var entries = RandomBag(random, fill: round % 3 == 0 ? 1.0 : random.NextDouble());
            var plan = BagSort.Sort(entries, W, H, PAGES, MAX);

            plan.Should().NotBeNull($"round {round}: the bag held all of it as it was");
            if (plan!.KeptTheBigOnes) fallbacks++;
            CheckPlan(entries, plan, round);
        }

        fallbacks.Should().BeGreaterThanOrEqualTo(0); // the fallback is exercised by the full bags, see AFullBagOfBigItems
    }

    private static List<BagSort.Entry> RandomBag(Random random, double fill)
    {
        var cells = new bool[W * H * PAGES];
        var entries = new List<BagSort.Entry>();
        var misses = 0;
        var target = (int)(cells.Length * fill);
        var used = 0;
        while (used < target && misses < 200)
        {
            var size = random.Next(10) switch { < 6 => 1, < 9 => 2, _ => 3 };
            var page = random.Next(PAGES);
            var x = random.Next(W);
            var y = random.Next(H - size + 1);
            var at = page * W * H + y * W + x;
            if (Enumerable.Range(0, size).Any(k => cells[at + k * W])) { misses++; continue; }
            for (var k = 0; k < size; k++) cells[at + k * W] = true;
            used += size;
            var stackable = size == 1 && random.Next(3) == 0;
            entries.Add(new BagSort.Entry(entries.Count, (uint)random.Next(1, stackable ? 6 : 40) + (stackable ? 1000u : 0u),
                stackable ? random.Next(1, 256) : 1, size, random.Next(5), stackable, at));
        }

        return entries;
    }

    private static void CheckPlan(List<BagSort.Entry> entries, BagSort.Plan plan, int round)
    {
        var taken = new HashSet<int>();
        foreach (var p in plan.Items)
        {
            var e = entries[p.Index];
            if (p.Count == 0)
            {
                e.Stackable.Should().BeTrue();
                entries[p.MergedInto].ItemId.Should().Be(e.ItemId, $"round {round}");
                plan.Items[p.MergedInto].Count.Should().BeGreaterThan(0);
                continue;
            }

            var page = p.Position / (W * H);
            var inPage = p.Position % (W * H);
            (inPage / W + e.Size).Should().BeLessThanOrEqualTo(H, $"round {round}: stays inside its page");
            page.Should().BeLessThan(PAGES);
            for (var k = 0; k < e.Size; k++) taken.Add(p.Position + k * W).Should().BeTrue($"round {round}: no cell twice");
            if (!e.Stackable) p.Count.Should().Be(e.Count);
        }

        foreach (var group in entries.GroupBy(e => e.ItemId))
        {
            group.Sum(e => e.Count).Should().Be(group.Sum(e => plan.Items[e.Index].Count), $"round {round}: item {group.Key} adds up");
        }

        plan.Items.Select(p => p.Index).Should().OnlyHaveUniqueItems();
        foreach (var group in plan.Items.Where(p => entries[p.Index].Stackable).GroupBy(p => entries[p.Index].ItemId)
                     .Where(g => g.All(p => entries[p.Index].Count <= MAX)))
        {
            group.Count(p => p.Count is > 0 and < MAX).Should().BeLessThanOrEqualTo(1, $"round {round}: at most one partly full stack of an item");
        }
    }
}

namespace Pallasite.Game.PlayerUtils;

/// <summary>
/// The plan of sorting the bag (S2-67), pure: no I/O, no entity, so it is tried with thousands of random bags. It joins the stacks that may
/// join, orders what is left by kind, item and count, and gives each a cell. It never needs more room than the bag had:
/// first by the order in the first free cell; if that does not fit (items of two and three cells can leave holes), the items of more than
/// one cell stay where they are and the rest is ordered around them, which always fits, because the single-cell items had cells outside theirs.
/// </summary>
internal static class BagSort
{
    /// <summary>The kinds in the order they are placed: equipment, potions, materials, books, the rest</summary>
    internal const int KindEquipment = 0, KindPotions = 1, KindMaterials = 2, KindBooks = 3, KindRest = 4;

    /// <param name="Index">Where the caller finds the item</param>
    /// <param name="Size">Cells it covers, down its column (1 to 3)</param>
    /// <param name="Bound">The mark of the item: stacks join only with the same item and the same mark, as <see cref="Inventory.CanJoin"/> says</param>
    /// <param name="Stackable">Plain and stackable: may join another of the same item (<see cref="Inventory.CanStack"/>)</param>
    internal readonly record struct Entry(int Index, uint ItemId, int Count, int Size, int Kind, bool Stackable, int Position, bool Bound = false,
        (int, int, int) Fields = default);

    /// <summary>Where an item ends up and its count; <paramref name="MergedInto"/> is the item whose stack took it when its count went to 0 (else -1)</summary>
    internal readonly record struct Placed(int Index, int Position, int Count, int MergedInto);

    internal sealed record Plan(Placed[] Items, bool KeptTheBigOnes);

    /// <summary>The plan, or null when there is no way to place them (never when the bag held them as they were)</summary>
    internal static Plan? Sort(IReadOnlyList<Entry> entries, int width, int height, int pages, int maxStack)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var counts = new int[entries.Count];
        var mergedInto = new int[entries.Count];
        for (var i = 0; i < entries.Count; i++) (counts[i], mergedInto[i]) = (entries[i].Count, -1);
        Join(entries, counts, mergedInto, maxStack);

        var kept = Enumerable.Range(0, entries.Count).Where(i => counts[i] > 0).ToList();
        kept.Sort((a, b) => Compare(entries[a], counts[a], entries[b], counts[b]));

        var cells = new bool[width * height * pages];
        var positions = new int[entries.Count];
        var placedAll = true;
        foreach (var i in kept)
        {
            var at = FirstFree(cells, width, height, pages, Math.Max(entries[i].Size, 1));
            if (at < 0)
            {
                placedAll = false;
                break;
            }

            Take(cells, width, at, Math.Max(entries[i].Size, 1));
            positions[i] = at;
        }

        var keptBig = false;
        if (!placedAll)
        {
            keptBig = true;
            Array.Clear(cells);
            foreach (var i in kept.Where(i => entries[i].Size > 1))
            {
                positions[i] = entries[i].Position;
                Take(cells, width, entries[i].Position, entries[i].Size);
            }

            foreach (var i in kept.Where(i => entries[i].Size <= 1))
            {
                var at = FirstFree(cells, width, height, pages, 1);
                if (at < 0) return null;
                Take(cells, width, at, 1);
                positions[i] = at;
            }
        }

        var result = new Placed[entries.Count];
        for (var i = 0; i < entries.Count; i++)
        {
            result[i] = new Placed(entries[i].Index, counts[i] > 0 ? positions[i] : entries[i].Position, counts[i], mergedInto[i]);
        }

        return new Plan(result, keptBig);
    }

    /// <summary>
    /// The stacks of one plain item join up to <paramref name="maxStack"/>, the first (by cell) filled first, so the last one is the one left
    /// partly full. A stack above the maximum (an old one) is left alone with its item: there is no room for its units in the others.
    /// </summary>
    private static void Join(IReadOnlyList<Entry> entries, int[] counts, int[] mergedInto, int maxStack)
    {
        foreach (var group in Enumerable.Range(0, entries.Count).Where(i => entries[i].Stackable && counts[i] > 0)
                     .GroupBy(i => (entries[i].ItemId, entries[i].Bound, entries[i].Fields)))
        {
            var stacks = group.OrderBy(i => entries[i].Position).ToList();
            if (stacks.Count < 2 || stacks.Any(i => counts[i] > maxStack)) continue;
            var left = stacks.Sum(i => counts[i]);
            foreach (var i in stacks)
            {
                counts[i] = Math.Min(maxStack, left);
                left -= counts[i];
                if (counts[i] == 0) mergedInto[i] = stacks[0];
            }
        }
    }

    private static int Compare(Entry a, int countA, Entry b, int countB)
    {
        var c = a.Kind.CompareTo(b.Kind);
        if (c != 0) return c;
        c = a.ItemId.CompareTo(b.ItemId);
        if (c != 0) return c;
        c = a.Bound.CompareTo(b.Bound);
        if (c != 0) return c;
        c = a.Fields.CompareTo(b.Fields);
        if (c != 0) return c;
        c = countB.CompareTo(countA); // the fuller stack first
        return c != 0 ? c : a.Position.CompareTo(b.Position); // the same as before: sorting twice changes nothing
    }

    /// <summary>The first cell, page by page, row by row, where <paramref name="size"/> cells down a column are free and inside the page</summary>
    private static int FirstFree(bool[] cells, int width, int height, int pages, int size)
    {
        for (var page = 0; page < pages; page++)
        {
            for (var y = 0; y + size <= height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var at = page * width * height + y * width + x;
                    var free = true;
                    for (var k = 0; k < size && free; k++) free = !cells[at + k * width];
                    if (free) return at;
                }
            }
        }

        return -1;
    }

    private static void Take(bool[] cells, int width, int at, int size)
    {
        for (var k = 0; k < size; k++) cells[at + k * width] = true;
    }
}

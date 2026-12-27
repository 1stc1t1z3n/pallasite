using Pallasite.API.Core.Models;

namespace Pallasite.Game.PlayerUtils;

/// <summary>
/// The one way to look for or count the items of a number: a dungeon key is never one of them (it is a cell of the bag in memory, not an item
/// of the character)
/// </summary>
internal static class ItemNumbers
{
    public static IEnumerable<ItemInstance> OfNumber(this IEnumerable<ItemInstance> items, uint number) =>
        items.Where(i => i.ItemId == number && !i.IsKey);

    /// <summary>No allocation beyond what the list itself costs: asked at kills</summary>
    public static int CountOf(this IReadOnlyList<ItemInstance> items, uint number)
    {
        var count = 0;
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].ItemId == number && !items[i].IsKey) count += items[i].Count;
        }

        return count;
    }
}

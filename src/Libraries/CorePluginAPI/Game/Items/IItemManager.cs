using System.Diagnostics.CodeAnalysis;
using Pallasite.API.Core.Models;

namespace Pallasite.API;

public interface IItemManager
{
    ItemData? GetItem(uint id);
    bool TryGetItem(uint id, [NotNullWhen(true)] out ItemData? itemData);
    ItemData? GetItemByName(ReadOnlySpan<char> name);
    Task LoadAsync(CancellationToken token = default);
    ItemInstance CreateItem(ItemData proto, byte count = 1);
}

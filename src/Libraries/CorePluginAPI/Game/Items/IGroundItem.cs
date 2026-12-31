using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;

namespace Pallasite.API;

public interface IGroundItem : IEntity
{
    ItemInstance Item { get; }
    uint Amount { get; }
    string? OwnerName { get; }

    /// <summary>
    /// Claims the item for one pickup. Only the first caller gets true, so the same item is never credited
    /// twice, even before the map removes it on the next tick.
    /// </summary>
    bool TryClaim();

    /// <summary>
    /// Gives the claim back when the pickup failed (no inventory space), so the item can be picked up again.
    /// </summary>
    void ReleaseClaim();
}

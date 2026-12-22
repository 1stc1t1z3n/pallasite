using Microsoft.Extensions.DependencyInjection;
using Pallasite.Game.Persistence;

namespace Pallasite.Game.World.Entities;

public partial class PlayerEntity
{
    /// <summary>A market request of this player is waiting for the database: one at a time</summary>
    internal bool MarketBusy { get; set; }

    /// <summary>
    /// Queues the row of the player as it will be with <paramref name="add"/> yang more, and leaves memory as it is: the yang is written
    /// in the same unit as the rest of the flow, and comes into memory only when the write is known (see the market's flows)
    /// </summary>
    internal void QueueYangSnapshot(long add)
    {
        var before = Player.Gold;
        Player.Gold = (uint)Math.Clamp(before + add, 0, uint.MaxValue);
        SavePlayerSnapshot();
        Player.Gold = before;
    }

    /// <summary>
    /// A scope of its own for one market request: the database context of the player's scope is shared with the handlers of the same
    /// player (storage, guild), and a context takes one operation at a time
    /// </summary>
    internal IServiceScope CreateMarketScope() => _scopeFactory.CreateScope();
}

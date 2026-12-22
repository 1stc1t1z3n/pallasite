using Microsoft.Extensions.DependencyInjection;
using Pallasite.Game.Persistence;

namespace Pallasite.Game.World.Entities;

public partial class PlayerEntity
{
    /// <summary>A market request of this player is waiting for the database: one at a time</summary>
    internal bool MarketBusy { get; set; }

    /// <summary>
    /// A scope of its own for one market request: the database context of the player's scope is shared with the handlers of the same
    /// player (storage, guild), and a context takes one operation at a time
    /// </summary>
    internal IServiceScope CreateMarketScope() => _scopeFactory.CreateScope();
}

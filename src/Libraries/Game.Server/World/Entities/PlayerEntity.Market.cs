using Microsoft.Extensions.DependencyInjection;
using Pallasite.Game.Persistence;

namespace Pallasite.Game.World.Entities;

public partial class PlayerEntity
{
    /// <summary>A market request of this player is waiting for the database: one at a time</summary>
    internal bool MarketBusy { get; set; }

    internal IMarketRepository? MarketRepository => _scope.ServiceProvider.GetService<IMarketRepository>();
}

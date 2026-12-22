using Microsoft.Extensions.DependencyInjection;
using Pallasite.Game.Persistence;

namespace Pallasite.Game.World.Entities;

public partial class PlayerEntity
{
    /// <summary>A market request of this player is waiting for the database: one at a time</summary>
    internal bool MarketBusy { get; set; }

    /// <summary>
    /// Yang that a unit in flight writes and memory does not have yet: every snapshot of the player in the meantime carries memory plus this,
    /// so another flow's snapshot cannot overwrite what the unit wrote (a crash after the seal would lose it)
    /// </summary>
    internal long PendingYang { get; private set; }

    /// <summary>Starts carrying <paramref name="add"/> yang in the snapshots, and queues one now (inside the unit that writes it)</summary>
    internal void HoldYang(long add)
    {
        PendingYang += add;
        SavePlayerSnapshot();
    }

    /// <summary>The write is known (done or refused): the snapshots stop carrying the yang; the caller puts it in memory when it was done</summary>
    internal void ReleaseYang(long add) => PendingYang -= add;

    /// <summary>
    /// A scope of its own for one market request: the database context of the player's scope is shared with the handlers of the same
    /// player (storage, guild), and a context takes one operation at a time
    /// </summary>
    internal IServiceScope CreateMarketScope() => _scopeFactory.CreateScope();
}

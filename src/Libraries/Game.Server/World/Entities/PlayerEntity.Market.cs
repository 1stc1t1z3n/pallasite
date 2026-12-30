using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.Game.Extensions;
using Pallasite.Game.Market;
using Pallasite.Game.Persistence;

namespace Pallasite.Game.World.Entities;

public partial class PlayerEntity
{
    /// <summary>A market request of this player is waiting for the database: one at a time</summary>
    internal bool MarketBusy { get; set; }

    /// <summary>When the player last collected from the market (a timestamp of the time provider), for the pace</summary>
    internal long MarketLastCollect { get; set; }

    /// <summary>When the player last tried an act of the market (a timestamp of the time provider)</summary>
    internal long MarketLastAttempt { get; set; }

    // A unit that moves yang (a listing fee, a purchase, a refund, a collection) has an outcome that is not known until its commit answers.
    // While one is in flight no snapshot of the player is written on its own (it is marked as due): it could put an older gold over what the
    // unit writes, or write yang that the unit then loses. One is written when the outcome is known, and the logout save waits for the same.
    private int _yangFlight;
    private bool _snapshotDue, _assembling, _yangUnknown;
    private TaskCompletionSource? _yangIdle;

    internal int YangInFlight => _yangFlight;

    /// <summary>A yang unit begins: the snapshots wait until <see cref="EndYang"/></summary>
    internal void BeginYang()
    {
        if (_yangFlight++ == 0) _yangIdle = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>
    /// The outcome is known (done or refused), or it is not (<paramref name="unknown"/>: the database may or may not have the unit, so nothing of
    /// this player is written again in this session: the logout would put memory over it). Writes the snapshot that was due. Never throws: the callers
    /// clean up after it. A snapshot that fails is logged and stays due, for the next save of the player
    /// </summary>
    internal void EndYang(bool unknown = false)
    {
        if (unknown) EndUnsettled();
        if (--_yangFlight > 0) return;
        var idle = _yangIdle;
        _yangIdle = null;
        try
        {
            if (_snapshotDue && !_yangUnknown) SavePlayerSnapshot();
        }
        catch (Exception e)
        {
            _logger.LogError(e, "The snapshot of {Name} that waited for a yang unit failed: the next save writes it", Name);
        }

        idle?.TrySetResult(); // a waiting logout goes on on its own (not inside the finally of the flow that ended)
    }

    /// <summary>The unit's own snapshot is queued inside this scope (no await in it): it is the one that is written with the unit</summary>
    internal AssemblyScope AssemblingYang()
    {
        _assembling = true;
        return new AssemblyScope(this);
    }

    internal readonly struct AssemblyScope(PlayerEntity player) : IDisposable
    {
        public void Dispose() => player._assembling = false;
    }

    /// <summary>True while a yang unit of the player is in flight: every action that moves yang is refused for that one round trip</summary>
    internal bool YangBusy => _yangFlight > 0;

    /// <summary>A snapshot asked for now would wait or never be written: what must be saved with the player's row is refused</summary>
    internal bool SnapshotHeld => _yangFlight > 0 || _yangUnknown;

    /// <summary><see cref="SnapshotHeld"/>, with the player told so: skill points are not changed meanwhile</summary>
    internal bool RefusePointsWhileHeld()
    {
        if (!SnapshotHeld) return false;
        this.SendText(Texts.Skills.PointsNotNow);
        return true;
    }

    /// <summary>Seconds a logout waits for a yang unit (<c>Game:YangUnitWaitSeconds</c>); a test sets it</summary>
    internal int? YangWaitSeconds { get; set; }

    /// <summary>
    /// Completes when no yang unit of the player is in flight. With a database that does not answer it does not wait for ever: after the time
    /// it logs, treats the outcome as unknown (nothing of the player is written again, and the session ends) and goes on.
    /// </summary>
    internal async Task YangSettledAsync()
    {
        if (_yangUnknown) return; // taken as unknown already: nothing more is waited for
        var idle = _yangIdle?.Task;
        if (idle is null || idle.IsCompleted) return;
        var seconds = YangWaitSeconds ?? _scope.ServiceProvider.GetService<Microsoft.Extensions.Options.IOptions<GameOptions>>()?.Value.YangUnitWaitSeconds ?? 30;
        try
        {
            await idle.WaitAsync(TimeSpan.FromSeconds(seconds)); // no timer is left behind when the unit ends first
        }
        catch (TimeoutException)
        {
            _logger.LogError("A yang unit of {Name} did not finish in {Seconds} s: its outcome is treated as unknown and the session ends", Name, seconds);
            EndUnsettled();
        }
    }

    /// <summary>
    /// The one place an outcome becomes unknown: nothing of the player is written again, so the session does not go on. The close is not
    /// asked here when <see cref="CloseConnection"/> was called already; a connection closed some other way ignores it (it closes once)
    /// </summary>
    private void EndUnsettled()
    {
        _yangUnknown = true;
        if (!_closeAsked) CloseConnection(); // the failed write may have asked already
    }

    /// <summary>Queues the row of the player as it will be with <paramref name="add"/> more yang, and leaves memory as it is (inside the unit that writes it)</summary>
    internal void QueueYangSnapshot(long add)
    {
        if (_deadLettered || _handedOver) return;
        SyncRow();
        var memory = Player.Gold;
        Player.Gold = (uint)Math.Clamp(memory + add, 0, uint.MaxValue);
        _writeBehind?.SavePlayer(Player, _session);
        Player.Gold = memory;
    }

    /// <summary>
    /// A scope of its own for one market request: the database context of the player's scope is shared with the handlers of the same
    /// player (storage, guild), and a context takes one operation at a time
    /// </summary>
    internal IServiceScope CreateMarketScope() => _scopeFactory.CreateScope();

    /// <summary>When the player last asked to look (open, quote, own lists), in memory: they have a pace of their own</summary>
    internal long MarketLastLook { get; set; }

    /// <summary>Tells the account what arrived in its box (database read off the tick)</summary>
    internal Task AnnounceMarketAsync() => _scope.ServiceProvider.GetService<MarketService>()?.AnnounceAsync(this) ?? Task.CompletedTask;
}

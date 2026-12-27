using Microsoft.Extensions.Logging;
using Pallasite.API.Extensions;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

/// <summary>The wait before a log out, a change of character or a quit (docs/design/logout-wait.md), counted on the tick</summary>
public partial class PlayerEntity
{
    private readonly LogoutOptions _logout;

    private Func<Task>? _leave; // what he asked for, while the count runs
    private TimeSpan _leaveAt; // on HitClock
    private int _leaveSecondsTold;

    /// <summary>
    /// He asks to leave; <paramref name="leave"/> runs when the wait ends, at once with no wait. Asking again cancels, whichever of the
    /// three it was. Not started with a trade, a shop, a storage or an upgrade open or being written
    /// </summary>
    internal Task AskToLeaveAsync(Func<Task> leave)
    {
        if (LeftTheGame || Leaving is not null) return Task.CompletedTask; // on his way out already: once is enough

        if (_leave is not null)
        {
            _leave = null;
            this.SendText(Texts.Commands.LeaveCancelled);
            return Task.CompletedTask;
        }

        // the wait is chosen now: a hit that comes later does not make it longer
        var seconds = InFight(_logout.FightSeconds) ? _logout.FightSeconds : _logout.Seconds;
        if (seconds <= 0) return leave();

        if (IsBusyToLeave)
        {
            this.SendText(Texts.Commands.LeaveBusy);
            return Task.CompletedTask;
        }

        _leave = leave;
        _leaveAt = HitClock + TimeSpan.FromSeconds(seconds);
        _leaveSecondsTold = seconds;
        this.SendText(Texts.Commands.LeavingIn, seconds);
        return Task.CompletedTask;
    }

    private bool IsBusyToLeave =>
        Trade is not null || Shop is not null || OwnShop is not null || Visiting is not null || Storage.IsActive || SashWindow.IsOpen ||
        _refinement?.IsOpen == true || PendingTrades != 0 || RewardPending || MarketBusy || YangBusy || TravelPaying || SkillResetInFlight ||
        _readingManual || Inventory.Items.Any(Bag.IsBusy);

    /// <summary>A plain close-range hit, given or taken, cancels the count</summary>
    internal void CancelLeavingForAHit()
    {
        if (_leave is null) return;
        _leave = null;
        this.SendText(Texts.Commands.LeaveCancelledByHit);
    }

    private void CountDownToLeave()
    {
        if (_leave is not { } leave) return;

        var left = (int)Math.Ceiling((_leaveAt - HitClock).TotalSeconds);
        if (left > 0)
        {
            if (left >= _leaveSecondsTold) return;
            _leaveSecondsTold = left;
            this.SendText(Texts.Commands.LeavingIn, left);
            return;
        }

        _leave = null;
        if (!SessionGoesOn) return; // gone another way meanwhile (a warp, a lost connection, a kick)
        if (IsBusyToLeave) // opened or being written during the count
        {
            this.SendText(Texts.Commands.LeaveBusy);
            return;
        }

        GameEventManager.RunWithoutWaiting(leave(), _logger);
    }
}

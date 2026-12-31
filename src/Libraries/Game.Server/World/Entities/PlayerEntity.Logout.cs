using Microsoft.Extensions.Logging;
using Pallasite.API.Extensions;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

/// <summary>The wait before a log out, a change of character or a quit (docs/design/world/logout-wait.md), counted on the tick</summary>
public partial class PlayerEntity
{
    private readonly LogoutOptions _logout;

    private Func<Task>? _leave; // what he asked for, while the count runs
    private TimeSpan _leaveAt; // on HitClock
    private int _leaveSecondsTold;
    private TimeSpan? _windowSeenAt; // on HitClock: the last tick a window of goods was open

    /// <summary>
    /// He asks to leave; <paramref name="leave"/> runs when the wait ends, at once with no wait. Asking again cancels, whichever of the
    /// three it was. Not started with a trade, a shop, a storage, a craft or an upgrade open or being written, nor for
    /// <see cref="LogoutOptions.AfterWindowSeconds"/> after such a window has closed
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
        var seconds = HadABlow(_logout.FightSeconds) ? _logout.FightSeconds : _logout.Seconds;
        if (seconds <= 0) return leave();

        // a trade he took no part in is cancelled by the asking, and starts no wait
        CancelIdleTrade();

        // a window that only waits at its question is closed by the asking, and its seconds run from here
        if (Trade is null && WindowOpen && !BeingWritten)
        {
            _windowSeenAt = HitClock;
            EndQuestions();
        }

        if (RefusedToLeave()) return Task.CompletedTask;

        _leave = leave;
        _leaveAt = HitClock + TimeSpan.FromSeconds(seconds);
        _leaveSecondsTold = seconds;
        this.SendText(Texts.Commands.LeavingIn, seconds);
        return Task.CompletedTask;
    }

    /// <summary>A trade another asked of him, in which he took no part, does not hold him</summary>
    private void CancelIdleTrade()
    {
        if (Trade is { } trade && !trade.TookPart(this)) trade.CancelBy(this);
    }

    private bool WindowOpen =>
        Trade is not null || Shop is not null || OwnShop is not null || Visiting is not null || Storage.IsActive || SashWindow.IsOpen ||
        _refinement?.IsOpen == true || CurrentQuest is Quest.AlchemistQuest or Quest.BrewingQuest or Quest.GuildAlchemistQuest;

    private bool IsBusyToLeave => WindowOpen || BeingWritten;

    private bool BeingWritten => PendingTrades != 0 || RewardPending || MarketBusy || YangBusy || TravelPaying || SkillResetInFlight ||
        _readingManual || Inventory.Items.Any(Bag.IsBusy);

    /// <summary>His count to leave runs, or he is already on his way out</summary>
    internal bool IsOnTheWayOut => _leave is not null || Leaving is not null;

    /// <summary>A window of his has just closed: the seconds after it run from now</summary>
    internal void NoteWindowClosed() => _windowSeenAt = HitClock;

    /// <summary>Says why he may not leave now, if something holds him</summary>
    private bool RefusedToLeave()
    {
        if (IsBusyToLeave)
        {
            this.SendText(Texts.Commands.LeaveBusy);
            return true;
        }

        if (_windowSeenAt is not { } at) return false;
        var left = (int)Math.Ceiling((at + TimeSpan.FromSeconds(_logout.AfterWindowSeconds) - HitClock).TotalSeconds);
        if (left <= 0) return false;
        this.SendText(Texts.Commands.LeaveAfterWindow, left);
        return true;
    }

    /// <summary>A plain close-range hit, given or taken, cancels the count</summary>
    internal void CancelLeavingForAHit()
    {
        if (_leave is null) return;
        _leave = null;
        this.SendText(Texts.Commands.LeaveCancelledByHit);
    }

    private void CountDownToLeave()
    {
        // ponytail: looked at once a tick, so a window opened and closed within one tick is not seen; a hook on each close if that ever matters
        // a trade notes its own end, for who took part in it
        if (Trade is null && WindowOpen) _windowSeenAt = HitClock;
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
        if (RefusedToLeave()) return; // opened or being written during the count

        GameEventManager.RunWithoutWaiting(leave(), _logger);
    }
}

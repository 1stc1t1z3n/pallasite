using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.World;
using Pallasite.API;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

/// <summary>
/// The stamina of running (docs/design/characters/running-stamina.md). <see cref="PlayerData.Stamina"/> is the value, kept up to date on the tick while it
/// falls, so every save has it. The client counts by itself between the two command texts: nothing is sent at each step
/// </summary>
public partial class PlayerEntity
{
    private enum Rest
    {
        None,
        Standing,
        Walking,
    }

    private static readonly TimeSpan RunGap = TimeSpan.FromMilliseconds(500); // kept moving this long past a report's travel, so a late one does not end the fall

    private StaminaOptions _stamina = new();
    private TimeSpan _movingUntil = Never, _restSince;
    private double _owed; // the part of a point fallen and not yet taken
    private int _fallRate;
    private bool _falling, _spent, _walkChosen, _toldWalking;
    private double _walkRoom; // the ground a walker could have covered since his last step
    private TimeSpan _walkRoomAt;
    private ServerTimestamp? _runStep; // the step under way when a walk began: it may still end at a run
    private Rest _rest;

    /// <summary>Nothing left: he only walks, until it comes back in one go</summary>
    private bool Spent => _spent;

    /// <summary>As he is seen: by his own choice, or forced on foot with nothing left (a mount runs on)</summary>
    internal bool Walking => MountVnum == 0 && (_walkChosen || Spent);

    private bool NoWalkMotion => PolymorphVnum != 0 &&
                                 _animationManager.GetAnimation(PolymorphVnum, AnimationType.RUN, AnimationSubType.GENERAL) is not null &&
                                 _animationManager.GetAnimation(PolymorphVnum, AnimationType.WALK, AnimationSubType.GENERAL) is null;

    /// <summary>A form without a walking motion and nothing left: he stands where he is and cannot hit</summary>
    internal bool IsRooted => Spent && MountVnum == 0 && NoWalkMotion;

    /// <summary>Held to a walker's pace: every walk, chosen or forced, that has a motion</summary>
    private bool AtWalkersPace => Walking && !NoWalkMotion;

    protected override AnimationType StepMotion => Walking ? AnimationType.WALK : AnimationType.RUN;

    internal long MaxStamina => _stamina.Enabled ? KeptStamina() : 0;

    private long KeptStamina()
    {
        if (_maxDirty) RefreshMax();
        return _maxStamina;
    }

    /// <summary>/set_walk_mode and /set_run_mode: the client's own key. Those around hear it at the next tick</summary>
    internal void ChooseWalk(bool walk)
    {
        _walkChosen = walk;
        NeedTick();
    }

    /// <summary>Back to the maximum: standing or walking long enough, a level gained, the Fruit Cake</summary>
    internal void RefillStamina()
    {
        if (!_stamina.Enabled) return;
        (Player.Stamina, _spent, _owed) = (MaxStamina, false, 0);
        SendStamina();
        if (_falling) StartFall(); // the client's own count would win otherwise
    }

    /// <summary>The Fruit Cake (docs/design/characters/running-stamina.md): used up only when there is something to fill</summary>
    internal async Task EatFruitCakeAsync(ItemInstance cake)
    {
        if (Dead || !_stamina.Enabled || Player.Stamina >= MaxStamina) return;
        var (before, spent, owed) = (Player.Stamina, _spent, _owed);
        await UseOneAsync(cake, effect: RefillStamina, undo: () =>
        {
            (Player.Stamina, _spent, _owed) = (before, spent, owed);
            SendStamina();
            if (_falling) StartFall();
        });
    }

    private int FallRate => Math.Max(1, _stamina.FallPerSecond * (100 - _specialGains.StaminaSaved) / 100);

    private void SendStamina() => this.SendPointChange(EPoint.STAMINA, 0);

    private void StartFall()
    {
        (_falling, _fallRate) = (true, FallRate);
        SendStamina();
        this.SendChatCommand($"StartStaminaConsume {_fallRate} {Player.Stamina}");
    }

    private bool AttackedLately(TimeSpan now) => now - _lastAttackAt < TimeSpan.FromSeconds(_stamina.AfterAttackSeconds);

    private const double WalkRoomMs = 1000; // what a late walker's report may cover in one go

    private double RunPace => GetRunSpeedPerMs() ?? RunSpeedPerMs(FALLBACK_RUN_ANIMATION_SPEED, MovementSpeed);

    /// <summary>The step under way when the walk began is still the one under way</summary>
    private bool EndingARun => State == EEntityState.MOVING && _runStep == MovementStart;

    /// <summary>
    /// The ground to a position that the movement check accepted, whatever the packet. It is charged by the pace it was made at, as the time it
    /// takes to run it: reports that come late or far apart cost the same as frequent ones, and more than a walker covers is a run, whatever the walk mode says
    /// </summary>
    internal void NoteStep()
    {
        var now = HitClock;
        var distance = _movement.LastDistance;
        var walker = AtWalkersPace;
        var pace = (walker && !EndingARun ? FootSpeed : RunPace) * SpeedFactor;
        if (distance <= 0 || pace <= 0) return;

        var ran = !walker;
        if (walker)
        {
            var walk = FootSpeed;
            _walkRoom = Math.Min(walk * WalkRoomMs, _walkRoom + (now - _walkRoomAt).TotalMilliseconds * walk * MovementValidator.RateMargin);
            ran = distance > _walkRoom;
            _walkRoom = Math.Max(0, _walkRoom - distance);
            if (ran) (pace, _restSince) = (RunPace * SpeedFactor, now); // it breaks the rest of a walk too
        }
        else
        {
            _walkRoom = 0;
        }

        _walkRoomAt = now;
        var travel = TimeSpan.FromMilliseconds(distance / pace);
        _movingUntil = now + travel + RunGap;
        if (!ran || !_stamina.Enabled || MountVnum != 0 || Spent || Dead || !AttackedLately(now)) return;

        // a walker is not told of a fall: the point alone says what is left
        if (!walker && (!_falling || FallRate != _fallRate)) StartFall();
        _owed += FallRate * travel.TotalSeconds;
        var whole = (long)_owed;
        _owed -= whole;
        Player.Stamina = Math.Max(0, Player.Stamina - whole);
        if (Player.Stamina > 0)
        {
            if (walker && whole > 0) SendStamina();
            return;
        }

        // in this order, for the client does nothing by itself at 0: the point, the walk, the end of its count
        SendStamina();
        _spent = true;
        TellWalkMode();
        this.SendChatCommand("StopStaminaConsume 0");
        _falling = false;
    }

    private void StopFall()
    {
        _falling = false;
        SendStamina();
        this.SendChatCommand($"StopStaminaConsume {Player.Stamina}");
    }

    private void TickStamina()
    {
        if (_stamina.Enabled)
        {
            var now = HitClock;
            var moving = State == EEntityState.MOVING || now < _movingUntil;
            var onFoot = MountVnum == 0;
            var walking = AtWalkersPace; // a form without a walking motion runs, whatever the mode

            if (_falling && !(moving && onFoot && !walking && !Dead && AttackedLately(now))) StopFall();

            // no return in the saddle (public page: it stops falling there, and does not come back)
            var rest = !onFoot ? Rest.None : !moving ? Rest.Standing : walking ? Rest.Walking : Rest.None;
            if (rest != _rest)
            {
                // he stopped when his last step ended, not after the margin kept for a late report
                var margin = rest == Rest.Standing && now - _movingUntil < RunGap ? RunGap : TimeSpan.Zero;
                (_rest, _restSince) = (rest, now - margin);
            }

            if (rest != Rest.None && !Dead && Player.Stamina < MaxStamina &&
                now - _restSince >= TimeSpan.FromSeconds(rest == Rest.Standing ? _stamina.StandSeconds : _stamina.WalkSeconds))
            {
                RefillStamina();
            }
        }

        if (Walking != _toldWalking) TellWalkMode();
    }

    private void TellWalkMode()
    {
        _toldWalking = Walking;
        if (_toldWalking && !NoWalkMotion)
        {
            // from here a walker's pace, chosen or forced, with room for delay: the step under way was begun at a run
            _movement.Cap(FootSpeed * MovementValidator.BurstMs);
            _runStep = State == EEntityState.MOVING ? MovementStart : null;
        }

        var packet = new WalkMode { Vid = Vid, Mode = _toldWalking ? WalkMode.Walk : WalkMode.Run };
        Connection.Send(packet);
        foreach (var nearby in NearbyEntities)
        {
            if (nearby is IPlayerEntity { Connection: { } connection } other && !ReferenceEquals(other, this)) connection.Send(packet);
        }
    }

    /// <summary>Whoever comes to see a walker is told so; on his own screen, which begins anew, the count of a fall is gone too</summary>
    private void ShowWalkMode(IConnection connection)
    {
        if (ReferenceEquals(connection, Connection))
        {
            _falling = false;
            _toldWalking = Walking;
        }

        if (Walking) connection.Send(new WalkMode { Vid = Vid, Mode = WalkMode.Walk });
    }
}

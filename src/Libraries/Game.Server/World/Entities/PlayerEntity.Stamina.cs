using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.API;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

/// <summary>
/// The stamina of running (docs/design/running-stamina.md). <see cref="PlayerData.Stamina"/> is the value, kept up to date on the tick while it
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

    private static readonly TimeSpan RunGap = TimeSpan.FromMilliseconds(500); // the reports of a runner come every 300 ms

    private StaminaOptions _stamina = new();
    private TimeSpan _steppedAt = Never, _restSince, _fallAt;
    private long _fallFrom;
    private int _fallRate;
    private bool _falling, _spent, _walkChosen, _toldWalking;
    private Rest _rest;

    /// <summary>A report of a step on the way, and its end</summary>
    internal void NoteStep(bool running) => _steppedAt = running ? HitClock : Never;

    /// <summary>Nothing left: he only walks, until it comes back in one go</summary>
    private bool Spent => _spent;

    /// <summary>As he is seen: by his own choice, or forced on foot with nothing left (a mount runs on)</summary>
    internal bool Walking => MountVnum == 0 && (_walkChosen || Spent);

    /// <summary>A form without a walking motion and nothing left: he stands where he is and cannot hit</summary>
    internal bool IsRooted => Spent && MountVnum == 0 && PolymorphVnum != 0 &&
                              _animationManager.GetAnimation(PolymorphVnum, AnimationType.RUN, AnimationSubType.GENERAL) is not null &&
                              _animationManager.GetAnimation(PolymorphVnum, AnimationType.WALK, AnimationSubType.GENERAL) is null;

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
        Player.Stamina = MaxStamina;
        _spent = false;
        SendStamina();
        if (_falling) StartFall(HitClock); // the client's own count would win otherwise
    }

    /// <summary>The Fruit Cake (docs/design/running-stamina.md): used up only when there is something to fill</summary>
    internal async Task EatFruitCakeAsync(ItemInstance cake)
    {
        if (Dead || !_stamina.Enabled || Player.Stamina >= MaxStamina) return;
        var (before, spent) = (Player.Stamina, _spent);
        await UseOneAsync(cake, effect: RefillStamina, undo: () =>
        {
            (Player.Stamina, _spent) = (before, spent);
            SendStamina();
        });
    }

    private int FallRate => Math.Max(1, _stamina.FallPerSecond * (100 - _specialGains.StaminaSaved) / 100);

    private void SendStamina() => this.SendPointChange(EPoint.STAMINA, 0);

    private void StartFall(TimeSpan now)
    {
        (_falling, _fallAt, _fallFrom, _fallRate) = (true, now, Player.Stamina, FallRate);
        SendStamina();
        this.SendChatCommand($"StartStaminaConsume {_fallRate} {_fallFrom}");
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
            var moving = State == EEntityState.MOVING || now - _steppedAt < RunGap;
            var onFoot = MountVnum == 0;
            var walking = Walking;

            if (moving && onFoot && !walking && !Dead && now - _lastAttackAt < TimeSpan.FromSeconds(_stamina.AfterAttackSeconds))
            {
                if (!_falling || FallRate != _fallRate) StartFall(now);
                Player.Stamina = Math.Max(0, _fallFrom - (long)(_fallRate * (now - _fallAt).TotalSeconds));
                if (Player.Stamina == 0)
                {
                    // in this order, for the client does nothing by itself at 0: the point, the walk, the end of its count
                    var before = FootSpeed; // of the run, still: the step under way was begun at it
                    SendStamina();
                    _spent = true;
                    TellWalkMode();
                    this.SendChatCommand("StopStaminaConsume 0");
                    _falling = false;
                    _movement.Cap(FootSpeed * MovementValidator.BurstMs); // what a walker may have, from this moment
                    (_formStepSpeed, _formStepUntil) = (before, now + TimeSpan.FromMilliseconds(_horse.StepGraceMs));
                }
            }
            else if (_falling)
            {
                StopFall();
            }

            var rest = !moving ? Rest.Standing : walking ? Rest.Walking : Rest.None;
            if (rest != _rest) (_rest, _restSince) = (rest, now);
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

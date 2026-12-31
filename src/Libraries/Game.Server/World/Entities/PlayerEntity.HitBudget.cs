using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Skills;
using Microsoft.Extensions.Logging;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.World.Entities;

/// <summary>
/// The budget of swings, the one rule for the pace of the plain hits and shots together (<see cref="IsSpeedHack"/>; skills have their own). The budget holds what a bunch
/// of packets delivers, so hits that arrive together are paid from it, and it is filled at the honest rate.
/// A swing is what the client opens with a COMBO move at the start of each blow; it pays one swing of the budget there, and the hits that follow belong to it
/// (each target once, 16 targets at most: a real client sends one hit on a target for each blow, a dagger's two hit windows too) until the next one opens or the blow's time is over. A hit with no open swing
/// (a client that sends no move, a move that came late, a target hit again) opens one itself and pays. What the hits themselves carry
/// (<c>ComboMotion</c>, <c>Time</c>) is not trusted. The budget is filled by one swing for each honest interval, with <see cref="HitBudgetMargin"/> on top,
/// and holds <see cref="HitBudgetSize"/>, so a line that stalls for two seconds does not refuse what it then delivers
/// </summary>
public partial class PlayerEntity
{
    /// <summary>What the budget holds, by default (<see cref="BattleOptions.HitBudgetSwings"/>): swings. Enough for a stall of 1.4 s at speed 170 for every class, on foot and in the saddle (see the tests)</summary>
    internal const double HitBudgetSize = 5;

    /// <summary>On top of the honest rate by default: the first three blows' average, plus 15 %</summary>
    internal const double HitBudgetMargin = 1.15;

    private const int SwingTargets = 16; // as the client's most targets for one blow
    private const int DefaultFormBlowMs = 1000;

    /// <summary>
    /// A swing stays open for two blows and this: a line that stalls delivers the move at the end of one bunch and its hit in the next. What stays
    /// free for that long is only new targets (16 at most), never a target again, so the grace adds no hit on a target already hit
    /// </summary>
    private const int SwingGraceMs = 2000;

    private readonly int _budgetSize;
    private readonly double _budgetRate;
    private double _budget, _budgetAt = double.NaN, _swingUntil = double.NegativeInfinity;
    private bool _swingDry, _formBlowLogged;
    private int _swingCount;
    private readonly uint[] _swingVids = new uint[SwingTargets];
    private readonly byte[] _swingHits = new byte[SwingTargets];
    private readonly int[] _dryBuckets = new int[6]; // ten seconds each: a minute with no allocation, whatever a hostile client sends
    private long _dryBucket;

    /// <summary>How often the budget ran dry in the last minute: for the staff's eyes, it has no punishment of its own</summary>
    internal int HitBudgetDryInLastMinute
    {
        get
        {
            Advance(Connection.Server.Clock.Elapsed.TotalMilliseconds);
            return _dryBuckets.Sum();
        }
    }

    /// <summary>The budget back to full (what a long quiet does; for tests that look at something else)</summary>
    internal void FillHitBudget() => _budget = _budgetSize;

    private void Advance(double now)
    {
        var bucket = (long)(now / 10_000);
        for (var i = _dryBucket; i < bucket && i < _dryBucket + _dryBuckets.Length; i++) _dryBuckets[(i + 1) % _dryBuckets.Length] = 0;
        _dryBucket = Math.Max(_dryBucket, bucket);
    }

    /// <summary>The honest time of one blow, in ms, at the speed the server knows: a form's attack motion, the average of the first three blows of the weapon otherwise</summary>
    internal double HonestBlowMs()
    {
        double step;
        if (Form is not null)
        {
            if (_animationManager.GetAnimation(Form.Id, AnimationType.ATTACK, AnimationSubType.GENERAL) is { MotionDuration: > 0 } motion)
            {
                step = motion.MotionDuration * 1000;
            }
            else
            {
                step = DefaultFormBlowMs;
                if (!_formBlowLogged)
                {
                    _formBlowLogged = true;
                    _logger.LogWarning("The form {Vnum} has no attack motion: the budget of swings counts {Ms} ms a blow", Form.Id, DefaultFormBlowMs);
                }
            }
        }
        else
        {
            var weapon = Inventory.EquipmentWindow.Weapon;
            var proto = weapon is null ? null : _itemManager.GetItem(weapon.ItemId);
            step = proto is not null && proto.IsType(EItemType.WEAPON)
                ? _comboSpeeds?.HonestStep(ClassRules.MotionLook(Player.PlayerClass), ClassRules.MotionWeapon((EWeaponType)proto.Subtype), MountVnum != 0,
                    ComboOn && Skills is PlayerSkills skills ? (int)skills.GetSkillLevel(ESkill.COMBO) : 0) ?? ComboSpeeds.Unloaded
                : 1000;
        }

        return step * 100 / Math.Max(1, (int)AttackSpeed);
    }

    private void Refill(double now)
    {
        if (!double.IsNaN(_budgetAt))
        {
            _budget = Math.Min(_budgetSize, _budget + (now - _budgetAt) * _budgetRate / HonestBlowMs());
        }

        _budgetAt = now;
    }

    /// <summary>
    /// The longer chain of the Combo, switched by using the skill. It is this entity's alone: a map change and a new login make a new one, off
    /// (docs/project/classic-parity.md)
    /// </summary>
    internal bool ComboOn { get; private set; }

    /// <summary>The shortest time between two switches by use: a second one sooner is dropped</summary>
    private const int ComboSwitchGapMs = 300;

    private double _comboSwitchedAt = double.NegativeInfinity;

    /// <summary>The use of the skill: switches, unless it only just did</summary>
    internal bool TrySwitchCombo()
    {
        var now = Connection.Server.Clock.Elapsed.TotalMilliseconds;
        if (now - _comboSwitchedAt < ComboSwitchGapMs) return false;
        _comboSwitchedAt = now;
        SetCombo(!ComboOn);
        return true;
    }

    /// <summary>Switches it and tells the client, which keeps a state of its own</summary>
    internal void SetCombo(bool on)
    {
        Refill(Connection.Server.Clock.Elapsed.TotalMilliseconds); // the time gone by is paid at the pace it had
        ComboOn = on;
        this.SendChatCommand(on ? "combo 1" : "combo 0");
    }

    /// <summary>At the entry of the game: off, said to a client that could still have it on from before a map change or a login</summary>
    internal void SendComboOff()
    {
        if (Skills is PlayerSkills skills && (int)skills.GetSkillLevel(ESkill.COMBO) > 0) SetCombo(false);
    }

    /// <summary>The COMBO move of a blow (or a hit with no swing open): opens a swing and pays it</summary>
    internal void OpenSwing()
    {
        var now = Connection.Server.Clock.Elapsed.TotalMilliseconds;
        Refill(now);
        _swingUntil = now + 2 * HonestBlowMs() + SwingGraceMs;
        _swingCount = 0;
        _swingDry = _budget < 1;
        if (_swingDry)
        {
            Advance(now);
            _dryBuckets[_dryBucket % _dryBuckets.Length]++;
            if (_dryBuckets[_dryBucket % _dryBuckets.Length] % 50 == 0)
            {
                _logger.LogWarning("The budget of swings of {Name} ran dry {Count} times in the last minute", Name, HitBudgetDryInLastMinute);
            }

            return;
        }

        _budget -= 1;
    }

    /// <summary>A plain hit or shot on <paramref name="vid"/>: whether the swing it belongs to has paid</summary>
    private bool SwingAllows(uint vid, double now)
    {
        if (_budgetSize == 0) return true;
        if (now >= _swingUntil || _swingDry) OpenSwing(); // a swing that could not be paid is tried again by the next hit: the budget may have filled since
        for (var i = 0; i < _swingCount; i++)
        {
            if (_swingVids[i] != vid) continue;

            if (_swingHits[i] < 1) break;

            // the client sends one hit on a target for each blow, a dagger's two hit windows too (it was read from a real one): it is another swing, announced or not
            OpenSwing();
            return !_swingDry && Record(vid);
        }

        if (_swingDry) return false;
        if (_swingCount >= SwingTargets)
        {
            OpenSwing();
            return !_swingDry && Record(vid);
        }

        return Record(vid);
    }

    private bool Record(uint vid)
    {
        for (var i = 0; i < _swingCount; i++)
        {
            if (_swingVids[i] != vid) continue;
            _swingHits[i]++;
            return true;
        }

        _swingVids[_swingCount] = vid;
        _swingHits[_swingCount++] = 1;
        return true;
    }
}

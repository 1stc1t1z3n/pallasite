using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.Game.Skills;

namespace Pallasite.Game.World.Entities;

/// <summary>
/// The naming of the target of a shot (<c>FlyTargeting</c>, <c>AddFlyTargeting</c>): it is shown to the others and kept for the next shot or cast, so it is asked what a shot
/// is asked, and it has a pace of its own. What fails is dropped silently: nothing is kept, nothing is shown and nothing counts on any score; the shot itself asks the reach again
/// </summary>
public partial class PlayerEntity
{
    /// <summary>A target named longer ago than this when a skill is used is not taken (ms)</summary>
    private const int FlyNameLifeMs = 2000;

    /// <summary>
    /// What the budget of namings holds: two shots of the widest skill (one main target and up to 8 extra ones each, a double shot at its highest
    /// level and the arrow shower give 8 and 5 extra ones), and some room
    /// </summary>
    private const double FlyBudgetSize = 20;

    /// <summary>Namings of one honest blow: one main target and the most extra ones one shot takes</summary>
    private const double FlyNamingsPerBlow = 9;

    private double _flyNamedAt = double.NegativeInfinity, _flyBudget, _flyBudgetAt = double.NaN;

    /// <summary>The main target named for the next shot or cast, 0 when there is none (tests)</summary>
    internal uint NamedFlyTarget => _flyTarget;

    private bool FlyNameIsFresh() => Connection.Server.Clock.Elapsed.TotalMilliseconds - _flyNamedAt <= FlyNameLifeMs;

    /// <summary>
    /// True when <paramref name="target"/> may be named now: a bow with arrows in the hands of a ninja, a form that shoots, or a thrown skill he knows (the sura's, the shaman's, the warrior's sword strike, the ninja's cloud); not stunned, not dead, not in the saddle of a
    /// horse that cannot hit; the target alive on this map, outside a safe zone, allowed by the PvP rules and within the reach of the shot (with the margin of
    /// <see cref="BattleOptions.AttackAbuseMargin"/>); and a naming left in the budget. No allocation (rule 5)
    /// </summary>
    private bool MayNameFlyTarget(IEntity target, PvpManager pvp)
    {
        if (IsDisabled || Dead || RiderCannotHit || target == this || target.Dead || target is HorseEntity or GroundItem or Lands.BuildingEntity) return false;
        if (!ShootingReach(out var reach)) return false;
        if (InSafeZone(this, target)) return false;
        if (target is IPlayerEntity other && !pvp.CanAttack(this, other)) return false;
        if (DistanceTo(target) > reach + _attackAbuseMargin) return false;


        var now = Connection.Server.Clock.Elapsed.TotalMilliseconds;
        if (!TakeFlyNaming(now)) return false;
        _flyNamedAt = now;
        return true;
    }

    /// <summary>The reach of what he shoots with: a form that shoots, the range of its monster; otherwise a bow with arrows in a ninja's hands, the arrow's reach</summary>
    private bool ShootingReach(out int reach)
    {
        reach = 0;
        if (Form is not null)
        {
            if (Form is not { BattleType: EBattleType.RANGE, AttackRange: > 0 } form) return false;
            reach = form.AttackRange;
            return true;
        }

        // a skill that is thrown and not an archer's (the sura's, the shaman's, the warrior's sword strike, the ninja's cloud): the reach of the widest he knows
        if (Job != EPlayerClass.NINJA) return ThrownReach(out reach);
        var equipment = Inventory.EquipmentWindow;
        var arrows = equipment.GetItem(EquipmentSlot.ARROW);
        var bow = equipment.Weapon is { } weapon ? _itemManager.GetItem(weapon.ItemId) : null;
        var arrow = arrows is null ? null : _itemManager.GetItem(arrows.ItemId);
        if (arrows is not { Count: > 0 } || bow is null || !bow.IsType(EItemType.WEAPON) || bow.Subtype != (byte)EWeaponType.BOW ||
            arrow is null || !arrow.IsType(EItemType.WEAPON) || arrow.Subtype != (byte)EWeaponType.ARROW)
        {
            return ThrownReach(out reach);
        }

        reach = BowReach(GetBonus(EApplyType.BOW_DISTANCE));
        return true;
    }

    private bool ThrownReach(out int reach)
    {
        reach = Skills is PlayerSkills own ? own.ThrownReach() : 0;
        return reach > 0;
    }

    /// <summary>
    /// One naming from the budget, which fills with <see cref="FlyNamingsPerBlow"/> for each honest blow (<see cref="HonestBlowMs"/>, with <see cref="HitBudgetMargin"/> on top).
    /// With no budget of swings (Game:Battle:HitBudgetSwings 0) there is no pace for the namings either
    /// </summary>
    private bool TakeFlyNaming(double now)
    {
        if (_budgetSize == 0) return true;
        _flyBudget = double.IsNaN(_flyBudgetAt)
            ? FlyBudgetSize
            : Math.Min(FlyBudgetSize, _flyBudget + (now - _flyBudgetAt) * FlyNamingsPerBlow * HitBudgetMargin / HonestBlowMs());
        _flyBudgetAt = now;
        if (_flyBudget < 1) return false;
        _flyBudget -= 1;
        return true;
    }
}

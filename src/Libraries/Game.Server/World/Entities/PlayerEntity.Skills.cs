using System.Diagnostics.CodeAnalysis;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.Game.Skills;

namespace Pallasite.Game.World.Entities;

// What the damage of a skill needs from the player: the weapon and the arrows worn, the clock, who may be hurt.
public partial class PlayerEntity
{
    /// <summary>The immunities the equipment and the affects give: stun, slow and the fall (thrown to the ground: see <see cref="Entity.Push"/>)</summary>
    internal override uint ImmuneFlags =>
        (GetBonus(EApplyType.IMMUNE_STUN) != 0 ? ImmuneStun : 0) | (GetBonus(EApplyType.IMMUNE_SLOW) != 0 ? ImmuneSlow : 0) |
        (GetBonus(EApplyType.IMMUNE_FALL) != 0 ? ImmuneFall : 0);

    /// <summary>
    /// The leap of a skill that ends behind its victim (the ninja's 32 and 36 in the classic): the server puts the player there, once, and says so to
    /// the clients as it does a push, so the movement check goes on from the new place (<see cref="PushTo"/>) and the client reports nothing it
    /// was not allowed. The place is <paramref name="behind"/> units past the victim on the line from the player, or on this side of it if that is
    /// no ground; nothing is done when the line, or the place, is not ground a character may stand on (never through a wall), or the place is a
    /// cell without PvP. The skill's own range and wait bound how far and how often.
    /// </summary>
    internal bool LeapBehind(Entity victim, int behind)
    {
        ArgumentNullException.ThrowIfNull(victim);
        if (Map is not Map map || victim.Map != map || victim == this || victim.Dead || behind <= 0) return false;
        if (Trade is not null || OwnShop is not null || Visiting is not null) return false;
        double dx = victim.PositionX - PositionX, dy = victim.PositionY - PositionY;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1 || length > LeapMaxReach) return false;
        for (var side = 1; side >= -1; side -= 2)
        {
            var x = victim.PositionX + (int)Math.Round(dx / length * behind * side);
            var y = victim.PositionY + (int)Math.Round(dy / length * behind * side);
            if (!CanLeapTo(map, x, y)) continue;
            PushAndTell(x, y);
            return true;
        }

        return false;
    }

    /// <summary>The farthest victim a leap goes to (units): the skills' range is 800, so this never changes a use that was accepted, it only stops the call from being a way to travel</summary>
    internal const int LeapMaxReach = 1000;

    /// <summary>The straight line from here to the place is ground all along (sampled as the movement check does), and the place is no cell without PvP</summary>
    private bool CanLeapTo(Map map, int x, int y)
    {
        var terrain = (IMovementTerrain)map;
        double dx = x - PositionX, dy = y - PositionY;
        var distance = Math.Sqrt(dx * dx + dy * dy);
        var steps = (int)Math.Ceiling(distance / MovementValidator.PathSampleDistance);
        for (var i = 1; i <= steps; i++)
        {
            var at = Math.Min(i * MovementValidator.PathSampleDistance, distance) / distance;
            if (!terrain.IsWalkable(PositionX + (int)Math.Round(dx * at), PositionY + (int)Math.Round(dy * at))) return false;
        }

        return !terrain.Closed(PositionX, PositionY, x, y) && !map.IsAttr(new Pallasite.API.Coordinates((uint)x, (uint)y), Pallasite.API.Game.Types.EMapAttributes.NON_PVP);
    }

    /// <summary>The server's clock in ms, the one the hit pace and the skill windows are measured with</summary>
    internal double ClockMs => Connection.Server.Clock.Elapsed.TotalMilliseconds;

    /// <summary>The resistance of the victim that counts against the weapon worn: one per melee weapon type, none bare-handed or with a bow (arrows have their own)</summary>
    internal override EPoint? WeaponResistPoint => Form is null && WornWeapon() is { } weapon && weapon.IsType(EItemType.WEAPON)
        ? (EWeaponType)weapon.Subtype switch
        {
            EWeaponType.SWORD => EPoint.RESIST_SWORD,
            EWeaponType.TWO_HANDED => EPoint.RESIST_TWO_HANDED,
            EWeaponType.DAGGER => EPoint.RESIST_DAGGER,
            EWeaponType.BELL => EPoint.RESIST_BELL,
            EWeaponType.FAN => EPoint.RESIST_FAN,
            EWeaponType.CLAW => EPoint.RESIST_CLAW,
            _ => null
        }
        : null;

    /// <summary>The weapon worn, or null (bare hands)</summary>
    internal ItemData? WornWeapon()
    {
        var weapon = Inventory.EquipmentWindow.Weapon;
        return weapon is null ? null : _itemManager.GetItem(weapon.ItemId);
    }

    /// <summary>
    /// Whether this player may hurt <paramref name="victim"/> with a skill: alive, not itself, not an NPC, not in or
    /// out of a zone without PvP, and a player only in the cases PvP allows (another empire, a duel, never the party).
    /// The same checks as a normal hit, in the same order, so a refused one keeps no duel alive.
    /// </summary>
    internal bool CanHurt(IEntity victim)
    {
        if (HitsNothing || victim is PlayerEntity { Invisible: true } || victim.Dead || victim == this || victim is HorseEntity or GroundItem or Lands.BuildingEntity) return false; // nobody hits a called horse or a building, nor what lies on the ground
        if (victim is MonsterEntity { Proto.Type: Pallasite.API.Game.Types.Entities.EEntityType.NPC }) return false;
        if (InSafeZone(this, victim)) return false;
        return victim is not IPlayerEntity other || _pvp.CanAttack(this, other);
    }

    /// <summary>
    /// Whether a buff or a heal of this player may go to <paramref name="ally"/>: alive, of the same empire, on the same
    /// map, in the view of this player and within the skill's reach (its target range, the view distance when the
    /// table gives none), and not the opponent of a duel. Party or not; there are no guild wars on the server yet.
    /// </summary>
    internal bool CanSupport(PlayerEntity ally, SkillData skill)
    {
        ArgumentNullException.ThrowIfNull(ally);
        ArgumentNullException.ThrowIfNull(skill);
        if (ally.Dead || ally == this || ally.Map is null || ally.Map != Map) return false;
        if (_pvp.Teammates(this, ally) is { } sameTeam)
        {
            if (!sameTeam) return false; // in a match only the own team is helped, whatever the kingdom
        }
        else
        {
            if (ally.Empire != Empire) return false;
            if (_pvp.IsDueling(ally)) return false; // nobody from outside heals or buffs a duelist (the duel's own are enemies)
        }

        var reach = skill.TargetRange > 0 ? skill.TargetRange + 49L : VIEW_DISTANCE;
        if (DistanceTo(ally) > reach) return false;
        foreach (var other in NearbyEntities)
        {
            if (ReferenceEquals(other, ally)) return true;
        }

        return false;
    }

    /// <summary>
    /// The bow and the arrows worn when a skill needs one: a bow, and an
    /// arrow stack that is not held by a trade or a write.
    /// </summary>
    internal bool TryGetBowAndArrows([NotNullWhen(true)] out ItemData? bow, [NotNullWhen(true)] out ItemData? arrow,
        [NotNullWhen(true)] out ItemInstance? arrows)
    {
        bow = null;
        arrow = null;
        arrows = null;
        var equipment = Inventory.EquipmentWindow;
        var stack = equipment.GetItem(EquipmentSlot.ARROW);
        var weapon = WornWeapon();
        var arrowProto = stack is null ? null : _itemManager.GetItem(stack.ItemId);
        if (stack is not { Count: > 0 } || weapon is null || !weapon.IsType(EItemType.WEAPON) ||
            weapon.Subtype != (byte)EWeaponType.BOW || arrowProto is null || !arrowProto.IsType(EItemType.WEAPON) ||
            arrowProto.Subtype != (byte)EWeaponType.ARROW || IsHeld(stack))
        {
            return false;
        }

        (bow, arrow, arrows) = (weapon, arrowProto, stack);
        return true;
    }

    /// <summary>The damage of the arrow a bow skill's formula calls <c>atk</c> (the defence left to the table)</summary>
    internal int SkillArrowDamage(IEntity victim, ItemData bow, ItemData arrow) =>
        ArrowDamage(victim, bow, arrow, DistanceTo(victim), ignoreDefence: true, resisted: false);

    /// <summary>The arrows one hit of a skill is shared by (1: a hit of its own): a piercing arrow adds the victim's defence over them. Tick only</summary>
    internal int HitShares { get; set; } = 1;

    /// <summary>Critical chance the skill that is hitting now adds, in points of percent</summary>
    internal int HitCritical { get; set; }

    /// <summary>One arrow spent by a bow skill</summary>
    internal void SpendArrow(ItemInstance arrows) => UseArrow(arrows);

    /// <summary>
    /// A skill's shot (the original's Shoot with the skill's number): at the target of FlyTargeting and then the ones
    /// AddFlyTargeting added, each a hit of the skill, and an arrow of the bow for the archer's. The skill must have been
    /// used (<see cref="PlayerSkills.UseActiveSkill"/>): the cast says how many hits it still has.
    /// </summary>
    private void ShootSkill(ESkill skill, uint first, PvpManager pvp)
    {
        _ = pvp; // the zone and the duel are checked in CanHurt, the same for every hit
        try
        {
            if (Skills is not PlayerSkills skills) return;
            var main = first == 0 ? null : Look(first);
            if ((main is null && _addedFlyTargets.Count == 0) || !skills.TakeShot(skill)) return; // no target or no shot left: nothing counted
            if (main is not null) skills.HitWithSkill(skill, main, byShot: true);
            // the extra targets only for a skill whose data has a formula for them, as many as it gives
            var extra = _addedFlyTargets.Count == 0 ? 0 : Math.Min(_addedFlyTargets.Count, skills.ExtraTargetsAllowed(skill));
            for (var i = 0; i < extra; i++)
            {
                if (Look(_addedFlyTargets[i]) is { } victim) skills.HitWithSkill(skill, victim, byShot: true);
            }
        }
        finally
        {
            _addedFlyTargets.Clear();
        }
    }

    /// <summary>The target a skill's shots keep is left by the cast's last shot or the end of its window, so a plain arrow never flies at it unnamed</summary>
    private bool _flyTargetKept;

    private readonly List<uint> _addedFlyTargets = [];
    private const int MaxFlyTargets = 32;

    /// <summary>The extra targets of the next shots (AddFlyTargeting), as many as the shot can use</summary>
    internal void AddFlyTarget(uint vid)
    {
        if (_addedFlyTargets.Count < MaxFlyTargets) _addedFlyTargets.Add(vid);
    }

    internal void ClearFlyTargets()
    {
        _flyTarget = 0;
        _flyTargetKept = false;
        _addedFlyTargets.Clear();
    }
}

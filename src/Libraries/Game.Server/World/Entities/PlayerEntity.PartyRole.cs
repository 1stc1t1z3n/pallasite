using Pallasite.API.Extensions;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Core.Timekeeping;

namespace Pallasite.Game.World.Entities;

// The role a leader gave this player (CG-19, docs/design/social/party-roles.md). The bonus is worked out again every RoleLookInterval, on the tick, and
// each hit and each point reads what was kept: nothing here allocates
public partial class PlayerEntity
{
    /// <summary>How often the distance, the Leadership of the leader and the roles are looked at again</summary>
    internal static readonly TimeSpan RoleLookInterval = TimeSpan.FromSeconds(3);

    private ServerTimestamp? _lastRoleLook;

    // the role (2 to 7) that gives a bonus now, and the number it gives; 0, 0 when none does (no role, the leader away, too far)
    private byte _role;
    private int _roleValue;

    internal int RoleMaxHp => _role == PartyRoles.TankState ? _roleValue : 0;
    internal int RoleMaxSp => _role == PartyRoles.SkillMasterState ? _roleValue : 0;
    internal int RoleDefence => _role == PartyRoles.DefenderState ? _roleValue : 0;
    internal int RoleAttackSpeed => _role == PartyRoles.BerserkerState ? _roleValue : 0;

    /// <summary>The seconds more the blocker gives to the effects of the skills this player casts (0 for any other role)</summary>
    internal int RoleSkillSeconds => _role == PartyRoles.BlockerState ? _roleValue : 0;

    /// <summary>The role that gives its bonus now (0 none)</summary>
    internal byte RoleInUse => _role;

    /// <summary>
    /// Looks at the role again: who the leader is, whether he is in the game, his Leadership, and whether this player is near him (less than 5,000 units on
    /// the same map; inside a dungeon, the same dungeon at any distance). The role stays when the member is far or the leader away: only the bonus stops.
    /// <paramref name="ignoreDistance"/>: a role just given counts at once, even far away, until the next look
    /// </summary>
    internal void LookAtRole(bool ignoreDistance = false)
    {
        var (role, value) = RoleBonus(ignoreDistance);
        if (role == _role && value == _roleValue) return;

        var seen = Seen;
        (_role, _roleValue) = (role, value);
        _maxDirty = true;
        CalculateDefence();
        CalculateAttackSpeed();
        ClampHpSp();
        this.SendPoints();
        SendIfSeenChanged(seen, pointsSent: true);
    }

    private (byte Role, int Value) RoleBonus(bool ignoreDistance)
    {
        if (Party is not { } party || party.LeaderId == Player.Id) return (0, 0);
        var role = PartyRoles.RoleOf(party, Player.Id);
        if (role == 0 || LeaderOf(party) is not { LeftTheGame: false, Party: not null } leader) return (0, 0); // a leader who logged out has left his party on this entity
        if (!ignoreDistance && !NearLeader(leader)) return (0, 0);
        var leadership = (int)(leader.Skills[ESkill.LEADERSHIP]?.Level ?? ESkillLevel.UNLEARNED);
        return (role, PartyRoles.Power(role, leadership));
    }

    /// <summary>Less than 5,000 units from the leader on the same map; in a dungeon, the same dungeon at any distance. Death is not looked at</summary>
    private bool NearLeader(PlayerEntity leader)
    {
        if (Map is null || !ReferenceEquals(leader.Map, Map)) return false;
        if (CopyPlace is not null && ReferenceEquals(CopyPlace, leader.CopyPlace)) return true;
        long dx = leader.PositionX - PositionX, dy = leader.PositionY - PositionY;
        return dx * dx + dy * dy < PartyRoles.RangeSquared;
    }

    /// <summary>A role the leader gave or took away, or a party that changed: looked at now, not at the next turn</summary>
    internal void RoleChanged() => LookAtRole(ignoreDistance: true);
}

using Pallasite.API.Game.Party;
using Pallasite.Game.Skills;

namespace Pallasite.Game;

/// <summary>
/// The roles of a party (CG-19, docs/design/party-roles.md): the numbers of the party packets, the Leadership each opens at, how many a party
/// may have, and what each gives. Only the leader's Leadership counts. The power by skill level is OUR table (<see cref="SkillFormula"/>,
/// the one of the class skills): what a role gives is <c>base + factor x k</c>, with k that table's percent of the leader's level divided by 100
/// </summary>
internal static class PartyRoles
{
    /// <summary>The role numbers of the party packets: 0 no role, 1 the leader, 2 to 7 the roles a member can be given</summary>
    public const byte LeaderState = 1;

    public const byte AttackerState = 2;
    public const byte TankState = 3;
    public const byte BlockerState = 4;
    public const byte SkillMasterState = 5;
    public const byte BerserkerState = 6;
    public const byte DefenderState = 7;

    public const byte FirstRole = 2;
    public const byte LastRole = 7;

    /// <summary>The leader's Leadership at which the party can have a second attacker</summary>
    public const int SecondAttackerAt = 40;

    /// <summary>Near the leader: less than this far, on the same map (the range of sharing experience); at exactly 5,000 it does not count</summary>
    public const int RangeSquared = 5_000 * 5_000;

    /// <summary>For each role 2 to 7: the Leadership it opens at, and what it gives is <c>Base + Factor x k</c> (in whole numbers, cut down)</summary>
    private static readonly (int OpensAt, int Base, int Factor)[] Table =
    [
        (10, 10, 60), // 2 attacker: attack, added to melee, bow and magic damage
        (20, 50, 1450), // 3 blade fighter (tank): maximum life
        (25, 5, 45), // 4 blocker: seconds more on the effects of the skills the member casts
        (35, 25, 600), // 5 skill master: maximum spirit
        (20, 1, 5), // 6 berserker: attack speed
        (40, 5, 30), // 7 defender: defence
    ];

    /// <summary>A role that a member can be given</summary>
    public static bool IsRole(byte role) => role is >= FirstRole and <= LastRole;

    /// <summary>The Leadership level a role opens at</summary>
    public static int OpensAt(byte role) => IsRole(role) ? Table[role - FirstRole].OpensAt : int.MaxValue;

    /// <summary>How many members of <paramref name="role"/> a party may have with this Leadership: none until it opens; one attacker, two from <see cref="SecondAttackerAt"/>; one of each other</summary>
    public static int Places(byte role, int leadership)
    {
        if (!IsRole(role) || leadership < OpensAt(role)) return 0;
        return role == AttackerState && leadership >= SecondAttackerAt ? 2 : 1;
    }

    /// <summary>How many roles in all with this Leadership: 1 at 10, 3 at 20, 4 at 25, 5 at 35, 7 at 40</summary>
    public static int TotalPlaces(int leadership)
    {
        var total = 0;
        for (var role = FirstRole; role <= LastRole; role++) total += Places(role, leadership);
        return total;
    }

    /// <summary>
    /// What the role gives the member, for the leader's Leadership level (0 to 40; more is cut): <c>Base + Factor x k</c> cut down to a whole number. 0 for no role,
    /// and for a Leadership below the one the role opens at (a role given when it was higher: it stays, and gives what the number now is)
    /// </summary>
    public static int Power(byte role, int leadership)
    {
        if (!IsRole(role)) return 0;
        var (_, baseValue, factor) = Table[role - FirstRole];
        return (baseValue * 100 + factor * SkillFormula.ClassSkillPercent(leadership)) / 100;
    }

    /// <summary>The leader changed a role less than <see cref="PartyData.RoleChangeIntervalMs"/> ago: wait</summary>
    public static bool TooSoon(PartyData party, double nowMs)
    {
        ArgumentNullException.ThrowIfNull(party);
        return nowMs - party.RoleChangedAtMs < party.RoleChangeIntervalMs;
    }

    /// <summary>The role of a member (0 none)</summary>
    public static byte RoleOf(PartyData party, uint memberId)
    {
        var roles = party.Roles;
        for (var i = 0; i < roles.Count; i++)
        {
            if (roles[i].MemberId == memberId) return roles[i].Role;
        }

        return 0;
    }
}

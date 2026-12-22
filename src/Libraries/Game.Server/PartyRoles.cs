using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types.Skills;

namespace Pallasite.Game;

/// <summary>
/// The roles of a party and the attack bonus of the attacker (BAL-13, docs/design/game-loop-and-balance.md section 4.5).
/// Only the attacker has an effect; the other roles are not given.
/// </summary>
internal static class PartyRoles
{
    /// <summary>The role numbers of the party packets (0 no role, 1 the leader); only the attacker has an effect</summary>
    public const byte LeaderState = 1;

    public const byte AttackerState = 2;

    /// <summary>The roles a member can be given are 2 to 7; the others (tank to defender) are known but do nothing yet</summary>
    public const byte LastRole = 7;

    /// <summary>Attacker and leader closer than this, on the same map (the range of sharing experience); at exactly 5,000 it does not count</summary>
    public const int RangeSquared = 5_000 * 5_000;

    // by the level of the leader's leadership: 0-4, 5..19, M1..M10 (20..29), G1..G10 (30..39), P (40)
    private static readonly byte[] Bonus =
    [
        0, 0, 0, 0, 0,
        15, 17, 18, 19, 20, 20, 21, 22, 24, 25, 25, 27, 28, 28, 30,
        35, 35, 37, 38, 38, 40, 41, 43, 44, 46,
        50, 52, 53, 55, 56, 59, 60, 62, 65, 67,
        72
    ];

    /// <summary>The flat damage the attacker adds to each physical hit, for the leader's leadership level</summary>
    public static int AttackBonus(ESkillLevel leadership) => (int)leadership < Bonus.Length ? Bonus[(int)leadership] : Bonus[^1];

    /// <summary>The leader changed a role less than <see cref="PartyData.RoleChangeIntervalMs"/> ago: wait</summary>
    public static bool TooSoon(PartyData party, double nowMs)
    {
        ArgumentNullException.ThrowIfNull(party);
        return nowMs - party.RoleChangedAtMs < party.RoleChangeIntervalMs;
    }

    /// <summary>Two attackers in a party, three when the leader's leadership is at P</summary>
    public static int MaxAttackers(ESkillLevel leadership) => leadership >= ESkillLevel.PERFECT_MASTER_P ? 3 : 2;
}

namespace Pallasite.API.Game.Party;

public sealed record PartyMember(uint Id, string Name);

/// <summary>A member and the role (2 to 7) the leader gave him</summary>
public readonly record struct PartyRoleHolder(uint MemberId, byte Role);

public class PartyData
{
    public const int MaxMembers = 8;

    private static long _nextId;

    /// <summary>Tells this party from every other, also after members change: the damage of a fight is noted with it (docs/design/combat/damage-split.md)</summary>
    public long Id { get; } = Interlocked.Increment(ref _nextId);

    public uint LeaderId { get; init; }

    /// <summary>How a kill's experience is shared, chosen by the leader: 0 by level (the default), 1 equal parts</summary>
    public byte DistributeMode { get; set; }

    /// <summary>When the party was formed: after the time of <c>Game:Rates:PartyTimeBonusMinutes</c> together it earns a little more experience (docs/design/social/party-experience.md)</summary>
    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// The roles the leader gave (one at most for a member, none for the leader): who holds which of the numbers 2 to 7 of the party packets.
    /// Only <see cref="IPartyManager"/> replaces this list, under its lock, and it is never changed in place.
    /// </summary>
    public IReadOnlyList<PartyRoleHolder> Roles { get; set; } = [];

    /// <summary>The members who hold the attacker role (2); a copy each time: the server reads <see cref="Roles"/></summary>
    public IReadOnlyList<uint> Attackers => [.. Roles.Where(x => x.Role == 2).Select(x => x.MemberId)];

    /// <summary>The least time between two role changes of the leader (each writes to the whole party), in milliseconds</summary>
    internal int RoleChangeIntervalMs { get; set; } = 1000;

    /// <summary>When the leader last changed a role, on the server clock in milliseconds (a very old value: never)</summary>
    internal double RoleChangedAtMs { get; set; } = double.NegativeInfinity;

    /// <summary>
    /// Members, online or not. Only <see cref="IPartyManager"/> replaces this list, under its lock, and it is never
    /// changed in place: a reader on any thread always iterates a consistent snapshot.
    /// </summary>
    public IReadOnlyList<PartyMember> Members { get; set; } = [];

    /// <summary>
    /// Whose turn it is to get the next item that falls to a member of this party (a position in <see cref="Members"/>): one pointer for the
    /// party, kept from one monster to the next. Written on the tick only.
    /// </summary>
    public int ItemTurn { get; set; }
}

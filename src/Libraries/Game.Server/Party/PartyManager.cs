using Pallasite.API.Game.Party;

namespace Pallasite.Game;

/// <summary>
/// Party state. Packet handlers still run on the connection threads (ADR-001 step 1 is not done yet), so every
/// change goes through one lock and <see cref="PartyData.Members"/> is replaced, never changed in place.
/// </summary>
// ponytail: parties live in this process only; members on another core (channel or map server) are not seen.
// Multi-core parties need the state shared via the cache/DB, like the original's P2P party packets.
public class PartyManager : IPartyManager
{
    public static readonly TimeSpan InviteTimeout = TimeSpan.FromSeconds(10);

    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly Dictionary<uint, PartyData> _memberIndex = new();

    // The timestamp decides: an answer after 10 s is ignored even if the invite's timer (ExpireInvite) has not run
    // yet. Entries are dropped by that timer, on answer, on re-invite after expiry, or when either player logs out.
    // Id names one invite, so a timer only ever handles its own (not a newer invite of the same pair).
    private readonly Dictionary<(uint Invitee, uint Leader), (long Since, long Id)> _pendingInvites = new();
    private long _nextInvite;

    public PartyManager(TimeProvider time)
    {
        _time = time;
    }

    public PartyData? GetPartyByMemberId(uint playerId)
    {
        lock (_lock) return _memberIndex.GetValueOrDefault(playerId);
    }

    public PartyData? Join(uint leaderId, string leaderName, uint guestId, string guestName, out bool created)
    {
        lock (_lock)
        {
            created = false;
            if (_memberIndex.ContainsKey(guestId)) return null;

            if (!_memberIndex.TryGetValue(leaderId, out var party))
            {
                party = new PartyData { LeaderId = leaderId, CreatedAt = _time.GetUtcNow(), Members = [new PartyMember(leaderId, leaderName)] };
                _memberIndex[leaderId] = party;
                created = true;
            }
            else if (party.LeaderId != leaderId || party.Members.Count >= PartyData.MaxMembers)
            {
                return null;
            }

            party.Members = [.. party.Members, new PartyMember(guestId, guestName)];
            _memberIndex[guestId] = party;
            return party;
        }
    }

    public (IReadOnlyList<PartyMember> Before, bool Disbanded) RemoveMember(PartyData party, uint playerId)
    {
        ArgumentNullException.ThrowIfNull(party);
        lock (_lock)
        {
            if (!_memberIndex.TryGetValue(playerId, out var current) || current != party) return ([], false);

            var before = party.Members;
            if (party.LeaderId == playerId || before.Count <= 2)
            {
                foreach (var member in before) _memberIndex.Remove(member.Id);
                party.Members = [];
                return (before, true);
            }

            _memberIndex.Remove(playerId);
            party.Members = [.. before.Where(m => m.Id != playerId)];
            party.Roles = [.. party.Roles.Where(x => x.MemberId != playerId)]; // the role goes with the member, and its place is free
            return (before, false);
        }
    }

    public PartyRoleResult SetRole(PartyData party, uint memberId, byte role, bool give, int leadership, out byte changed)
    {
        ArgumentNullException.ThrowIfNull(party);
        changed = 0;
        lock (_lock)
        {
            if (memberId == party.LeaderId || !party.Members.Any(m => m.Id == memberId)) return PartyRoleResult.NotAMember;
            var has = PartyRoles.RoleOf(party, memberId);
            if (!give)
            {
                // the role he really has, not the one the packet names: the client could name another and free a place that is not his
                if (has == 0) return PartyRoleResult.Same;
                party.Roles = [.. party.Roles.Where(x => x.MemberId != memberId)];
                changed = has;
                return PartyRoleResult.Changed;
            }

            if (!PartyRoles.IsRole(role)) return PartyRoleResult.NotAMember;
            if (has != 0) return has == role ? PartyRoleResult.Same : PartyRoleResult.HasRole;
            if (leadership < PartyRoles.OpensAt(role)) return PartyRoleResult.Locked;
            if (party.Roles.Count(x => x.Role == role) >= PartyRoles.Places(role, leadership)) return PartyRoleResult.Full;
            if (party.Roles.Count >= PartyRoles.TotalPlaces(leadership)) return PartyRoleResult.TotalFull;
            party.Roles = [.. party.Roles, new PartyRoleHolder(memberId, role)];
            changed = role;
            return PartyRoleResult.Changed;
        }
    }

    public bool TryAddPendingInvite(uint inviteeId, uint leaderId, out long invite)
    {
        lock (_lock)
        {
            invite = 0;
            if (_pendingInvites.TryGetValue((inviteeId, leaderId), out var pending) && !Expired(pending.Since))
                return false;
            invite = ++_nextInvite;
            _pendingInvites[(inviteeId, leaderId)] = (_time.GetTimestamp(), invite);
            return true;
        }
    }

    public TimeSpan? ExpireInvite(uint inviteeId, uint leaderId, long invite)
    {
        lock (_lock)
        {
            if (!_pendingInvites.TryGetValue((inviteeId, leaderId), out var pending) || pending.Id != invite)
                return null;
            var left = InviteTimeout - _time.GetElapsedTime(pending.Since);
            if (left > TimeSpan.Zero) return left;
            _pendingInvites.Remove((inviteeId, leaderId));
            return TimeSpan.Zero;
        }
    }

    public bool TakePendingInvite(uint inviteeId, uint leaderId)
    {
        lock (_lock)
            return _pendingInvites.Remove((inviteeId, leaderId), out var pending) && !Expired(pending.Since);
    }

    public void ClearPendingInvites(uint playerId)
    {
        lock (_lock)
        {
            // Dictionary.Remove does not invalidate the enumerator (.NET Core 3.0+)
            foreach (var key in _pendingInvites.Keys)
            {
                if (key.Invitee == playerId || key.Leader == playerId) _pendingInvites.Remove(key);
            }
        }
    }

    private bool Expired(long since) => _time.GetElapsedTime(since) >= InviteTimeout;
}

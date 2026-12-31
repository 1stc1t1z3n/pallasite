using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Party;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game;

internal enum PartyJoinError
{
    None,
    DifferentEmpire,
    LevelGap,
    AlreadyInParty,
    PartyFull,

    /// <summary>The one who is asked leads no party, but is a member of another</summary>
    NotLeader
}

/// <summary>Party rules and notifications of the original, shared by the party handlers and the world.</summary>
internal static class PartyRules
{
    public const int MaxLevelGap = 30;

    // PartyUpdate.PercentHp the original sends for a member who is offline
    private const byte OfflineHp = 255;

    /// <summary>
    /// The one place a <see cref="PartyUpdate"/> is built: it always carries the member's role (1 the leader, 2 to 7 the roles,
    /// 0 none), so no join, login or map change takes an icon away. The roles are kept while a member is offline.
    /// </summary>
    public static PartyUpdate Update(PartyData party, uint pid, byte percentHp)
    {
        ArgumentNullException.ThrowIfNull(party);
        return new PartyUpdate { Pid = pid, State = RoleOf(party, pid), PercentHp = percentHp };
    }

    /// <summary>The role number the client shows for a member</summary>
    public static byte RoleOf(PartyData party, uint pid) =>
        pid == party.LeaderId ? PartyRoles.LeaderState : PartyRoles.RoleOf(party, pid);

    /// <summary>Checked when the leader invites and again when the guest accepts.</summary>
    public static PartyJoinError CheckJoin(IPlayerEntity leader, IPlayerEntity guest, IPartyManager parties)
    {
        ArgumentNullException.ThrowIfNull(leader);
        ArgumentNullException.ThrowIfNull(guest);
        return CheckJoin(leader.Player.Empire, leader.Player.Level, guest.Player.Empire, guest.Player.Level,
            parties.GetPartyByMemberId(guest.Player.Id) is not null, parties.GetPartyByMemberId(leader.Player.Id)?.Members.Count ?? 0);
    }

    /// <summary>The same rules on plain facts, so that the party finder asks them without a player (docs/design/social/party-finder.md)</summary>
    public static PartyJoinError CheckJoin(EEmpire leaderEmpire, byte leaderLevel, EEmpire guestEmpire, byte guestLevel, bool guestInParty, int leaderMembers)
    {
        if (leaderEmpire != guestEmpire) return PartyJoinError.DifferentEmpire;
        // ponytail: there are no dungeons yet; once they exist, block inviting and accepting while the leader is in one
        if (Math.Abs(leaderLevel - guestLevel) > MaxLevelGap) return PartyJoinError.LevelGap;
        if (guestInParty) return PartyJoinError.AlreadyInParty;
        if (leaderMembers >= PartyData.MaxMembers) return PartyJoinError.PartyFull;
        return PartyJoinError.None;
    }

    /// <summary>
    /// The one way into a party, for an accepted invitation and for an accepted ask of the party finder: the checks again, the join, the
    /// texts, and the packets of the party as they always were. <see cref="PartyJoinError.None"/>: the guest is in.
    /// </summary>
    public static PartyJoinError Admit(IPlayerEntity leader, IPlayerEntity invitee, IPartyManager parties, IWorld world)
    {
        ArgumentNullException.ThrowIfNull(leader);
        ArgumentNullException.ThrowIfNull(invitee);
        var leaderParty = parties.GetPartyByMemberId(leader.Player.Id);
        if (leaderParty is not null && leaderParty.LeaderId != leader.Player.Id)
        {
            leader.SendText(Texts.Party.LeaderInvitesOnly);
            return PartyJoinError.NotLeader;
        }

        PartyData? party = null;
        var created = false;
        var error = CheckJoin(leader, invitee, parties);
        if (error == PartyJoinError.None)
        {
            // Join re-checks "already in a party" and "full" under the lock, in case another answer got there first
            party = parties.Join(leader.Player.Id, leader.Player.Name, invitee.Player.Id, invitee.Player.Name, out created);
            if (party is null) error = PartyJoinError.AlreadyInParty;
        }

        switch (error)
        {
            case PartyJoinError.None:
                break;
            case PartyJoinError.LevelGap:
                invitee.SendText(Texts.Party.LevelGap);
                return error;
            case PartyJoinError.PartyFull:
                leader.SendText(Texts.Party.Full);
                invitee.SendText(Texts.Party.FullCannotJoin);
                return error;
            default:
                invitee.SendText(Texts.Party.CannotAccept);
                return error;
        }

        if (created)
        {
            // his own line only: linking the guest, below, shows each of the two to the other
            leader.SetParty(party);
            leader.Connection.Send(new PartyAdd { Pid = leader.Player.Id, Name = leader.Player.Name });
        }
        else
        {
            leader.SendText(Texts.Party.Joined, invitee.Player.Name);
            invitee.SendText(Texts.Party.YouJoined, leader.Player.Name);
        }

        Link(party!, invitee, world);
        if (created) leader.Connection.Send(new PartyParameterOut { DistributeMode = party!.DistributeMode });
        if (created) (leader as PlayerEntity)?.RaiseQuestEvent(new(QuestEventKind.PartyJoin));
        (invitee as PlayerEntity)?.RaiseQuestEvent(new(QuestEventKind.PartyJoin));
        return PartyJoinError.None;
    }

    /// <summary>On the same map, and in the same copy of it (a copy is a map of its own). A player that was just spawned has no <c>Map</c> yet: the map he was spawned on counts</summary>
    private static bool Together(IPlayerEntity a, IPlayerEntity b) =>
        ReferenceEquals(a is PlayerEntity { SpawnedOn: { } sa } ? sa : a.Map, b is PlayerEntity { SpawnedOn: { } sb } ? sb : b.Map);

    /// <summary>Shows an online player the whole party and shows them to every online member (join and login).</summary>
    public static void Link(PartyData party, IPlayerEntity player, IWorld world)
    {
        player.SetParty(party);
        var me = player.Player;
        foreach (var member in party.Members)
        {
            player.Connection.Send(new PartyAdd { Pid = member.Id, Name = member.Name });
            if (member.Id == me.Id) continue;

            var other = world.GetPlayerByPid(member.Id);
            if (other is null)
            {
                player.Connection.Send(Update(party, member.Id, OfflineHp));
                continue;
            }

            // a member on another map or in another copy has no figure here: no number, and the client writes "far" instead of showing a place
            var near = Together(player, other);
            player.Connection.Send(new PartyLink { Pid = member.Id, Vid = near ? other.Vid : 0 });
            player.Connection.Send(Update(party, member.Id, other.HealthPercentage));
            (other as PlayerEntity)?.InvalidateMates(); // the one that joined or came back is a new entity for him
            (other as PlayerEntity)?.LookAtRole(); // a leader who came back gives his roles their bonus again
            other.Connection.Send(new PartyAdd { Pid = me.Id, Name = me.Name });
            other.Connection.Send(new PartyLink { Pid = me.Id, Vid = near ? player.Vid : 0 });
            other.Connection.Send(Update(party, me.Id, player.HealthPercentage));
        }

        player.Connection.Send(new PartyParameterOut { DistributeMode = party.DistributeMode });
    }

    /// <summary>Re-shows the party to a player who logs in while still a member.</summary>
    public static void OnLogin(IPlayerEntity player, IPartyManager parties, IWorld world)
    {
        var party = parties.GetPartyByMemberId(player.Player.Id);
        if (party is not null) Link(party, player, world);
    }

    /// <summary>On logout the player stays in the party as offline; the others see them unlinked.</summary>
    public static void OnLogout(IPlayerEntity player, IPartyManager parties, IWorld world)
    {
        parties.ClearPendingInvites(player.Player.Id);
        var party = parties.GetPartyByMemberId(player.Player.Id);
        if (party is null) return;

        player.SetParty(null);
        foreach (var member in party.Members)
        {
            if (member.Id == player.Player.Id) continue;
            var other = world.GetPlayerByPid(member.Id);
            (other as PlayerEntity)?.InvalidateMates(); // the one that left is not held
            (other as PlayerEntity)?.LookAtRole(); // a leader who logged out takes every bonus at once; the roles stay
            if (other is null) continue;
            other.Connection.Send(new PartyUnlink { Pid = player.Player.Id, Vid = player.Vid });
            other.Connection.Send(Update(party, player.Player.Id, OfflineHp)); // and his life as the original sends it for who is not there
        }
    }

    /// <summary>Tells the members who were in the party (<paramref name="before"/>) that someone left or it ended.</summary>
    public static void NotifyRemoval(IReadOnlyList<PartyMember> before, bool disbanded, uint removedId, IWorld world)
    {
        foreach (var member in before)
        {
            var player = world.GetPlayerByPid(member.Id);
            if (player is null) continue;
            (player as PlayerEntity)?.InvalidateMates();
            (player as PlayerEntity)?.ForgetAsked(removedId); // a call's wait after a "no" does not outlive the membership

            if (disbanded)
            {
                // The client leaves the party when it gets PartyRemove with its own PID
                player.Connection.Send(new PartyRemove { Pid = member.Id });
                player.SendText(Texts.Party.Disbanded);
                player.SetParty(null);
                continue;
            }

            player.Connection.Send(new PartyRemove { Pid = removedId });
            if (member.Id == removedId) player.SetParty(null);
        }
    }
}

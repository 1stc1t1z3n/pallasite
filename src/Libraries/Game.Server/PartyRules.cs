using Pallasite.API.Game.Party;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Party;

namespace Pallasite.Game;

internal enum PartyJoinError
{
    None,
    DifferentEmpire,
    LevelGap,
    AlreadyInParty,
    PartyFull
}

/// <summary>Party rules and notifications of the original, shared by the party handlers and the world.</summary>
internal static class PartyRules
{
    public const int MaxLevelGap = 30;

    // PartyUpdate.PercentHp the original sends for a member who is offline
    private const byte OfflineHp = 255;

    /// <summary>
    /// The one place a <see cref="PartyUpdate"/> is built: it always carries the member's role (1 the leader, 2 attacker,
    /// 0 none), so no join, login or map change takes an icon away. The roles are kept while a member is offline.
    /// </summary>
    public static PartyUpdate Update(PartyData party, uint pid, byte percentHp)
    {
        ArgumentNullException.ThrowIfNull(party);
        return new PartyUpdate { Pid = pid, State = RoleOf(party, pid), PercentHp = percentHp };
    }

    /// <summary>The role number the client shows for a member</summary>
    public static byte RoleOf(PartyData party, uint pid) =>
        pid == party.LeaderId ? PartyRoles.LeaderState : party.Attackers.Contains(pid) ? PartyRoles.AttackerState : (byte)0;

    /// <summary>Checked when the leader invites and again when the guest accepts.</summary>
    public static PartyJoinError CheckJoin(IPlayerEntity leader, IPlayerEntity guest, IPartyManager parties)
    {
        if (leader.Player.Empire != guest.Player.Empire) return PartyJoinError.DifferentEmpire;
        // ponytail: there are no dungeons yet; once they exist, block inviting and accepting while the leader is in one
        if (Math.Abs(leader.Player.Level - guest.Player.Level) > MaxLevelGap) return PartyJoinError.LevelGap;
        if (parties.GetPartyByMemberId(guest.Player.Id) is not null) return PartyJoinError.AlreadyInParty;
        if (parties.GetPartyByMemberId(leader.Player.Id)?.Members.Count >= PartyData.MaxMembers)
            return PartyJoinError.PartyFull;
        return PartyJoinError.None;
    }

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

            player.Connection.Send(new PartyLink { Pid = member.Id, Vid = other.Vid });
            player.Connection.Send(Update(party, member.Id, other.HealthPercentage));
            other.Connection.Send(new PartyAdd { Pid = me.Id, Name = me.Name });
            other.Connection.Send(new PartyLink { Pid = me.Id, Vid = player.Vid });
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
            world.GetPlayerByPid(member.Id)?.Connection
                .Send(new PartyUnlink { Pid = player.Player.Id, Vid = player.Vid });
        }
    }

    /// <summary>Tells the members who were in the party (<paramref name="before"/>) that someone left or it ended.</summary>
    public static void NotifyRemoval(IReadOnlyList<PartyMember> before, bool disbanded, uint removedId, IWorld world)
    {
        foreach (var member in before)
        {
            var player = world.GetPlayerByPid(member.Id);
            if (player is null) continue;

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

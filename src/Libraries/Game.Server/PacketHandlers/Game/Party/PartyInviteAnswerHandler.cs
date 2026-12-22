using Pallasite.API;
using Pallasite.API.Game.Party;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;
using Pallasite.API.Packets.Party;

namespace Pallasite.Game.PacketHandlers.Game.Party;

public class PartyInviteAnswerHandler : IGamePacketHandler<PartyInviteAnswer>
{
    private readonly IPartyManager _partyManager;

    public PartyInviteAnswerHandler(IPartyManager partyManager)
    {
        _partyManager = partyManager;
    }

    public Task ExecuteAsync(GamePacketContext<PartyInviteAnswer> ctx, CancellationToken token = default)
    {
        var invitee = ctx.Connection.Player;
        if (invitee is null) return Task.CompletedTask;

        // The client answers with the leader's VID (it got it in PartyInvite); pending invites are kept by PID
        var world = invitee.Map!.World;
        var leader = world.GetPlayerById(ctx.Packet.LeaderVid);
        if (leader is null)
        {
            invitee.SendText(Texts.Party.InviterGone);
            return Task.CompletedTask;
        }

        // Not invited, or the invite is older than 10 s
        if (!_partyManager.TakePendingInvite(invitee.Player.Id, leader.Player.Id)) return Task.CompletedTask;

        if (ctx.Packet.Accept == 0)
        {
            leader.SendText(Texts.Party.Declined, invitee.Player.Name);
            return Task.CompletedTask;
        }

        var leaderParty = _partyManager.GetPartyByMemberId(leader.Player.Id);
        if (leaderParty is not null && leaderParty.LeaderId != leader.Player.Id)
        {
            leader.SendText(Texts.Party.LeaderInvitesOnly);
            return Task.CompletedTask;
        }

        PartyData? party = null;
        var created = false;
        var error = PartyRules.CheckJoin(leader, invitee, _partyManager);
        if (error == PartyJoinError.None)
        {
            // Join re-checks "already in a party" and "full" under the lock, in case another answer got there first
            party = _partyManager.Join(leader.Player.Id, leader.Player.Name, invitee.Player.Id, invitee.Player.Name,
                out created);
            if (party is null) error = PartyJoinError.AlreadyInParty;
        }

        switch (error)
        {
            case PartyJoinError.None:
                break;
            case PartyJoinError.LevelGap:
                invitee.SendText(Texts.Party.LevelGap);
                return Task.CompletedTask;
            case PartyJoinError.PartyFull:
                leader.SendText(Texts.Party.Full);
                invitee.SendText(Texts.Party.FullCannotJoin);
                return Task.CompletedTask;
            default:
                invitee.SendText(Texts.Party.CannotAccept);
                return Task.CompletedTask;
        }

        if (created)
        {
            PartyRules.Link(party!, leader, world);
        }
        else
        {
            leader.SendText(Texts.Party.Joined, invitee.Player.Name);
            invitee.SendText(Texts.Party.YouJoined, leader.Player.Name);
        }

        PartyRules.Link(party!, invitee, world);
        return Task.CompletedTask;
    }
}

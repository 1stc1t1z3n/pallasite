using Pallasite.Game.World.Entities;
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
        if (leader is null or PlayerEntity { Invisible: true }) // his invitation from before he began to watch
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

        PartyRules.Admit(leader, invitee, _partyManager, world);
        return Task.CompletedTask;
    }
}

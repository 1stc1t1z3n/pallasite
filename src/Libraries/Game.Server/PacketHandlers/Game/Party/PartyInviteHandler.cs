using Pallasite.Game.World.Entities;
using Pallasite.API;
using Pallasite.API.Game.Party;
using Pallasite.API.PluginTypes;
using Pallasite.Core.Event;
using Pallasite.Game.Extensions;
using Pallasite.API.Packets.Party;

namespace Pallasite.Game.PacketHandlers.Game.Party;

public class PartyInviteHandler : IGamePacketHandler<PartyInviteRequest>
{
    private readonly IPartyManager _partyManager;
    private readonly EventSystem _events;

    public PartyInviteHandler(IPartyManager partyManager, EventSystem events)
    {
        _partyManager = partyManager;
        _events = events;
    }

    public Task ExecuteAsync(GamePacketContext<PartyInviteRequest> ctx, CancellationToken token = default)
    {
        var inviter = ctx.Connection.Player;
        if (inviter is null || (inviter as PlayerEntity)?.RefuseWatching() == true) return Task.CompletedTask;

        var world = inviter.Map!.World;
        var target = world.GetPlayerById(ctx.Packet.Vid) is { } found && !found.IsHiddenFrom(inviter) ? found : null;
        if (target is null)
        {
            inviter.SendText(Texts.Party.NotFound);
            return Task.CompletedTask;
        }

        if (target.Player.Id == inviter.Player.Id) return Task.CompletedTask;

        var inviterParty = _partyManager.GetPartyByMemberId(inviter.Player.Id);
        if (inviterParty is not null && inviterParty.LeaderId != inviter.Player.Id)
        {
            inviter.SendText(Texts.Party.LeaderInvitesOnly);
            return Task.CompletedTask;
        }

        if (target is World.Entities.PlayerEntity asked && inviter is World.Entities.PlayerEntity asking && asked.RefusesFrom(asking, Friends.BlockMode.PartyInvite))
        {
            inviter.SendText(Texts.Party.BlocksInvites, target.Player.Name);
            return Task.CompletedTask;
        }

        var error = PartyRules.CheckJoin(inviter, target, _partyManager);
        if (error != PartyJoinError.None)
        {
            inviter.SendText(error switch
            {
                PartyJoinError.DifferentEmpire => Texts.Party.DifferentEmpire,
                PartyJoinError.LevelGap => Texts.Party.LevelGap,
                PartyJoinError.AlreadyInParty => Texts.Party.AlreadyInParty,
                _ => Texts.Party.Full
            }, target.Player.Name);
            return Task.CompletedTask;
        }

        // An invite that is still pending is not sent again (no spam)
        uint inviteeId = target.Player.Id, leaderId = inviter.Player.Id;
        if (!_partyManager.TryAddPendingInvite(inviteeId, leaderId, out var invite)) return Task.CompletedTask;

        // Like the original's invite timer: after 10 s without an answer the leader is told it was declined.
        // Runs in the tick and handles only this invite: answered or replaced, the timer ends (no pile-up of timers).
        var name = target.Player.Name;
        _events.EnqueueEvent(() =>
        {
            var left = _partyManager.ExpireInvite(inviteeId, leaderId, invite);
            if (left == TimeSpan.Zero) world.GetPlayerByPid(leaderId)?.SendText(Texts.Party.NoAnswer, name);
            return left ?? TimeSpan.Zero;
        }, PartyManager.InviteTimeout);

        target.Connection.Send(new PartyInvite { LeaderVid = inviter.Vid });
        return Task.CompletedTask;
    }
}

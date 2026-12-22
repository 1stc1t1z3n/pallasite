using Pallasite.API;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets.Party;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game.Party;

/// <summary>The leader gives or takes a role of a member (CG 75). Only the attacker has an effect (BAL-13); everything else is ignored</summary>
public class PartySetStateHandler : IGamePacketHandler<PartySetState>
{
    private readonly IPartyManager _partyManager;

    public PartySetStateHandler(IPartyManager partyManager)
    {
        _partyManager = partyManager;
    }

    public Task ExecuteAsync(GamePacketContext<PartySetState> ctx, CancellationToken token = default)
    {
        var leader = ctx.Connection.Player;
        var packet = ctx.Packet;
        // the client only asks for roles 2 to 7 (0 is no role, 1 the leader), with the flag 1 (give) or 0 (take)
        if (leader is null || packet.State is < PartyRoles.AttackerState or > PartyRoles.LastRole || packet.Flag > 1) return Task.CompletedTask;
        if (packet.State != PartyRoles.AttackerState)
        {
            if (packet.Flag == 1) leader.SendText(Texts.PartyRole.NotAvailable); // no icon that does nothing
            return Task.CompletedTask;
        }

        // only the leader of a party gives roles, to a member of it who is here (the id comes from the client: looked up, not trusted)
        var party = _partyManager.GetPartyByMemberId(leader.Player.Id);
        if (party is null || party.LeaderId != leader.Player.Id) return Task.CompletedTask;
        var member = leader.Map?.World.GetPlayerByPid(packet.Vid); // the client sends the member's character id (the one of PartyAdd), not the vid
        if (member is null || member.Player.Id == leader.Player.Id) return Task.CompletedTask;

        // each change writes to the whole party: at most one a second for a leader
        var now = leader.Connection.Server.Clock.Elapsed.TotalMilliseconds;
        if (PartyRoles.TooSoon(party, now))
        {
            leader.SendText(Texts.PartyRole.TooFast);
            return Task.CompletedTask;
        }

        var give = packet.Flag == 1;
        var level = leader.Skills[ESkill.LEADERSHIP]?.Level ?? ESkillLevel.UNLEARNED;
        switch (_partyManager.SetAttacker(party, member.Player.Id, give, PartyRoles.MaxAttackers(level)))
        {
            case PartyRoleResult.Full:
                leader.SendText(Texts.PartyRole.AttackersFull, PartyRoles.MaxAttackers(level));
                break;
            case PartyRoleResult.Changed:
                party.RoleChangedAtMs = now;
                foreach (var m in party.Members)
                {
                    var online = leader.Map!.World.GetPlayerByPid(m.Id);
                    if (online is null) continue;
                    online.Connection.Send(PartyRules.Update(party, member.Player.Id, member.HealthPercentage));
                    online.SendText(give ? Texts.PartyRole.AttackerGiven : Texts.PartyRole.AttackerTaken, member.Name);
                }

                break;
        }

        return Task.CompletedTask;
    }
}

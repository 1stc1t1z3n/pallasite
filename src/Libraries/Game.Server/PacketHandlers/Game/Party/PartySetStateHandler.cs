using Pallasite.API;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets.Party;
using Pallasite.API.Game.World;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game.Party;

/// <summary>
/// The leader gives or takes a role of a member (CG 75, CG-19, docs/design/social/party-roles.md). The client asks for the roles 2 to 7, flag 1 to give
/// and 0 to take away. Everything is checked here: who asks, who the member is, what the leader's Leadership opens and how many places there are
/// (<see cref="IPartyManager.SetRole"/>). Taking away frees the role the member really has, whichever one the packet names
/// </summary>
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
        if (leader is null || !PartyRoles.IsRole(packet.State) || packet.Flag > 1) return Task.CompletedTask;

        var party = _partyManager.GetPartyByMemberId(leader.Player.Id);
        if (party is null) return Task.CompletedTask;
        if (party.LeaderId != leader.Player.Id)
        {
            leader.SendText(Texts.PartyRole.LeaderOnly);
            return Task.CompletedTask;
        }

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
        var level = (int)(leader.Skills[ESkill.LEADERSHIP]?.Level ?? ESkillLevel.UNLEARNED);
        var role = packet.State;
        switch (_partyManager.SetRole(party, member.Player.Id, role, give, level, out var changed))
        {
            case PartyRoleResult.Full:
                leader.SendText(Texts.PartyRole.Full, PartyRoles.Places(role, level), Name(leader, role));
                break;
            case PartyRoleResult.Locked:
                leader.SendText(Texts.PartyRole.Locked, PartyRoles.OpensAt(role), Name(leader, role));
                break;
            case PartyRoleResult.HasRole:
                leader.SendText(Texts.PartyRole.HasRole, member.Name, Name(leader, PartyRoles.RoleOf(party, member.Player.Id)));
                break;
            case PartyRoleResult.TotalFull:
                leader.SendText(Texts.PartyRole.TotalFull, PartyRoles.TotalPlaces(level));
                break;
            case PartyRoleResult.Changed:
                party.RoleChangedAtMs = now;
                (member as PlayerEntity)?.RoleChanged(); // at once, even far away, until the next look
                foreach (var m in party.Members)
                {
                    var online = leader.Map!.World.GetPlayerByPid(m.Id);
                    if (online is null) continue;
                    online.Connection.Send(PartyRules.Update(party, member.Player.Id, member.HealthPercentage));
                    online.SendText(give ? Texts.PartyRole.Given : Texts.PartyRole.Taken, member.Name, Name(online, changed));
                }

                break;
        }

        return Task.CompletedTask;
    }

    private static string Name(IPlayerEntity to, byte role) => Texts.PartyRole.NameOf(role).Format(to.Language);
}

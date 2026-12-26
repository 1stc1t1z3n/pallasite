using Pallasite.API.PluginTypes;
using Pallasite.API;
using Pallasite.API.Packets.Party;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game.Party;

/// <summary>
/// The skills of the party window (CG 76): 1 heals the party and does nothing here, 2 calls a member to the leader's side. The call has guards of its own
/// and a question to the member (<see cref="PlayerEntity.CallMember"/>); the client only names who
/// </summary>
public class PartyUseSkillHandler : IGamePacketHandler<PartyUseSkill>
{
    public const byte HealSkill = 1;
    public const byte CallSkill = 2;

    public Task ExecuteAsync(GamePacketContext<PartyUseSkill> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player is not PlayerEntity leader || ctx.Packet.SkillIndex != CallSkill) return Task.CompletedTask;
        if (leader.Map?.GetEntity(ctx.Packet.TargetVid) is PlayerEntity member) leader.CallMember(member);
        return Task.CompletedTask;
    }
}

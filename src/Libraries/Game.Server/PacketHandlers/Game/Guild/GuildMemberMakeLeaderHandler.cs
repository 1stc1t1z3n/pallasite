using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Packets.Guild;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game.Guild;

public class GuildMemberMakeLeaderHandler : IGamePacketHandler<GuildMemberMakeLeaderPacket>
{
    private readonly IGuildManager _guildManager;
    private readonly IGuildSync _sync;

    public GuildMemberMakeLeaderHandler(IGuildManager guildManager, IGuildSync sync)
    {
        _guildManager = guildManager;
        _sync = sync;
    }

    public async Task ExecuteAsync(GamePacketContext<GuildMemberMakeLeaderPacket> ctx,
        CancellationToken token = default)
    {
        var map = ctx.Connection.Player!.Map; // he may be gone when the write ends; the members are still told
        var guildId = ctx.Connection.Player.Player.GuildId;
        if (guildId is null)
        {
            ctx.Connection.Player.SendText(Texts.Guild.NotInGuild);
            return;
        }

        if (!await ctx.Connection.Player!.IsStillMemberAsync(_guildManager, token)) return;

        var guild = await _guildManager.GetGuildByIdAsync(guildId.Value, token);
        if (guild?.OwnerId != ctx.Connection.Player.Player.Id)
        {
            ctx.Connection.Player.SendText(Texts.Guild.NoLeaderPermission);
            return;
        }

        var targetPlayerId = ctx.Packet.PlayerId;
        if (guild.OwnerId == targetPlayerId)
        {
            ctx.Connection.Player.SendText(Texts.Guild.OwnerLeaderLocked);
            return;
        }

        // the target must belong to the requester's guild, else the owner of A could edit guild B (SEC-51)
        var isLeader = ctx.Packet.IsLeader;
        if (guild.Members.All(x => x.Id != targetPlayerId) ||
            !await _guildManager.SetLeaderAsync(guildId.Value, targetPlayerId, isLeader, token))
        {
            ctx.Connection.Player.SendText(Texts.Guild.NotMember);
            return;
        }
        await _sync.AnnounceChangedAsync(guildId.Value, targetPlayerId);
        var members = map!.World.GetGuildMembers(guildId.Value);
        foreach (var member in members)
        {
            // his own line in memory is what a later level of his tells
            if (member is PlayerEntity target && target.Player.Id == targetPlayerId && target.GuildLineOf(targetPlayerId) is { } line)
            {
                line.IsLeader = isLeader;
                target.KeepGuildLine(line);
            }

            member.Connection.Send(new GuildMemberLeaderChangePacket
            {
                PlayerId = targetPlayerId, IsLeader = isLeader
            });
        }
    }
}

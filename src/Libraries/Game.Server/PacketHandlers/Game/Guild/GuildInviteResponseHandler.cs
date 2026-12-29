using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Guild;
using Pallasite.API.Packets.Guild;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.PacketHandlers.Game.Guild;

public class GuildInviteResponseHandler : IGamePacketHandler<GuildInviteResponse>
{
    private readonly IGuildManager _guildManager;

    public GuildInviteResponseHandler(IGuildManager guildManager)
    {
        _guildManager = guildManager;
    }

    public async Task ExecuteAsync(GamePacketContext<GuildInviteResponse> ctx, CancellationToken token = default)
    {
        var guildId = ctx.Packet.GuildId;
        var invitee = ctx.Connection.Player!;
        var map = invitee.Map; // he may have left the world by the time the database answers; his guild is told all the same

        // no live invite (never sent, answered or older than 10 s): ignored, as the original. Checked in memory
        // first, so an answer nobody asked for never reaches the database
        if (!_guildManager.GetPendingInvite(invitee.Player.Id, guildId).Exists) return;
        _guildManager.ClearInvite(invitee.Player.Id, guildId);

        var guild = await _guildManager.GetGuildByIdAsync(guildId, token);
        if (guild is null) return; // the original ignores an answer for a guild it does not find

        // a refusal only ends the invite: the original tells nobody of a refusal
        if (ctx.Packet.WantsToJoin)
        {
            // checked again, as the original does on accepting: the guild may be full or the player in one by now
            var penalty = await _guildManager.GetJoinPenaltyAsync(invitee.Player.Id, token);
            if (guild.GetJoinRefusal(invitee, penalty) is { } refusal)
            {
                invitee.SendText(refusal.Text, refusal.Days);
                return;
            }

            if (await _guildManager.IsAtWarAsync(guildId, token))
            {
                invitee.SendText(Texts.War.InviteAtWar);
                return;
            }

            const byte RANK = GuildConstants.DEFAULT_JOIN_RANK;
            // the last slot may have gone, or a war begun, since the checks above: both are looked at again with the write
            if (!await _guildManager.AddMemberAsync(guildId, invitee.Player.Id, RANK, token))
            {
                invitee.SendText(await _guildManager.IsAtWarAsync(guildId, token) ? Texts.War.InviteAtWar : Texts.Guild.Full);
                return;
            }

            invitee.Player.GuildId = guildId;
            await invitee.RefreshGuildAsync();

            var guildMembers = map!.World.GetGuildMembers(guildId);
            foreach (var player in guildMembers)
            {
                player.Connection.SendGuildMembers([
                    new GuildMemberData
                    {
                        Id = invitee.Player.Id,
                        Name = invitee.Player.Name,
                        Rank = RANK,
                        SpentExperience = 0,
                        Class = invitee.Player.PlayerClass,
                        Level = invitee.Player.Level,
                        IsLeader = false
                    }
                ], [invitee.Player.Id]);
                player.Connection.Send(new GuildMemberOnlinePacket { PlayerId = invitee.Player.Id });
            }
        }
    }
}

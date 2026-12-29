using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Guild;
using Pallasite.API.Packets.Guild;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.PacketHandlers.Game.Guild;

/// <summary>The original's guild invite, in its order and with its messages</summary>
public class GuildInviteHandler : IGamePacketHandler<GuildInviteIncoming>
{
    private readonly IGuildManager _guildManager;

    public GuildInviteHandler(IGuildManager guildManager)
    {
        _guildManager = guildManager;
    }

    public async Task ExecuteAsync(GamePacketContext<GuildInviteIncoming> ctx, CancellationToken token = default)
    {
        var inviter = ctx.Connection.Player;
        var invitee = inviter!.Map!.World.GetPlayerById(ctx.Packet.InvitedPlayerId) is { } found && !found.IsHiddenFrom(inviter) ? found : null;

        if (inviter.Player.GuildId is not { } guildId)
        {
            inviter.SendText(Texts.Guild.NotInGuild);
            return;
        }

        if (!await inviter.IsStillMemberAsync(_guildManager, token)) return;

        if (invitee is null)
        {
            inviter.SendText(Texts.Guild.PlayerNotFound);
            return;
        }

        // the original's message, though it is the inviter who is busy with a quest
        if (inviter.CurrentQuest is not null)
        {
            inviter.SendText(Texts.Guild.CannotReceiveInvites);
            return;
        }

        if (invitee.CurrentQuest is not null) return; // the original says nothing here

        // the invited player refuses guild invites (the options window), checked right after the quest check
        if (((Friends.BlockMode)invitee.Player.BlockMode & Friends.BlockMode.GuildInvite) != 0)
        {
            inviter.SendText(Texts.War.InviteBlocked);
            return;
        }

        if (!await _guildManager.HasPermissionAsync(inviter.Player.Id, GuildRankPermissions.ADD_MEMBER,
                token))
        {
            inviter.SendText(Texts.Guild.NoInvitePermission);
            return;
        }

        if (inviter.Player.Empire != invitee.Empire)
        {
            inviter.SendText(Texts.Guild.OtherEmpire);
            return;
        }

        var guild = await _guildManager.GetGuildByIdAsync(guildId, token);
        if (guild is null) return;

        var penalty = await _guildManager.GetJoinPenaltyAsync(invitee.Player.Id, token);
        if (guild.GetJoinRefusal(invitee, penalty) is { } refusal)
        {
            inviter.SendText(refusal.Text, refusal.Days);
            return;
        }

        if (await _guildManager.IsAtWarAsync(guildId, token))
        {
            inviter.SendText(Texts.War.InviteAtWar);
            return;
        }

        // asked once more, after everything else was read: meanwhile he may have left the guild or lost the right
        if (!await _guildManager.HasPermissionAsync(inviter.Player.Id, GuildRankPermissions.ADD_MEMBER, token) ||
            inviter.Player.GuildId != guildId)
        {
            inviter.SendText(Texts.Guild.NoInvitePermission);
            return;
        }

        // one live invite per guild and player; it expires after 10 s like the original's invite event
        if (!_guildManager.TrackInvite(invitee.Player.Id, guildId, inviter.Player.Id)) return;

        invitee.Connection.Send(new GuildInviteOutgoing { GuildId = guildId, GuildName = guild.Name });
    }
}

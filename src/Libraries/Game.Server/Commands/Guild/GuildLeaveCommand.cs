using Pallasite.API.Game;
using Pallasite.API.Game.Guild;
using Pallasite.API.Packets.Guild;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.Commands.Guild;

[Command("guild_leave", "Leave your guild")]
[CommandNoPermission]
public class GuildLeaveCommand : ICommandHandler
{
    private readonly IGuildManager _guildManager;

    public GuildLeaveCommand(IGuildManager guildManager)
    {
        _guildManager = guildManager;
    }

    public async Task ExecuteAsync(CommandContext context)
    {
        var player = context.Player.Player;
        var playerId = context.Player.Player.Id;
        var guildId = player.GuildId;

        if (guildId is null)
        {
            context.Player.SendText(Texts.Guild.NotInGuild);
            return;
        }

        var guild = await _guildManager.GetGuildByIdAsync(guildId.Value);
        if (guild is null)
        {
            context.Player.SendText(Texts.Guild.NotFound);
            return;
        }

        if (guild.OwnerId == playerId)
        {
            context.Player.SendText(Texts.Guild.OwnerCannotLeave);
            return;
        }

        await _guildManager.RemoveMemberAsync(playerId);
        guild.Members = [.. guild.Members.Except(guild.Members.Where(x => x.Id == playerId))];
        foreach (var member in guild.Members)
        {
            // remove guild members from friend list
            context.Player.Connection.Send(new GuildMemberRemovePacket { PlayerId = member.Id });
        }

        await context.Player.RefreshGuildAsync();
        foreach (var p in context.Player.NearbyPlayers)
        {
            if (p.Player.GuildId == guild.Id)
            {
                // send member update to guild colleagues
                p.Connection.Send(new GuildMemberRemovePacket { PlayerId = playerId });
                // update members count
                p.Connection.SendGuildInfo(guild);
            }
        }
    }
}
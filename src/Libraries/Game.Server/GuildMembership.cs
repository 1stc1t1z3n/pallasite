using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Guild;
using Pallasite.API.Packets.Guild;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game;

/// <summary>
/// A member leaves the guild or is expelled from it. The same rules for both: the database row decides who is in the guild, the owner
/// stays, a guild at war keeps its members (checked in the write itself), and whoever goes starts the withdraw time, as in the original.
/// The guild window of everybody on this process is updated at once and the other processes are told through <see cref="GuildSync"/>.
/// </summary>
internal static class GuildMembership
{
    public static async Task LeaveAsync(PlayerEntity player, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        var guilds = player.Services.GetRequiredService<IGuildManager>();
        if (player.Player.GuildId is null)
        {
            player.SendText(Texts.Guild.DisbandNoGuild);
            return;
        }

        if (!await player.IsStillMemberAsync(guilds, token)) return;
        var guild = await guilds.GetGuildByIdAsync(player.Player.GuildId.Value, token);
        if (guild is null) return;
        if (guild.OwnerId == player.Player.Id)
        {
            player.SendText(Texts.Guild.LeaveOwner);
            return;
        }

        if (!await guilds.TryRemoveMemberAsync(guild.Id, player.Player.Id, token))
        {
            await RefusedAsync(player, guilds, guild.Id, Texts.Guild.LeaveAtWar, token);
            return;
        }

        await player.RefreshGuildAsync();
        player.SendText(Texts.Guild.Left, guild.Name, Days(player));
        await TellAsync(player, guild, player.Player.Id);
    }

    public static async Task ExpelAsync(PlayerEntity actor, uint targetId, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var guilds = actor.Services.GetRequiredService<IGuildManager>();
        if (actor.Player.GuildId is null)
        {
            actor.SendText(Texts.Guild.DisbandNoGuild);
            return;
        }

        if (!await actor.IsStillMemberAsync(guilds, token)) return;
        if (!await guilds.HasPermissionAsync(actor.Player.Id, GuildRankPermissions.REMOVE_MEMBER, token))
        {
            actor.SendText(Texts.Guild.ExpelNoRight);
            return;
        }

        var guild = await guilds.GetGuildByIdAsync(actor.Player.GuildId.Value, token);
        if (guild is null) return;
        var target = guild.Members.FirstOrDefault(x => x.Id == targetId);
        if (targetId == actor.Player.Id) actor.SendText(Texts.Guild.ExpelSelf);
        else if (targetId == guild.OwnerId) actor.SendText(Texts.Guild.ExpelOwner);
        else if (target is null) actor.SendText(Texts.Guild.ExpelNotMember);
        else if (target.IsLeader && guild.OwnerId != actor.Player.Id) actor.SendText(Texts.Guild.ExpelNoRight); // only the owner expels a leader
        else if (!await guilds.TryRemoveMemberAsync(guild.Id, targetId, token))
            await RefusedAsync(actor, guilds, guild.Id, Texts.Guild.ExpelAtWar, token);
        else
        {
            if (actor.Map?.World.GetPlayerByPid(targetId) is PlayerEntity expelled)
            {
                await expelled.RefreshGuildAsync();
                expelled.SendText(Texts.Guild.Expelled, guild.Name, Days(expelled));
            }

            actor.SendText(Texts.Guild.ExpelDone, target.Name);
            await TellAsync(actor, guild, targetId);
        }
    }

    /// <summary>
    /// The owner, or a member flagged as leader, gives a member another rank. A leader who is not the owner cannot touch a member
    /// of their own rank or above, nor give a rank above their own; nobody changes the owner.
    /// </summary>
    public static async Task ChangeGradeAsync(PlayerEntity actor, uint targetId, byte grade, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var guilds = actor.Services.GetRequiredService<IGuildManager>();
        if (actor.Player.GuildId is null)
        {
            actor.SendText(Texts.Guild.DisbandNoGuild);
            return;
        }

        if (!await actor.IsStillMemberAsync(guilds, token)) return;
        var guild = await guilds.GetGuildByIdAsync(actor.Player.GuildId.Value, token);
        if (guild is null) return;
        var me = guild.Members.FirstOrDefault(x => x.Id == actor.Player.Id);
        var target = guild.Members.FirstOrDefault(x => x.Id == targetId);
        var owner = guild.OwnerId == actor.Player.Id;
        if (me is null || !owner && !me.IsLeader) actor.SendText(Texts.Guild.GradeNoRight);
        else if (target is null) actor.SendText(Texts.Guild.ExpelNotMember);
        else if (targetId == guild.OwnerId) actor.SendText(Texts.Guild.GradeOwner);
        else if (!owner && (targetId == me.Id || target.Rank <= me.Rank || grade < me.Rank)) actor.SendText(Texts.Guild.GradeAbove);
        else if (!await guilds.SetMemberRankAsync(guild.Id, targetId, grade, token)) await actor.RefreshGuildAsync();
        else
        {
            if (actor.Map?.World is { } world)
            {
                foreach (var member in world.GetGuildMembers(guild.Id))
                {
                    member.Connection.Send(new GuildMemberGradePacket { PlayerId = targetId, Grade = grade });
                    if (member.Player.Id == targetId) await member.RefreshGuildAsync(); // its own rank and rights
                }
            }

            actor.SendText(Texts.Guild.GradeDone, target.Name, grade);
            await actor.Services.GetRequiredService<IGuildSync>().AnnounceChangedAsync(guild.Id, targetId);
        }
    }

    private static int Days(PlayerEntity player) =>
        player.Services.GetRequiredService<IOptions<GameOptions>>().Value.Guild.WithdrawDelayDays;

    /// <summary>The write refused: at war says so, anything else (already gone) just brings the window up to date</summary>
    private static async Task RefusedAsync(PlayerEntity player, IGuildManager guilds, uint guildId, Text atWar, CancellationToken token)
    {
        if (await guilds.IsAtWarAsync(guildId, token)) player.SendText(atWar);
        else await player.RefreshGuildAsync();
    }

    /// <summary>The members left on this process lose the line and see the new count; the other processes refresh theirs</summary>
    private static async Task TellAsync(PlayerEntity actor, GuildData guild, uint removedId)
    {
        guild.Members = [.. guild.Members.Where(x => x.Id != removedId)];
        if (actor.Map?.World is { } world)
        {
            foreach (var member in world.GetGuildMembers(guild.Id))
            {
                if (member.Player.Id == removedId) continue;
                member.Connection.Send(new GuildMemberRemovePacket { PlayerId = removedId });
                member.Connection.SendGuildInfo(guild);
            }
        }

        await actor.Services.GetRequiredService<IGuildSync>().AnnounceChangedAsync(guild.Id, 0);
    }
}

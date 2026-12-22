using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Guild;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Extensions;

public static class GuildExtensions
{
    public static EGuildJoinStatusCode CanJoinGuild(this GuildData guild, IPlayerEntity invitee)
    {
        ArgumentNullException.ThrowIfNull(guild);
        ArgumentNullException.ThrowIfNull(invitee);
        if (invitee.Player.GuildId is not null)
        {
            return EGuildJoinStatusCode.ALREADY_IN_ANY_GUILD;
        }

        if (guild.Members.Length >= guild.MaxMemberCount)
        {
            return EGuildJoinStatusCode.GUILD_FULL;
        }

        return EGuildJoinStatusCode.SUCCESS;
    }

    /// <summary>
    /// The original's checks before a player joins a guild, in its order, with its message (the same to the inviter
    /// and, on accepting, to the invitee), with the days it names (0 for the others); <c>null</c> when the player may
    /// join.
    /// </summary>
    // ponytail: no guild war yet, so no "at war" refusal; add it here with the wars
    public static (Text Text, int Days)? GetJoinRefusal(this GuildData guild, IPlayerEntity invitee,
        GuildJoinPenalty penalty)
    {
        if (penalty.WithdrawDays > 0) return (Texts.Guild.LeftRecently, penalty.WithdrawDays);
        if (penalty.DisbandDays > 0) return (Texts.Guild.DisbandedRecently, penalty.DisbandDays);
        return guild.CanJoinGuild(invitee) switch
        {
            EGuildJoinStatusCode.ALREADY_IN_ANY_GUILD => (Texts.Guild.AlreadyInGuild, 0),
            EGuildJoinStatusCode.GUILD_FULL => (Texts.Guild.Full, 0),
            _ => null,
        };
    }

    // TODO cache
    public static IEnumerable<IPlayerEntity> GetGuildMembers(this IWorld world, uint guildId)
    {
        ArgumentNullException.ThrowIfNull(world);
        var allPlayers = world.GetPlayers();
        return allPlayers
            .Where(p => p.Player.GuildId == guildId);
    }
}
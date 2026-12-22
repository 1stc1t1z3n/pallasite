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
    /// The original's checks before a player joins a guild, in its order, with its message (the same to the inviter and, on
    /// accepting, to the invitee); <c>null</c> when the player may join.
    /// </summary>
    public const string GuildFullMessage = "[Guild] A guild já tem o número máximo de membros.";

    // the "at war" refusal needs the database (IGuildManager.IsAtWarAsync), so the two invite handlers ask it after this
    public static string? GetJoinRefusal(this GuildData guild, IPlayerEntity invitee, GuildJoinPenalty penalty)
    {
        if (penalty.WithdrawDays > 0)
            return $"[Guild] Quem saiu de uma guild há menos de {penalty.WithdrawDays} dia(s) não pode ser convidado.";
        if (penalty.DisbandDays > 0)
            return $"[Guild] Quem dissolveu uma guild há menos de {penalty.DisbandDays} dia(s) não pode ser convidado.";
        return guild.CanJoinGuild(invitee) switch
        {
            EGuildJoinStatusCode.ALREADY_IN_ANY_GUILD => "[Guild] O outro jogador já pertence a outra guild.",
            EGuildJoinStatusCode.GUILD_FULL => GuildFullMessage,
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

    /// <summary>
    /// The row of the database decides: a message of another process can be lost, so a guild action asks whether the
    /// player is still in the guild the memory says. If not, the player is refreshed and the action stops.
    /// </summary>
    public static async Task<bool> IsStillMemberAsync(this IPlayerEntity player, IGuildManager guilds,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(guilds);
        var row = await guilds.GetGuildForPlayerAsync(player.Player.Id, token);
        if (row?.Id == player.Player.GuildId) return true;
        await player.RefreshGuildAsync();
        player.SendChatInfo("[Guild] Não pertences a nenhuma guild.");
        return false;
    }
}

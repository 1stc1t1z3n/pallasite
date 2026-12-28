using System.Collections.Immutable;
using Pallasite.API.Game.Types.Guild;

namespace Pallasite.API.Game.Guild;

/// <summary>
/// This manager does not validate input or overflows. Please validate yourself and updating using this manager.
/// Does not send any packets. Used to update the database
/// </summary>
public interface IGuildManager
{
    Task<GuildData?> GetGuildByNameAsync(string name, CancellationToken token = default);
    Task<GuildData?> GetGuildByIdAsync(uint id, CancellationToken token = default);
    Task<GuildData?> GetGuildForPlayerAsync(uint playerId, CancellationToken token = default);
    /// <exception cref="NameInUseException">Another guild has this name, ignoring case (a create that raced this one)</exception>
    Task<GuildData> CreateGuildAsync(string name, uint leaderId, CancellationToken token = default);

    /// <summary>The same, with the ranks named in <paramref name="language"/>, the founder's ("Líder" and "Membro", or "Leader" and "Member")</summary>
    Task<GuildData> CreateGuildAsync(string name, uint leaderId, Language language, CancellationToken token = default);
    /// <summary>
    /// First step of founding a guild with a fee: writes the guild (name, ranks) with no member, so the name is decided
    /// before anything is charged and nobody sees a guild yet. The founder is added, with the charge, by the write
    /// unit (<c>WriteBehindQueue.SaveGuildFounding</c>), or by <see cref="CompleteFoundingAsync"/> without a queue.
    /// A guild that stays without members (a crash in between) is deleted after ten minutes, at the next reservation.
    /// </summary>
    /// <exception cref="NameInUseException">Another guild has this name, ignoring case</exception>
    Task<GuildData> ReserveGuildAsync(string name, uint leaderId, CancellationToken token = default);

    /// <summary>The same, with the ranks named in <paramref name="language"/>, the founder's</summary>
    Task<GuildData> ReserveGuildAsync(string name, uint leaderId, Language language, CancellationToken token = default);
    /// <summary>Gives a reserved guild its leader and puts the guild on the leader's row, in one transaction</summary>
    /// <returns><c>false</c> if the guild is gone or the player is in a guild already (nothing changed)</returns>
    Task<bool> CompleteFoundingAsync(uint guildId, uint leaderId, CancellationToken token = default);
    /// <summary>Deletes a reserved guild that did not get its leader; a guild with members is left alone</summary>
    Task AbandonGuildAsync(uint guildId, CancellationToken token = default);
    Task<uint> CreateNewsAsync(uint guildId, string message, uint playerId, CancellationToken token = default);
    Task<bool> HasPermissionAsync(uint playerId, GuildRankPermissions perm, CancellationToken token = default);
    Task<ImmutableArray<GuildNewsData>> GetGuildNewsAsync(uint guildId, CancellationToken token = default);
    /// <param name="authorId">only delete the news if this player wrote it; <c>null</c> deletes any news of the guild</param>
    Task<bool> DeleteNewsAsync(uint guildId, uint newsId, uint? authorId, CancellationToken token = default);
    /// <summary>Whether the member has the mark of a leader (a general). Not whether he owns the guild: that is <see cref="GuildData.OwnerId"/></summary>
    Task<bool> IsLeaderAsync(uint playerId, CancellationToken token = default);
    Task<ImmutableArray<GuildRankData>> GetRanksAsync(uint guildId, CancellationToken token = default);
    Task RenameRankAsync(uint guildId, byte position, string packetName, CancellationToken token = default);
    /// <summary>Removes the guild, starts the withdraw penalty of every member and the disband penalty of the owner</summary>
    Task RemoveGuildAsync(uint guildId, CancellationToken token = default);

    /// <summary>
    /// <see cref="RemoveGuildAsync"/> asked by <paramref name="ownerId"/>, unless he is not the owner of the guild or the guild has a guild war that waits to start or runs: that is checked in
    /// the same transaction as the removal, so no other core slips past it
    /// </summary>
    /// <returns><c>false</c> if he does not own it or it is at war (nothing changed)</returns>
    Task<bool> TryDisbandGuildAsync(uint guildId, uint ownerId, CancellationToken token = default);

    /// <summary>Whether the guild has a guild war that waits to start or runs</summary>
    Task<bool> IsAtWarAsync(uint guildId, CancellationToken token = default);

    Task ChangePermissionAsync(uint guildId, byte position, GuildRankPermissions permissions,
        CancellationToken token = default);

    /// <summary>Adds the member only while the guild has a free slot, counted with the write: two players taking the
    /// last slot at once never both get in</summary>
    /// <returns><c>false</c> if the guild is full or gone (nothing changed)</returns>
    Task<bool> AddMemberAsync(uint guildId, uint inviteeId, byte rank, CancellationToken token = default);
    /// <summary>
    /// Removes a member of that guild (it leaves or is expelled) and starts its withdraw penalty, unless the guild has a guild war
    /// that waits to start or runs: checked in the same transaction as the removal
    /// </summary>
    /// <returns><c>false</c> if the guild is at war or the player is not one of its members (nothing changed)</returns>
    Task<bool> TryRemoveMemberAsync(uint guildId, uint playerId, CancellationToken token = default);

    /// <summary>Removes the member and starts its withdraw penalty</summary>
    Task RemoveMemberAsync(uint playerId, CancellationToken token = default);
    Task<GuildJoinPenalty> GetJoinPenaltyAsync(uint playerId, CancellationToken token = default);
    /// <returns><c>false</c> if the player is not a member of the guild (nothing changed)</returns>
    /// <summary>Gives a member of that guild a rank (2 to 15; 1 is the owner's)</summary>
    /// <returns><c>false</c> if the player is not a member of that guild or the rank is not one that can be given</returns>
    Task<bool> SetMemberRankAsync(uint guildId, uint playerId, byte rank, CancellationToken token = default);

    Task<bool> SetLeaderAsync(uint guildId, uint playerId, bool toggle, CancellationToken token = default);

    /// <summary>
    /// Adds experience a member gives to the guild, with the level ups it makes, in one transaction that reads the
    /// guild as the donations before it left it. The guild takes what fits up to its maximum level.
    /// </summary>
    /// <returns>The experience taken (0 if the player is not in guild <paramref name="guildId"/> or nothing fits); the caller charges only that</returns>
    /// <exception cref="Pallasite.Game.Persistence.WriteOutcomeUnknownException">The commit failed: not known whether it was written</exception>
    Task<uint> AddExperienceAsync(uint spenderId, uint guildId, uint amount, CancellationToken token = default);

    /// <summary>Keeps the invite for <see cref="GuildConstants.INVITE_TIMEOUT"/>, as the original's invite event</summary>
    /// <returns><c>false</c> if this guild already has a live invite for the player (nothing changed)</returns>
    bool TrackInvite(uint inviteeId, uint guildId, uint inviterId);
    /// <summary>The live invite of this guild for the player; an expired one does not exist</summary>
    (bool Exists, uint InviterId) GetPendingInvite(uint inviteeId, uint guildId);
    void ClearInvite(uint inviteeId, uint guildId);
}

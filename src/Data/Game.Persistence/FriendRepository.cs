using Microsoft.EntityFrameworkCore;
using Pallasite.Game.Persistence.Entities;

namespace Pallasite.Game.Persistence;

/// <summary>One entry of a friends list: the character's id and its name now (a rename shows)</summary>
public readonly record struct FriendEntry(uint Id, string Name);

public interface IFriendRepository
{
    /// <summary>The player's friends with their names, in the order they were made</summary>
    Task<FriendEntry[]> GetAsync(uint playerId, CancellationToken token = default);

    /// <summary>
    /// Makes both sides of a friendship in one write; false if there was nothing to do (already friends, or one of
    /// the two characters is gone) or the list of either side is already at <paramref name="maxFriends"/>
    /// </summary>
    Task<bool> AddAsync(uint playerId, uint friendId, int maxFriends, CancellationToken token = default);

    /// <summary>Removes the friend from the list of <paramref name="playerId"/> only, as the original does</summary>
    Task RemoveAsync(uint playerId, uint friendId, CancellationToken token = default);
}

public sealed class FriendRepository(GameDbContext db) : IFriendRepository
{
    public async Task<FriendEntry[]> GetAsync(uint playerId, CancellationToken token = default) =>
        await db.Set<PlayerFriend>().Where(x => x.PlayerId == playerId).OrderBy(x => x.FriendId)
            .Select(x => new FriendEntry(x.FriendId, x.Friend.Name)).ToArrayAsync(token);

    public async Task<bool> AddAsync(uint playerId, uint friendId, int maxFriends, CancellationToken token = default)
    {
        if (playerId == friendId) return false;
        var both = await db.Players.CountAsync(x => x.Id == playerId || x.Id == friendId, token);
        if (both != 2) return false;
        if (await db.Set<PlayerFriend>().CountAsync(x => x.PlayerId == playerId, token) >= maxFriends ||
            await db.Set<PlayerFriend>().CountAsync(x => x.PlayerId == friendId, token) >= maxFriends)
        {
            return false;
        }

        var have = await db.Set<PlayerFriend>()
            .Where(x => x.PlayerId == playerId && x.FriendId == friendId || x.PlayerId == friendId && x.FriendId == playerId)
            .Select(x => x.PlayerId).ToListAsync(token);
        if (!have.Contains(playerId)) db.Add(new PlayerFriend { PlayerId = playerId, FriendId = friendId });
        if (!have.Contains(friendId)) db.Add(new PlayerFriend { PlayerId = friendId, FriendId = playerId });
        if (have.Count == 2) return false;
        await db.SaveChangesAsync(token);
        return true;
    }

    public async Task RemoveAsync(uint playerId, uint friendId, CancellationToken token = default) =>
        await db.Set<PlayerFriend>().Where(x => x.PlayerId == playerId && x.FriendId == friendId)
            .ExecuteDeleteAsync(token);
}

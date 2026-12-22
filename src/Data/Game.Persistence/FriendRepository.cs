using Microsoft.EntityFrameworkCore;
using Pallasite.Game.Persistence.Entities;

namespace Pallasite.Game.Persistence;

/// <summary>
/// One entry of a friends list: the character's id and its name now (a rename shows), and whether that character lists
/// the owner back (a removal is one-sided: the one removed still lists the other, but is not mutual)
/// </summary>
public readonly record struct FriendEntry(uint Id, string Name, bool Mutual = true);

public interface IFriendRepository
{
    /// <summary>The player's friends with their names, in the order they were made</summary>
    Task<FriendEntry[]> GetAsync(uint playerId, CancellationToken token = default);

    /// <summary>
    /// Makes both sides of a friendship in one write; false if there was nothing to do (already friends, or one of
    /// the two characters is gone) or the list of either side is already at <paramref name="maxFriends"/>
    /// </summary>
    Task<bool> AddAsync(uint playerId, uint friendId, int maxFriends, CancellationToken token = default);

    /// <summary>Whether <paramref name="owner"/> lists <paramref name="friend"/> on its own side</summary>
    Task<bool> ListsAsync(uint owner, uint friend, CancellationToken token = default);

    /// <summary>The character with that name (any case), online or not; null when there is none</summary>
    Task<FriendEntry?> FindCharacterAsync(string name, CancellationToken token = default);

    /// <summary>Removes the friend from the list of <paramref name="playerId"/> only, as the original does</summary>
    Task RemoveAsync(uint playerId, uint friendId, CancellationToken token = default);
}

public sealed class FriendRepository(GameDbContext db) : IFriendRepository
{
    public async Task<FriendEntry[]> GetAsync(uint playerId, CancellationToken token = default) =>
        await db.Set<PlayerFriend>().Where(x => x.PlayerId == playerId).OrderBy(x => x.FriendId)
            .Select(x => new FriendEntry(x.FriendId, x.Friend.Name,
                db.Set<PlayerFriend>().Any(r => r.PlayerId == x.FriendId && r.FriendId == playerId))).ToArrayAsync(token);

    public async Task<bool> ListsAsync(uint owner, uint friend, CancellationToken token = default) =>
        await db.Set<PlayerFriend>().AnyAsync(x => x.PlayerId == owner && x.FriendId == friend, token);

    public async Task<FriendEntry?> FindCharacterAsync(string name, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        var lower = name.ToLower();
#pragma warning disable CA1862 // the database turns it into a comparison of lower-case names, as IsNameInUseAsync
        var found = await db.Players.Where(x => x.Name.ToLower() == lower).Select(x => new { x.Id, x.Name })
            .FirstOrDefaultAsync(token);
#pragma warning restore CA1862
        return found is null ? null : new FriendEntry(found.Id, found.Name);
    }

    public async Task<bool> AddAsync(uint playerId, uint friendId, int maxFriends, CancellationToken token = default)
    {
        if (playerId == friendId) return false;
        var both = await db.Players.CountAsync(x => x.Id == playerId || x.Id == friendId, token);
        if (both != 2) return false;
        var have = await db.Set<PlayerFriend>()
            .Where(x => x.PlayerId == playerId && x.FriendId == friendId || x.PlayerId == friendId && x.FriendId == playerId)
            .Select(x => x.PlayerId).ToListAsync(token);
        if (have.Count == 2) return false;

        // only a side that gains a row can be over the limit (a removal is one-sided: the other may list this one already)
        uint[] gaining = [.. new[] { playerId, friendId }.Where(x => !have.Contains(x))];
        foreach (var side in gaining)
        {
            if (await db.Set<PlayerFriend>().CountAsync(x => x.PlayerId == side, token) >= maxFriends) return false;
        }

        foreach (var side in gaining)
        {
            db.Add(new PlayerFriend { PlayerId = side, FriendId = side == playerId ? friendId : playerId });
        }

        await db.SaveChangesAsync(token);

        // two answers at the same moment can both pass the check above: counted again after the write, the later one
        // gives its rows back (both may, which is the safe side)
        foreach (var side in gaining)
        {
            if (await db.Set<PlayerFriend>().CountAsync(x => x.PlayerId == side, token) <= maxFriends) continue;
            foreach (var undo in gaining)
            {
                var other = undo == playerId ? friendId : playerId;
                await db.Set<PlayerFriend>().Where(x => x.PlayerId == undo && x.FriendId == other).ExecuteDeleteAsync(token);
            }

            return false;
        }

        return true;
    }

    public async Task RemoveAsync(uint playerId, uint friendId, CancellationToken token = default) =>
        await db.Set<PlayerFriend>().Where(x => x.PlayerId == playerId && x.FriendId == friendId)
            .ExecuteDeleteAsync(token);
}

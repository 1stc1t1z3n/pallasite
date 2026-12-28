using Microsoft.EntityFrameworkCore;
using Pallasite.Game.Persistence.Entities.Guilds;

namespace Pallasite.Game.Persistence;

/// <summary>
/// A change of a guild's money (<c>WriteBehindQueue.MoveGuildMoneyAsync</c>): <paramref name="Amount"/> into the guild (a member's deposit,
/// up to <paramref name="Most"/>) or, negative, out of it (the owner's withdrawal). <paramref name="Id"/> names this one change.
/// </summary>
public sealed record GuildMoney(Guid Id, uint GuildId, long Amount, uint Most, DateTime At)
{
    /// <summary>
    /// The whole change or nothing, as one update of the guild's row (never a sum read before). False, with nothing changed, when a deposit is
    /// of no member or does not fit, or a withdrawal is not the owner's or more than there is. One that an earlier attempt of the same write
    /// already made is not made twice. The caller holds the lock of the guild's row in a transaction
    /// </summary>
    public static async Task<bool> ApplyAsync(GameDbContext db, uint playerId, GuildMoney money, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(money);
        var (move, id) = (money.Id, money.GuildId);
        if (await db.GuildMoneyMoves.AnyAsync(x => x.Id == move, token)) return true;

        int changed;
        if (money.Amount > 0)
        {
            if (money.Amount > money.Most || !await db.GuildMembers.AnyAsync(x => x.GuildId == id && x.PlayerId == playerId, token)) return false;
            var (add, room) = ((uint)money.Amount, money.Most - (uint)money.Amount);
            changed = await db.Guilds.Where(x => x.Id == id && x.Gold <= room)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.Gold, g => g.Gold + add), token);
        }
        else
        {
            var take = (uint)-money.Amount;
            changed = await db.Guilds.Where(x => x.Id == id && x.OwnerId == playerId && x.Gold >= take)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.Gold, g => g.Gold - take), token);
        }

        if (changed != 1) return false;
#pragma warning disable VSTHRD103 // use async overload - no because efcore
        db.GuildMoneyMoves.Add(new GuildMoneyMove { Id = move, GuildId = id, PlayerId = playerId, Amount = money.Amount, At = money.At });
#pragma warning restore VSTHRD103
        await db.SaveChangesAsync(token);
        return true;
    }
}

using Microsoft.EntityFrameworkCore;
using Pallasite.Game.Persistence.Entities.Guilds;

namespace Pallasite.Game.Persistence;

/// <summary>
/// A change of a guild's money (<c>WriteBehindQueue.MoveGuildMoneyAsync</c>): <paramref name="Amount"/> into the guild (a member's deposit,
/// up to <paramref name="Most"/>) or, negative, out of it (the owner's withdrawal). <paramref name="Id"/> names this one change.
/// </summary>
public sealed record GuildMoney(Guid Id, uint GuildId, long Amount, uint Most, DateTime At, bool Share = false)
{
    /// <summary>What a share wrote: less than <see cref="Amount"/> when the guild could not keep it all. Null until this process wrote it</summary>
    public long? Written { get; private set; }

    /// <summary>
    /// The whole change or nothing, as one update of the guild's row (never a sum read before). False, with nothing changed, when a deposit is
    /// of no member or does not fit, or a withdrawal is not the owner's or more than there is. One that an earlier attempt of the same write
    /// already made is not made twice. A <paramref name="money"/> that is a <see cref="Share"/> of a smith's fee asks nothing of the player and is
    /// never false: what fits goes in, the rest is lost. The caller holds the lock of the guild's row in a transaction
    /// </summary>
    public static async Task<bool> ApplyAsync(GameDbContext db, uint playerId, GuildMoney money, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(money);
        var (move, id) = (money.Id, money.GuildId);
        if (await db.GuildMoneyMoves.AnyAsync(x => x.Id == move, token)) return true;

        if (money.Share)
        {
            // the row is locked by the caller, so what is read here is what the update adds to
            var have = await db.Guilds.Where(x => x.Id == id).Select(x => (uint?)x.Gold).FirstOrDefaultAsync(token);
            var fits = have is { } gold ? (uint)Math.Min(money.Amount, money.Most - Math.Min(gold, money.Most)) : 0;
            money.Written = fits;
            if (have is null) return true; // the guild is gone
            // a full guild gets its row too, of 0: the same write again must not add a share that the first one did not
            if (fits > 0) await db.Guilds.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(g => g.Gold, g => g.Gold + fits), token);
            await AddMoveAsync(db, playerId, money, fits, token);
            return true;
        }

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
        await AddMoveAsync(db, playerId, money, money.Amount, token);
        return true;
    }

    private static async Task AddMoveAsync(GameDbContext db, uint playerId, GuildMoney money, long amount, CancellationToken token)
    {
#pragma warning disable VSTHRD103 // use async overload - no because efcore
        db.GuildMoneyMoves.Add(new GuildMoneyMove { Id = money.Id, GuildId = money.GuildId, PlayerId = playerId, Amount = amount, At = money.At });
#pragma warning restore VSTHRD103
        await db.SaveChangesAsync(token);
    }
}

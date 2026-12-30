using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pallasite.API.Core.Models;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Persistence.Entities.Guilds;

namespace Pallasite.Game.Persistence;

/// <summary>What the game database did when asked to erase an account</summary>
public enum GameErasure
{
    /// <summary>Nothing of the account is left here (also when there never was)</summary>
    Done,

    /// <summary>A character of the account has permissions: its audit trail names it, so it is not erased and nothing changed</summary>
    Staff,

    /// <summary>The caller's last check said no inside the transaction: nothing changed</summary>
    Held,

    /// <summary>A market row of the account is held by a purchase or a withdrawal in flight, or a take of its yang is not sealed: nothing changed, ask again later</summary>
    Waiting,
}

/// <summary>
/// The game's half of erasing an account (S2-64, ADR-007): its characters, their items and yang, their friends, the guild news they
/// wrote, their place in a guild (the leadership goes to the best ranked of the others, or the guild goes if there is nobody),
/// the account's storage and the records of characters it deleted before. One transaction, so a cut in the middle changes nothing;
/// asking again after it finished finds nothing and also answers <see cref="GameErasure.Done"/>.
/// The market's rows of the account (listings, box, balance, takes) go with one line each, and its sales stay for their 400 days (ids only);
/// it waits while one of its rows is held.
/// What stays: the item and yang movement lines (character ids and items only, no name, and one new line per thing that went), the
/// guilds and what others wrote.
/// </summary>
public sealed class GameAccountEraser(GameDbContext db, TimeProvider time, ILogger<GameAccountEraser>? logger = null)
{
    /// <summary>The guilds whose leader changed in the last <see cref="EraseAsync"/>: announce them once it has committed</summary>
    public System.Collections.ObjectModel.Collection<uint> LeadershipMoved { get; } = [];

    /// <summary>Called after each batch of <see cref="ScrubNamesAsync"/>: the caller keeps its claim on the account alive while the step runs</summary>
    public Func<CancellationToken, Task>? Heartbeat { get; set; }

    /// <summary>Asked inside the transaction, before anything changes: false stops the erasure with <see cref="GameErasure.Held"/> (the caller's own checks, such as a sanction that arrived)</summary>
    public Func<CancellationToken, Task<bool>>? Proceed { get; set; }

    private const int NameBatch = 200;

    /// <summary>
    /// Takes the names of the erased characters out of the staff logs: the target of a command, and the text of the commands and of the
    /// management commands. The names wait in <see cref="PendingNameScrub"/> (written in the erasure's transaction) and each entry is
    /// deleted when its name is done, so a cut is finished by the next run. Whole names only (Ana stays in Banana, Gone1 in Gone10),
    /// upper and lower case ignored: the query only finds candidate rows (lower-cased on both sides, which agrees on the three databases
    /// for the names the server allows today, ASCII letters and digits; a wider alphabet would need a collation check) and the
    /// replacing is done here. Batches of rows, each saved on its own; a row already done is left as it is.
    /// </summary>
#pragma warning disable CA1862 // ToLower() is the form that translates to SQL on the three databases; the StringComparison overloads do not
    public async Task ScrubPendingAsync(CancellationToken token = default)
    {
        // a name that fails stays in the table for the next run and does not keep the ones behind it waiting
        var failed = new List<Guid>();
        while (await db.PendingNameScrubs.AsNoTracking().Where(x => !failed.Contains(x.Id)).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).FirstOrDefaultAsync(token) is { } entry)
        {
            try
            {
                await ScrubAsync(entry, token);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                db.ChangeTracker.Clear();
                failed.Add(entry.Id);
                logger?.LogWarning("Taking a name out of the staff logs failed ({Error}); it stays in the table for the next run", e.GetType().Name);
            }
        }
    }

    private async Task ScrubAsync(PendingNameScrub entry, CancellationToken token)
    {
        var name = entry.Name.ToLowerInvariant();
        var whole = new Regex(@"(?<![\p{L}\p{N}_])" + Regex.Escape(entry.Name) + @"(?![\p{L}\p{N}_])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        await db.GmCommandLog.Where(x => x.Target != null && x.Target.ToLower() == name).ExecuteUpdateAsync(x => x.SetProperty(e => e.Target, "(erased)"), token);

        long last = 0;
        while (true)
        {
            var rows = await db.GmCommandLog.Where(x => x.Id > last && (x.Arguments.ToLower().Contains(name) || (x.Detail != null && x.Detail.ToLower().Contains(name))))
                .OrderBy(x => x.Id).Take(NameBatch).ToListAsync(token);
            if (rows.Count == 0) break;
            foreach (var row in rows)
            {
                row.Arguments = whole.Replace(row.Arguments, "(erased)");
                if (row.Detail != null) row.Detail = whole.Replace(row.Detail, "(erased)");
            }

            last = rows[^1].Id;
            await SaveBatchAsync(token);
        }

        var ids = await db.ManagementCommands.Where(x => x.Reason.ToLower().Contains(name) || (x.Detail != null && x.Detail.ToLower().Contains(name))).Select(x => x.Id).ToListAsync(token);
        foreach (var chunk in ids.Chunk(NameBatch))
        {
            foreach (var row in await db.ManagementCommands.Where(x => chunk.Contains(x.Id)).ToListAsync(token))
            {
                row.Reason = whole.Replace(row.Reason, "(erased)");
                if (row.Detail != null) row.Detail = whole.Replace(row.Detail, "(erased)");
            }

            await SaveBatchAsync(token);
        }

        await db.PendingNameScrubs.Where(x => x.Id == entry.Id).ExecuteDeleteAsync(token);
    }
#pragma warning restore CA1862

    private async Task SaveBatchAsync(CancellationToken token)
    {
        await db.SaveChangesAsync(token);
        db.ChangeTracker.Clear();
        if (Heartbeat is { } beat) await beat(token);
    }

    /// <summary>How long the erasure holds the market rows of the account: the delete follows at once, this only covers a cut</summary>
    private const int MarketHoldSeconds = 60;

    public async Task<GameErasure> EraseAsync(Guid accountId, CancellationToken token = default)
    {
        LeadershipMoved.Clear();
        var characters = await db.Players.AsNoTracking().Where(x => x.AccountId == accountId).Select(x => new { x.Id, x.Name, x.Gold }).ToListAsync(token);
        var ids = characters.Select(x => x.Id).ToList();
        if (await db.PermissionUsers.AnyAsync(x => ids.Contains(x.PlayerId), token)) return GameErasure.Staff;

        // the market: the erasure takes a hold of its own on the free rows with one conditional update, committed at once (outside the
        // transaction), so a purchase cannot take a row between the check and the delete, and a buyer who tries again and again cannot
        // delay the erasure for more than one hold. A row held by somebody else waits: nothing is changed and the next run asks again.
        var now = time.GetUtcNow().UtcDateTime;
        var hold = Guid.NewGuid();
        var until = now.AddSeconds(MarketHoldSeconds);
        Task<int> ReleaseHoldAsync(CancellationToken t) => db.MarketListings.Where(x => x.HeldBy == hold).ExecuteUpdateAsync(s => s
            .SetProperty(x => x.State, x => x.State == MarketState.Held ? MarketState.Open : x.State)
            .SetProperty(x => x.HeldBy, (Guid?)null).SetProperty(x => x.HeldUntil, (DateTime?)null), t);
        var committed = false;
        try
        {
        await db.MarketListings.Where(x => (x.State == MarketState.Box && x.OwnerAccountId == accountId && (x.HeldBy == null || x.HeldUntil < now)) ||
                                           (x.State != MarketState.Box && x.SellerAccountId == accountId && (x.State == MarketState.Open || x.HeldUntil < now)))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.HeldBy, (Guid?)hold).SetProperty(x => x.HeldUntil, (DateTime?)until)
                .SetProperty(x => x.State, x => x.State == MarketState.Box ? MarketState.Box : MarketState.Held), token);
        var onTheMarket = db.MarketListings.Where(x => x.State == MarketState.Box && x.OwnerAccountId == accountId ||
                                                       x.State != MarketState.Box && x.SellerAccountId == accountId);
        // (also a hold the account has on a listing of somebody else, and a take of its yang that is not sealed yet)
        if (await onTheMarket.AnyAsync(x => x.HeldBy == null || x.HeldBy != hold, token) ||
            await db.MarketListings.AnyAsync(x => x.HolderAccountId == accountId && x.HeldBy != null && x.HeldUntil > now, token) ||
            await db.MarketTakes.AnyAsync(x => x.AccountId == accountId && x.EndsAt > now, token))
        {
            await ReleaseHoldAsync(CancellationToken.None);
            return GameErasure.Waiting;
        }

        var heldRows = await onTheMarket.CountAsync(token); // all of them are held by this erasure now
        // every guild a character of theirs is in: the only ones that can be theirs to lead or to end, also if the leadership moves now
        var theirs = await db.GuildMembers.Where(x => ids.Contains(x.PlayerId)).Select(x => x.GuildId)
            .Union(db.Guilds.Where(x => ids.Contains(x.OwnerId)).Select(x => x.Id)).ToListAsync(token);
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        // the rows of their guilds first, by id, as every change of a guild locks them (guild, then players: no player's row is held yet), and
        // before anything is read: a deposit under way is waited for and seen, one that comes later waits and finds the guild as this leaves it
        foreach (var id in theirs.Order())
            await db.Guilds.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(g => g.LadderPoints, g => g.LadderPoints), token);
        // once more at the start of the transaction, where giving up costs nothing (the hold is let go): a character made staff, or a sanction, since the first look
        if (await db.PermissionUsers.AnyAsync(x => ids.Contains(x.PlayerId), token))
        {
            await ReleaseHoldAsync(CancellationToken.None);
            return GameErasure.Staff;
        }

        if (Proceed is { } allowed && !await allowed(token))
        {
            await ReleaseHoldAsync(CancellationToken.None);
            return GameErasure.Held;
        }

        var operation = Guid.NewGuid();

        // the guilds they own: the leadership goes on, or the guild ends with its last member
        var guildYang = 0L; // the money of those that end
        foreach (var guildId in await db.Guilds.Where(x => ids.Contains(x.OwnerId)).Select(x => x.Id).ToListAsync(token))
        {
            var next = await db.GuildMembers.Where(x => x.GuildId == guildId && !ids.Contains(x.PlayerId))
                .OrderByDescending(x => x.IsLeader).ThenBy(x => x.RankPosition).ThenBy(x => x.PlayerId)
                .Select(x => (uint?)x.PlayerId).FirstOrDefaultAsync(token);
            if (next is { } heir)
            {
                await db.GuildMembers.Where(x => x.GuildId == guildId && x.PlayerId == heir)
                    .ExecuteUpdateAsync(x => x.SetProperty(m => m.RankPosition, (byte)1).SetProperty(m => m.IsLeader, true), token);
                await db.Guilds.Where(x => x.Id == guildId).ExecuteUpdateAsync(x => x.SetProperty(g => g.OwnerId, heir), token);
                LeadershipMoved.Add(guildId);
            }
            else
            {
                var gone = await db.Guilds.Where(x => x.Id == guildId).Select(x => new { x.Gold, x.OwnerId }).SingleAsync(token);
                if (gone.Gold > 0)
                {
                    db.GuildMoneyMoves.Add(new GuildMoneyMove { Id = Guid.NewGuid(), GuildId = guildId, PlayerId = gone.OwnerId, Amount = -(long)gone.Gold, At = now });
                    guildYang += gone.Gold;
                }

                await db.GuildNews.Where(x => x.GuildId == guildId).ExecuteDeleteAsync(token);
                await db.GuildMembers.Where(x => x.GuildId == guildId).ExecuteDeleteAsync(token);
                await db.GuildRanks.Where(x => x.GuildId == guildId).ExecuteDeleteAsync(token);
                await db.Guilds.Where(x => x.Id == guildId).ExecuteDeleteAsync(token);
            }
        }

        // what they held: one line each in the movement log, before it is gone
        foreach (var item in await db.Items.AsNoTracking().Where(x => ids.Contains(x.PlayerId)).Select(x => new { x.Id, x.ItemId, x.Count, x.PlayerId }).ToListAsync(token))
            db.ItemMovements.Add(new ItemMovement { At = now, Reason = (short)MoveReason.AccountDeleted, OperationId = operation, ItemId = item.Id, Vnum = item.ItemId, Count = item.Count, FromPlayerId = item.PlayerId });
        foreach (var item in await db.StorageItems.AsNoTracking().Where(x => x.AccountId == accountId).Select(x => new { x.Id, x.ItemId, x.Count }).ToListAsync(token))
            db.ItemMovements.Add(new ItemMovement { At = now, Reason = (short)MoveReason.AccountDeleted, OperationId = operation, ItemId = item.Id, Vnum = item.ItemId, Count = item.Count });
        foreach (var character in characters.Where(x => x.Gold != 0))
            db.YangMovements.Add(new YangMovement { At = now, Reason = (short)MoveReason.AccountDeleted, OperationId = operation, PlayerId = character.Id, Delta = -(long)character.Gold, BalanceAfter = 0 });
        // what was on the market: the items of the listings and of the box, and the yang of the balance 
        foreach (var row in await onTheMarket.Where(x => x.HeldBy == hold).AsNoTracking().Select(x => new { x.ItemId, x.Vnum, x.Count, x.SellerPlayerId, x.State }).ToListAsync(token))
            db.ItemMovements.Add(new ItemMovement
            {
                At = now, Reason = (short)MoveReason.AccountDeleted, OperationId = operation, ItemId = row.ItemId, Vnum = row.Vnum, Count = row.Count,
                FromPlayerId = row.State == MarketState.Box ? null : row.SellerPlayerId,
            });
        if (await db.MarketBalances.AnyAsync(x => x.AccountId == accountId && x.Frozen, token))
        {
            await transaction.RollbackAsync(token); // the staff holds the balance for a review
            await db.MarketListings.Where(x => x.HeldBy == hold).ExecuteUpdateAsync(s => s
                .SetProperty(x => x.State, x => x.State == MarketState.Held ? MarketState.Open : x.State)
                .SetProperty(x => x.HeldBy, (Guid?)null).SetProperty(x => x.HeldUntil, (DateTime?)null), token);
            return GameErasure.Staff;
        }

        var marketYang = await db.MarketBalances.Where(x => x.AccountId == accountId).SumAsync(x => (long?)x.Yang, token) ?? 0;
        marketYang += await db.MarketTakes.Where(x => x.AccountId == accountId).SumAsync(x => (long?)x.Yang, token) ?? 0; // a take that ran out
        if (marketYang != 0) // the line is always written: without a character left it names player 0, so no yang leaves the count unrecorded
            db.YangMovements.Add(new YangMovement { At = now, Reason = (short)MoveReason.AccountDeleted, OperationId = operation, PlayerId = ids.Count > 0 ? ids.Min() : 0, Delta = -marketYang, BalanceAfter = 0 });
        foreach (var character in characters)
            db.PendingNameScrubs.Add(new PendingNameScrub { Id = Guid.NewGuid(), Name = character.Name, CreatedAt = now }); // finished after the commit, from this table
        // the names these characters had before go from the logs too, and with them the lines of the changes
        foreach (var old in await db.PlayerNameChanges.Where(x => x.AccountId == accountId).Select(x => x.OldName).ToListAsync(token))
            db.PendingNameScrubs.Add(new PendingNameScrub { Id = Guid.NewGuid(), Name = old, CreatedAt = now });
        await db.PlayerNameChanges.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(token);
        await MarriageRefund.OweThoseLeftAsync(db, ids, token); // the other of a booked wedding is not left with nothing
        await db.SaveChangesAsync(token);

        // the market: the name of the seller goes from what stays with others (a box of a buyer), and what the account owned goes
        await db.MarketListings.Where(x => x.SellerAccountId == accountId).ExecuteUpdateAsync(x => x.SetProperty(l => l.SellerName, ""), token);
        await db.MarketListings.Where(x => x.HolderAccountId == accountId).ExecuteUpdateAsync(x => x.SetProperty(l => l.HolderAccountId, (Guid?)null), token); // an old hold
        // only the rows that are still held by this erasure: a slow one never deletes a row that somebody took after the hold ran out; if the
        // count is not the one counted, nothing of the erasure is kept and the next run asks again
        if (await onTheMarket.Where(x => x.HeldBy == hold).ExecuteDeleteAsync(token) != heldRows)
        {
            await transaction.RollbackAsync(token);
            await db.MarketListings.Where(x => x.HeldBy == hold).ExecuteUpdateAsync(s => s
                .SetProperty(x => x.State, x => x.State == MarketState.Held ? MarketState.Open : x.State)
                .SetProperty(x => x.HeldBy, (Guid?)null).SetProperty(x => x.HeldUntil, (DateTime?)null), token);
            return GameErasure.Waiting;
        }

        await db.MarketBalances.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(token);
        await db.MarketTakes.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(token);
        await db.GuildNews.Where(x => ids.Contains(x.PlayerId)).ExecuteDeleteAsync(token);
        await db.GuildMembers.Where(x => ids.Contains(x.PlayerId)).ExecuteDeleteAsync(token);
        await db.PlayerFriends.Where(x => ids.Contains(x.PlayerId) || ids.Contains(x.FriendId)).ExecuteDeleteAsync(token);
        await db.Marriages.Where(x => ids.Contains(x.LowPlayerId) || ids.Contains(x.HighPlayerId)).ExecuteDeleteAsync(token); // the pair goes with either of them
        await db.Items.Where(x => ids.Contains(x.PlayerId)).ExecuteDeleteAsync(token);
        await db.PlayerSkills.Where(x => ids.Contains(x.PlayerId)).ExecuteDeleteAsync(token); // no foreign key: not removed with the player
        await db.StorageItems.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(token);
        await db.AccountStorages.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(token);
        await db.DeletedPlayers.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(token);
        await db.Players.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(token); // the rest (shortcuts, affects, quests) goes with them
        await transaction.CommitAsync(token);
        committed = true;
        if (guildYang > 0) EconomyMeter.Yang(MoveReason.GuildRemoved, -guildYang);
        }
        catch (Exception) when (!committed)
        {
            // any road out before the commit (a database error, a cancelled token, a check that threw) lets go of the hold: the rows would stay held for the whole hold time
            try
            {
                await ReleaseHoldAsync(CancellationToken.None);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger?.LogWarning("Letting go of the market hold failed ({Error}); it ends by time", e.GetType().Name);
            }

            throw;
        }

        // the names, outside the transaction (it stays short). The erasure is done: a failure here is logged and the names wait for the next run
        try
        {
            await ScrubPendingAsync(token);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger?.LogWarning("Taking the names out of the staff logs failed ({Error}); they wait for the next run", e.GetType().Name);
        }

        return GameErasure.Done;
    }
}

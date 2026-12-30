using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;

namespace Pallasite.Game.GuildWars;

/// <summary>A war as the database has it, with the names of its guilds</summary>
internal sealed record StoredWar(
    uint Id, uint GuildA, uint GuildB, string NameA, string NameB, uint DeclaredBy, byte Type, GuildWarStatus Status,
    DateTime ExpiresAt, DateTime? StartsAt, DateTime? EndsAt, DateTime? EndedAt, int ScoreA, int ScoreB, uint OwnerA = 0,
    uint OwnerB = 0, int KillsA = 0, int KillsB = 0);

/// <summary>How a war ended and what it did to the ladder (what the end wrote, read back for the texts)</summary>
internal sealed record WarEnd(uint? Winner, int Gain, int Loss, int WinnerPoints, int LoserPoints);

internal enum AcceptResult
{
    /// <summary>The war is waiting to start now</summary>
    Done,

    /// <summary>Not declared any more: gone, or answered by another core</summary>
    Gone,

    /// <summary>One of the two guilds has another war that waits or runs</summary>
    GuildBusy
}

/// <summary>
/// The database side of the guild wars. Every call is awaited off the tick (the continuation comes back to it) and uses
/// its own scope, so a call never shares a context with a packet handler. Every change of a war's state is a
/// conditional update (the row must be in the state the change leaves), so of two processes doing the same change
/// exactly one wins. Every flow that takes the rows of two guilds takes them lower id first, so no two of them wait for each
/// other.
/// </summary>
internal sealed class GuildWarStore(IServiceScopeFactory scopes)
{
    /// <summary>Every war that is not over (declared, waiting or running)</summary>
    public async Task<StoredWar[]> LoadAsync(CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        return await db.GuildWars.AsNoTracking().Where(x => x.Status < GuildWarStatus.Ended)
            .Select(x => new StoredWar(x.Id, x.GuildAId, x.GuildBId, x.GuildA.Name, x.GuildB.Name, x.DeclaredBy, x.Type,
                x.Status, x.ExpiresAt, x.StartsAt, x.EndsAt, x.EndedAt, x.ScoreA, x.ScoreB, x.GuildA.OwnerId, x.GuildB.OwnerId,
                x.KillsA, x.KillsB))
            .ToArrayAsync(token);
    }

    /// <summary>One war as the database has it now (what a message from the cache is checked against), or <c>null</c></summary>
    public async Task<StoredWar?> GetAsync(uint id, CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        return await db.GuildWars.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new StoredWar(x.Id, x.GuildAId, x.GuildBId, x.GuildA.Name, x.GuildB.Name, x.DeclaredBy, x.Type,
                x.Status, x.ExpiresAt, x.StartsAt, x.EndsAt, x.EndedAt, x.ScoreA, x.ScoreB, x.GuildA.OwnerId, x.GuildB.OwnerId,
                x.KillsA, x.KillsB))
            .FirstOrDefaultAsync(token);
    }

    /// <summary>
    /// When the two guilds may declare to each other again: the end of their last war, or of a declaration that did not
    /// become one, plus the wait. <c>null</c> if they have neither. Read from the rows, so a restart does not forget it.
    /// </summary>
    public async Task<DateTime?> LastOverAsync(uint first, uint second, CancellationToken token = default)
    {
        var (a, b) = first < second ? (first, second) : (second, first);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        return await db.GuildWars.AsNoTracking()
            // the wait is the field war's alone: a war on a map of its own makes nobody wait
            .Where(x => x.GuildAId == a && x.GuildBId == b && x.Type == 0 && x.Status >= GuildWarStatus.Ended)
            .Select(x => x.EndedAt).MaxAsync(token);
    }

    /// <summary>What <see cref="DeclareAsync"/> answers when the guild asked has as many declarations waiting as it may</summary>
    public const uint AskedTooMuch = uint.MaxValue;

    /// <summary>
    /// Writes a declaration; <see cref="AskedTooMuch"/>, counted with the write; 0 if the two guilds have a war that is not over already, or one of them is gone. Rows of
    /// declarations that did not become a war are dropped once the wait they started is over.
    /// </summary>
    public async Task<uint> DeclareAsync(uint first, uint second, uint declaredBy, byte type, DateTime now, DateTime expires,
        TimeSpan wait, int mostAsked = int.MaxValue, CancellationToken token = default)
    {
        var (a, b) = first < second ? (first, second) : (second, first);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        // before the transaction: the old rows need no guild's row, and are not waited for while one is held
        var old = now - wait;
        await db.GuildWars.Where(x => x.Status == GuildWarStatus.Dropped && x.EndedAt <= old).ExecuteDeleteAsync(token);
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        // the two guilds' rows, lowest id first as an accept takes them: of two declarations that ask one guild, the second
        // counts what the first wrote
        await Guild.LockAsync(db, a, token);
        await Guild.LockAsync(db, b, token);
        if (await db.Guilds.CountAsync(x => x.Id == a || x.Id == b, token) != 2 ||
            await db.GuildWars.AnyAsync(x => x.GuildAId == a && x.GuildBId == b && x.Status < GuildWarStatus.Ended, token))
        {
            return 0;
        }

        var asked = declaredBy == a ? b : a;
        if (await db.GuildWars.CountAsync(x => x.Status == GuildWarStatus.Declared && x.DeclaredBy != asked &&
                                              (x.GuildAId == asked || x.GuildBId == asked) && x.ExpiresAt > now, token) >= mostAsked)
        {
            return AskedTooMuch;
        }

        var war = new GuildWar
        {
            GuildAId = a, GuildBId = b, DeclaredBy = declaredBy, Type = type, Status = GuildWarStatus.Declared,
            DeclaredAt = now, ExpiresAt = expires
        };
#pragma warning disable VSTHRD103 // EF's Add has no async version worth using
        db.GuildWars.Add(war);
#pragma warning restore VSTHRD103
        await db.SaveChangesAsync(token);
        await transaction.CommitAsync(token);
        return war.Id;
    }

    /// <summary>
    /// Declared to waiting. A guild is in one war that waits or runs at a time, and the database keeps it: the
    /// transaction first takes the two guilds' rows (lowest id first, so two accepts cannot wait for each other), so
    /// of two accepts that name the same guild the second reads what the first wrote.
    /// </summary>
    public async Task<AcceptResult> AcceptAsync(uint id, DateTime startsAt, DateTime endsAt, CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var war = await db.GuildWars.AsNoTracking().Where(x => x.Id == id && x.Status == GuildWarStatus.Declared)
            .Select(x => new { x.GuildAId, x.GuildBId }).FirstOrDefaultAsync(token);
        if (war is null) return AcceptResult.Gone;

        await using var transaction = await db.Database.BeginTransactionAsync(token);
        foreach (var guild in new[] { war.GuildAId, war.GuildBId }.Order())
        {
            await Guild.LockAsync(db, guild, token);
        }

        if (await db.GuildWars.AnyAsync(x => x.Id != id && (x.Status == GuildWarStatus.Waiting || x.Status == GuildWarStatus.OnWar) &&
                                              (x.GuildAId == war.GuildAId || x.GuildBId == war.GuildAId ||
                                               x.GuildAId == war.GuildBId || x.GuildBId == war.GuildBId), token))
        {
            return AcceptResult.GuildBusy;
        }

        var changed = await db.GuildWars.Where(x => x.Id == id && x.Status == GuildWarStatus.Declared)
            .ExecuteUpdateAsync(x => x.SetProperty(w => w.Status, GuildWarStatus.Waiting)
                .SetProperty(w => w.StartsAt, startsAt).SetProperty(w => w.EndsAt, endsAt), token);
        if (changed != 1) return AcceptResult.Gone;

        await transaction.CommitAsync(token);
        return AcceptResult.Done;
    }

    /// <summary>
    /// The state of a war now, or <c>null</c> if it is gone (what another core did to it). An ended one comes with its result; the points are the
    /// ladder's as they are now
    /// </summary>
    public async Task<(GuildWarStatus Status, int ScoreA, int ScoreB, uint Winner, int WinnerPoints, int LoserPoints)?> StateAsync(uint id,
        CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var row = await db.GuildWars.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.Status, x.ScoreA, x.ScoreB, x.GuildAId, x.GuildBId, x.WinnerId }).FirstOrDefaultAsync(token);
        if (row is null) return null;

        var (winnerPoints, loserPoints) = (0, 0);
        if (row.WinnerId is { } winner)
        {
            var loser = winner == row.GuildAId ? row.GuildBId : row.GuildAId;
            winnerPoints = await db.Guilds.Where(x => x.Id == winner).Select(x => x.LadderPoints).FirstOrDefaultAsync(token);
            loserPoints = await db.Guilds.Where(x => x.Id == loser).Select(x => x.LadderPoints).FirstOrDefaultAsync(token);
        }

        return (row.Status, row.ScoreA, row.ScoreB, row.WinnerId ?? 0, winnerPoints, loserPoints);
    }

    /// <summary>Waiting to running; <c>false</c> if the war is gone</summary>
    public async Task<bool> StartAsync(uint id, CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        return await db.GuildWars.Where(x => x.Id == id && x.Status == GuildWarStatus.Waiting)
            .ExecuteUpdateAsync(x => x.SetProperty(w => w.Status, GuildWarStatus.OnWar), token) == 1;
    }

    /// <summary>The process that serves the war's map still runs it; <c>false</c> when the war runs no more (others ended it)</summary>
    public async Task<bool> TouchHostAsync(uint id, DateTime now, CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        return await db.GuildWars.Where(x => x.Id == id && x.Status == GuildWarStatus.OnWar)
            .ExecuteUpdateAsync(x => x.SetProperty(w => w.HostSeenAt, now), token) == 1;
    }

    /// <summary>A war that still waits is dropped; <c>false</c> when it waits no more</summary>
    public async Task<bool> DropWaitingAsync(uint id, DateTime now, CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        return await db.GuildWars.Where(x => x.Id == id && x.Status == GuildWarStatus.Waiting)
            .ExecuteUpdateAsync(x => x.SetProperty(w => w.Status, GuildWarStatus.Dropped).SetProperty(w => w.EndedAt, now), token) == 1;
    }

    /// <summary>A war that did not happen (refused, run out, cancelled): kept as dropped, so the pair waits before declaring again</summary>
    public async Task DropAsync(uint id, DateTime now, CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await db.GuildWars.Where(x => x.Id == id && x.Status < GuildWarStatus.Ended)
            .ExecuteUpdateAsync(x => x.SetProperty(w => w.Status, GuildWarStatus.Dropped).SetProperty(w => w.EndedAt, now), token);
    }

    public async Task SaveScoresAsync(uint id, int scoreA, int scoreB, int killsA, int killsB, CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await db.GuildWars.Where(x => x.Id == id && x.Status == GuildWarStatus.OnWar)
            .ExecuteUpdateAsync(x => x.SetProperty(w => w.ScoreA, scoreA).SetProperty(w => w.ScoreB, scoreB)
                .SetProperty(w => w.KillsA, killsA).SetProperty(w => w.KillsB, killsB), token);
    }

    /// <summary>
    /// Ends a running war in one transaction. The first statement marks the war ended with its result and goes on only if
    /// one row changed, so of two processes ending the same war one writes the result and the other gets <c>null</c> and
    /// writes nothing. The ladder points and the win, draw and loss counts of both guilds then change as relative
    /// updates in the same transaction. The ladder moves only when the winner made <paramref name="minKills"/> kills of
    /// different victims; the war counts as won either way.
    /// </summary>
    public async Task<WarEnd?> EndAsync(uint id, int scoreA, int scoreB, int killsA, int killsB, int minKills, DateTime now,
        TimeSpan repeatWindow, int? outcome = null, DateTime? lostBefore = null, CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var changed = await db.GuildWars.Where(x => x.Id == id && x.Status == GuildWarStatus.OnWar &&
                                                    (lostBefore == null || (x.HostSeenAt ?? x.StartsAt) < lostBefore))
            .ExecuteUpdateAsync(x => x.SetProperty(w => w.Status, GuildWarStatus.Ended).SetProperty(w => w.EndedAt, now)
                .SetProperty(w => w.ScoreA, scoreA).SetProperty(w => w.ScoreB, scoreB)
                .SetProperty(w => w.KillsA, killsA).SetProperty(w => w.KillsB, killsB), token);
        if (changed != 1) return null; // the transaction is never committed: nothing was written

        var war = await db.GuildWars.AsNoTracking().FirstAsync(x => x.Id == id, token);
        await Guild.LockAsync(db, Math.Min(war.GuildAId, war.GuildBId), token); // whoever won, lower id first
        await Guild.LockAsync(db, Math.Max(war.GuildAId, war.GuildBId), token);
        var result = outcome ?? LadderRules.Outcome(scoreA, scoreB);
        uint? winner = result == 0 ? null : result > 0 ? war.GuildAId : war.GuildBId;
        var (gain, loss) = (0, 0);
        if (winner is { } won)
        {
            var lost = won == war.GuildAId ? war.GuildBId : war.GuildAId;
            if (LadderRules.Moves(won == war.GuildAId ? killsA : killsB, minKills))
            {
                var since = now - repeatWindow;
                var repeated = await db.GuildWars.AnyAsync(x => x.Id != id && x.Status == GuildWarStatus.Ended &&
                                                               x.GuildAId == war.GuildAId && x.GuildBId == war.GuildBId &&
                                                               x.EndedAt >= since, token);
                var lostPoints = await db.Guilds.Where(x => x.Id == lost).Select(x => x.LadderPoints).FirstAsync(token);
                (gain, loss) = LadderRules.Points(lostPoints, repeated);
            }

            await db.Guilds.Where(x => x.Id == won)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.LadderPoints, g => g.LadderPoints + gain)
                    .SetProperty(g => g.Wins, g => g.Wins + 1), token);
            await db.Guilds.Where(x => x.Id == lost)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.LadderPoints, g => g.LadderPoints > loss ? g.LadderPoints - loss : 0)
                    .SetProperty(g => g.Losses, g => g.Losses + 1), token);
        }
        else
        {
            await db.Guilds.Where(x => x.Id == war.GuildAId || x.Id == war.GuildBId)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.Draws, g => g.Draws + 1), token);
        }

        await db.GuildWars.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(w => w.WinnerId, winner), token);
        var (winnerPoints, loserPoints) = (0, 0);
        if (winner is { } w)
        {
            var other = w == war.GuildAId ? war.GuildBId : war.GuildAId;
            winnerPoints = await db.Guilds.Where(x => x.Id == w).Select(x => x.LadderPoints).FirstAsync(token);
            loserPoints = await db.Guilds.Where(x => x.Id == other).Select(x => x.LadderPoints).FirstAsync(token);
        }

        await transaction.CommitAsync(token);
        return new WarEnd(winner, gain, loss, winnerPoints, loserPoints);
    }
}

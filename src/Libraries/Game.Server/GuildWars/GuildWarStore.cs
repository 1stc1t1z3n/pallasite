using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;

namespace Pallasite.Game.GuildWars;

/// <summary>A war as the database has it, with the names of its guilds</summary>
internal sealed record StoredWar(
    uint Id, uint GuildA, uint GuildB, string NameA, string NameB, uint DeclaredBy, byte Type, GuildWarStatus Status,
    DateTime ExpiresAt, DateTime? StartsAt, DateTime? EndsAt, DateTime? EndedAt, int ScoreA, int ScoreB, uint OwnerA = 0,
    uint OwnerB = 0);

/// <summary>How a war ended and what it did to the ladder (what the end wrote, read back for the texts)</summary>
internal sealed record WarEnd(uint? Winner, int Gain, int Loss, int WinnerPoints, int LoserPoints);

/// <summary>
/// The database side of the guild wars. Every call is awaited off the tick (the continuation comes back to it) and uses
/// its own scope, so a call never shares a context with a packet handler.
/// </summary>
internal sealed class GuildWarStore(IServiceScopeFactory scopes)
{
    /// <summary>Every war that is not ended</summary>
    public async Task<StoredWar[]> LoadAsync(CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        return await db.GuildWars.AsNoTracking()
            .Where(x => x.Status != GuildWarStatus.Ended)
            .Select(x => new StoredWar(x.Id, x.GuildAId, x.GuildBId, x.GuildA.Name, x.GuildB.Name, x.DeclaredBy, x.Type,
                x.Status, x.ExpiresAt, x.StartsAt, x.EndsAt, x.EndedAt, x.ScoreA, x.ScoreB, x.GuildA.OwnerId, x.GuildB.OwnerId))
            .ToArrayAsync(token);
    }

    /// <summary>Writes a declaration; 0 if the two guilds have a war that is not ended already, or one of them is gone</summary>
    public async Task<uint> DeclareAsync(uint first, uint second, uint declaredBy, byte type, DateTime now, DateTime expires,
        CancellationToken token = default)
    {
        var (a, b) = first < second ? (first, second) : (second, first);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        if (await db.Guilds.CountAsync(x => x.Id == a || x.Id == b, token) != 2 ||
            await db.GuildWars.AnyAsync(x => x.GuildAId == a && x.GuildBId == b && x.Status != GuildWarStatus.Ended, token))
        {
            return 0;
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

    /// <summary>Declared to waiting; <c>false</c> if the war is not declared any more (gone, or answered by another core)</summary>
    public async Task<bool> AcceptAsync(uint id, DateTime startsAt, DateTime endsAt, CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        return await db.GuildWars.Where(x => x.Id == id && x.Status == GuildWarStatus.Declared)
            .ExecuteUpdateAsync(x => x.SetProperty(w => w.Status, GuildWarStatus.Waiting)
                .SetProperty(w => w.StartsAt, startsAt).SetProperty(w => w.EndsAt, endsAt), token) == 1;
    }

    /// <summary>The state of a war now, or <c>null</c> if it is gone (what another core did to it)</summary>
    public async Task<(GuildWarStatus Status, int ScoreA, int ScoreB)?> StateAsync(uint id, CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var row = await db.GuildWars.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Status, x.ScoreA, x.ScoreB })
            .FirstOrDefaultAsync(token);
        return row is null ? null : (row.Status, row.ScoreA, row.ScoreB);
    }

    /// <summary>Waiting to running; <c>false</c> if the war is gone</summary>
    public async Task<bool> StartAsync(uint id, CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        return await db.GuildWars.Where(x => x.Id == id && x.Status == GuildWarStatus.Waiting)
            .ExecuteUpdateAsync(x => x.SetProperty(w => w.Status, GuildWarStatus.OnWar), token) == 1;
    }

    /// <summary>Drops a war that did not happen (refused, run out, cancelled)</summary>
    public async Task DeleteAsync(uint id, CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await db.GuildWars.Where(x => x.Id == id && x.Status != GuildWarStatus.Ended).ExecuteDeleteAsync(token);
    }

    public async Task SaveScoresAsync(uint id, int scoreA, int scoreB, CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await db.GuildWars.Where(x => x.Id == id && x.Status == GuildWarStatus.OnWar)
            .ExecuteUpdateAsync(x => x.SetProperty(w => w.ScoreA, scoreA).SetProperty(w => w.ScoreB, scoreB), token);
    }

    /// <summary>
    /// Ends a running war in one transaction: the war is marked ended with its result, and the ladder points and the
    /// win, draw and loss counts of both guilds change. <c>null</c> if the war is not running (gone, or ended by
    /// another core): nothing is written then.
    /// </summary>
    public async Task<WarEnd?> EndAsync(uint id, int scoreA, int scoreB, DateTime now, TimeSpan repeatWindow,
        CancellationToken token = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var war = await db.GuildWars.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Status == GuildWarStatus.OnWar, token);
        if (war is null) return null;

        var result = LadderRules.Result(scoreA, scoreB);
        uint? winner = result == 0 ? null : result > 0 ? war.GuildAId : war.GuildBId;
        var (gain, loss, winnerPoints, loserPoints) = (0, 0, 0, 0);
        if (winner is { } won)
        {
            var lost = won == war.GuildAId ? war.GuildBId : war.GuildAId;
            var since = now - repeatWindow;
            var repeated = await db.GuildWars.AnyAsync(x => x.Id != id && x.Status == GuildWarStatus.Ended &&
                                                           x.GuildAId == war.GuildAId && x.GuildBId == war.GuildBId &&
                                                           x.EndedAt >= since, token);
            var points = await db.Guilds.Where(x => x.Id == won || x.Id == lost).Select(x => new { x.Id, x.LadderPoints })
                .ToDictionaryAsync(x => x.Id, x => x.LadderPoints, token);
            (gain, loss) = LadderRules.Points(points[lost], repeated);
            (winnerPoints, loserPoints) = (points[won] + gain, LadderRules.Lose(points[lost], loss));
            await db.Guilds.Where(x => x.Id == won)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.LadderPoints, winnerPoints).SetProperty(g => g.Wins, g => g.Wins + 1), token);
            await db.Guilds.Where(x => x.Id == lost)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.LadderPoints, loserPoints).SetProperty(g => g.Losses, g => g.Losses + 1), token);
        }
        else
        {
            await db.Guilds.Where(x => x.Id == war.GuildAId || x.Id == war.GuildBId)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.Draws, g => g.Draws + 1), token);
        }

        await db.GuildWars.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(w => w.Status, GuildWarStatus.Ended)
            .SetProperty(w => w.EndedAt, now).SetProperty(w => w.ScoreA, scoreA).SetProperty(w => w.ScoreB, scoreB)
            .SetProperty(w => w.WinnerId, winner), token);
        await transaction.CommitAsync(token);
        return new WarEnd(winner, gain, loss, winnerPoints, loserPoints);
    }
}

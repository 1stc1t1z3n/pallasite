using Microsoft.EntityFrameworkCore;

namespace Pallasite.Game.Persistence;

/// <summary>Reads the flags of the server (QM-09). Writing goes through <see cref="WriteBehindQueue.AddFlag"/>.</summary>
public interface IGameFlagRepository
{
    Task<Dictionary<string, long>> GetAllAsync(CancellationToken token = default);
}

public sealed class GameFlagRepository(GameDbContext db) : IGameFlagRepository
{
    public async Task<Dictionary<string, long>> GetAllAsync(CancellationToken token = default) =>
        await db.GameFlags.AsNoTracking().ToDictionaryAsync(x => x.Name, x => x.Value, token);
}

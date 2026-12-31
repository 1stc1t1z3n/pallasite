using Microsoft.EntityFrameworkCore;

namespace Pallasite.Game.Persistence;

/// <summary>
/// The guild's spirit (docs/design/guilds/guilds.md): the most a guild keeps is <see cref="Max"/> of its level, a spirit never written (null) is full, and every
/// change is one conditional update of the row. The maximum is written once here, as <see cref="Base"/> and <see cref="PerLevel"/>, for the C# side and
/// for the updates alike; a test reads both at levels 1 and 20.
/// </summary>
public static class GuildSpirit
{
    public const int Base = 400;
    public const int PerLevel = 100;

    /// <summary>The most spirit a guild of that level keeps: 400 + 100 x (level - 1)</summary>
    public static int Max(int guildLevel) => Base + PerLevel * (Math.Max(1, guildLevel) - 1);

    /// <summary>Takes <paramref name="cost"/> only while the guild has that much; false when it has less (nothing changed)</summary>
    public static async Task<bool> SpendAsync(GameDbContext db, uint guildId, int cost, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (cost <= 0) return true;
        return await db.Guilds
            .Where(g => g.Id == guildId && (g.Spirit ?? Base + PerLevel * (g.Level - 1)) >= cost)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.Spirit, g => (g.Spirit ?? Base + PerLevel * (g.Level - 1)) - cost), token) == 1;
    }

    /// <summary>Adds <paramref name="add"/> only while it fits in the maximum; false when it does not (nothing changed)</summary>
    public static async Task<bool> FillAsync(GameDbContext db, uint guildId, int add, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        return add > 0 && await db.Guilds
            .Where(g => g.Id == guildId && (g.Spirit ?? Base + PerLevel * (g.Level - 1)) + add <= Base + PerLevel * (g.Level - 1))
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.Spirit, g => (g.Spirit ?? Base + PerLevel * (g.Level - 1)) + add), token) == 1;
    }

    /// <summary>Gives back spirit a cast took and did not use, never above the maximum</summary>
    public static async Task GiveBackAsync(GameDbContext db, uint guildId, int cost, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (cost <= 0) return;
        await db.Guilds.Where(g => g.Id == guildId && g.Spirit != null)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.Spirit,
                g => g.Spirit + cost > Base + PerLevel * (g.Level - 1) ? (int?)(Base + PerLevel * (g.Level - 1)) : g.Spirit + cost), token);
    }
}

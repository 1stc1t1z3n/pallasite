using Microsoft.EntityFrameworkCore;
using Pallasite.API.Game.Guild;

namespace Pallasite.Game.Persistence;

/// <summary>
/// An experience donation of a member (<c>WriteBehindQueue.DonateGuildExperienceAsync</c>). <paramref name="SpentBefore"/> is what the member had spent
/// when it was decided; <paramref name="Absorb"/> says what a guild of a level and an experience becomes with an amount, and how much of it fits. It runs on
/// the writer's thread, so it reads only what does not change.
/// </summary>
public sealed record GuildDonation(uint GuildId, uint Amount, uint SpentBefore,
    Func<byte, uint, uint, (byte Level, uint Experience, uint Used)> Absorb);

/// <summary>The guild's level and experience (docs/design/guilds.md). The callers hold the lock of the guild's row in a transaction</summary>
public static class GuildExperience
{
    /// <summary>
    /// The whole donation or nothing: false when the donor is not a member or the guild cannot take all of it (nothing changed then). One that an
    /// earlier attempt of the same write already made is not made twice
    /// </summary>
    public static async Task<bool> DonateAsync(GameDbContext db, uint playerId, GuildDonation donation, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(donation);
        var id = donation.GuildId;
        await db.Guilds.Where(x => x.Id == id)
            .ExecuteUpdateAsync(x => x.SetProperty(g => g.LadderPoints, g => g.LadderPoints), token); // the guild row's lock
        var spent = await db.GuildMembers.Where(x => x.GuildId == id && x.PlayerId == playerId)
            .Select(x => (uint?)x.SpentExperience).FirstOrDefaultAsync(token);
        if (spent is null) return false;
        if (spent == donation.SpentBefore + donation.Amount) return true;
        var guild = await db.Guilds.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.Level, x.Experience }).FirstAsync(token);
        var (level, experience, used) = donation.Absorb(guild.Level, guild.Experience, donation.Amount);
        if (used != donation.Amount) return false;
        await ApplyAsync(db, id, playerId, used, guild.Level, level, experience, token);
        return true;
    }

    /// <summary>Writes what a member's experience made of the guild</summary>
    public static async Task ApplyAsync(GameDbContext db, uint guildId, uint playerId, uint used, byte levelBefore, byte level,
        uint experience, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        await db.GuildMembers.Where(x => x.GuildId == guildId && x.PlayerId == playerId)
            .ExecuteUpdateAsync(x => x.SetProperty(m => m.SpentExperience, m => m.SpentExperience + used), token);
        await db.Guilds.Where(x => x.Id == guildId).ExecuteUpdateAsync(x => x
            .SetProperty(g => g.Level, level)
            .SetProperty(g => g.Experience, experience)
            .SetProperty(g => g.MaxMemberCount, GuildConstants.MaxMembers(level)), token); // written for an older build, never read
        // a level gained fills the spirit completely (null is full)
        if (level != levelBefore)
        {
            await db.Guilds.Where(x => x.Id == guildId).ExecuteUpdateAsync(x => x.SetProperty(g => g.Spirit, (int?)null), token);
        }
    }
}

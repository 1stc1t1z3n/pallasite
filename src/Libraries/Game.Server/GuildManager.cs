using System.Collections.Concurrent;
using System.Collections.Immutable;
using EnumsNET;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Guild;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.Persistence.Extensions;
using GuildMember = Pallasite.Game.Persistence.Entities.Guilds.GuildMember;

namespace Pallasite.Game;

public class GuildManager : IGuildManager
{
    private readonly GameDbContext _db;
    private readonly IGuildExperienceManager _experienceManager;
    private readonly TimeProvider _time;
    private readonly GuildOptions _options;
    // static: GuildManager is scoped (one instance per packet), invites must outlive the scope. One per guild and
    // invitee, as the original's map in each guild: two guilds may invite the same player.
    // ponytail: an unanswered invite stays until that guild invites that player again; prune if it ever shows
    private static readonly ConcurrentDictionary<(uint InviteeId, uint GuildId), (uint InviterId, DateTimeOffset Expiry)>
        _pendingInvites = new();

    public GuildManager(GameDbContext db, IGuildExperienceManager experienceManager, TimeProvider time,
        IOptions<GameOptions> options)
    {
        _db = db;
        _experienceManager = experienceManager;
        _time = time;
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value.Guild;
    }

    private DateTime Now => _time.GetUtcNow().UtcDateTime;

    public async Task<GuildData?> GetGuildByNameAsync(string name, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(name);
        var lower = name.ToLowerInvariant(); // one form per name in every provider (SQLite and Postgres compare cases)
        return await _db.Guilds
#pragma warning disable CA1862 // EF translates ToLower to LOWER(); a StringComparison has no SQL translation
            .Where(x => x.Name.ToLower() == lower)
#pragma warning restore CA1862
            .SelectData()
            .FirstOrDefaultAsync(token);
    }

    public async Task<GuildData?> GetGuildByIdAsync(uint id, CancellationToken token)
    {
        return await _db.Guilds
            .Where(x => x.Id == id)
            .SelectData()
            .FirstOrDefaultAsync(token);
    }

    public async Task<GuildData?> GetGuildForPlayerAsync(uint playerId, CancellationToken token = default)
    {
        return await _db.Guilds
            .Where(x => x.Members.Any(m => m.PlayerId == playerId))
            .SelectData()
            .FirstOrDefaultAsync(token);
    }

    public Task<GuildData> CreateGuildAsync(string name, uint leaderId, CancellationToken token = default) =>
        AddGuildAsync(name, leaderId, withLeader: true, Language.En, token);

    public Task<GuildData> CreateGuildAsync(string name, uint leaderId, Language language, CancellationToken token = default) =>
        AddGuildAsync(name, leaderId, withLeader: true, language, token);

    public Task<GuildData> ReserveGuildAsync(string name, uint leaderId, CancellationToken token = default) =>
        ReserveGuildAsync(name, leaderId, Language.En, token);

    public async Task<GuildData> ReserveGuildAsync(string name, uint leaderId, Language language, CancellationToken token = default)
    {
        await PurgeEmptyGuildsAsync(token);
        var guild = await AddGuildAsync(name, leaderId, withLeader: false, language, token);
        WaitingFoundings.TryAdd(guild.Id, 0);
        return guild;
    }

    /// <summary>
    /// Guilds reserved in this process whose founding has not been decided yet: the clean-up never takes them, however
    /// long the database takes. A founding of another process is protected only by its age.
    /// </summary>
    internal static readonly ConcurrentDictionary<uint, byte> WaitingFoundings = new();

    /// <summary>Deletes the guilds with no member that are older than a founding can take (a crash left them)</summary>
    public async Task PurgeEmptyGuildsAsync(CancellationToken token = default)
    {
        var old = Now.AddMinutes(-PendingMinutes);
        var waiting = WaitingFoundings.Keys.ToList();
        await _db.Guilds.Where(x => x.CreatedAt < old && !x.Members.Any() && !waiting.Contains(x.Id))
            .ExecuteDeleteAsync(token);
    }

    // a reserved guild lives this long while its founder is being charged; seconds, in practice
    private const int PendingMinutes = 10;

    private async Task<GuildData> AddGuildAsync(string name, uint leaderId, bool withLeader, Language language, CancellationToken token)
    {
        var leaderRank = new GuildRank { Position = 1, Name = Texts.Guild.RankLeader.Format(language), Permissions = GuildRankPermissions.ALL };
        var guild = new Guild
        {
            Name = name,
            OwnerId = leaderId,
            Level = 1,
            LadderPoints = _options.LadderStart,
            CreatedAt = Now,
            UpdatedAt = Now,
            Members = withLeader
                ? new List<GuildMember> { new GuildMember { PlayerId = leaderId, IsLeader = true, Rank = leaderRank } }
                : new List<GuildMember>(),
            Ranks = Enumerable.Range(2, GuildConstants.RANKS_LENGTH - 1)
                .Select(rank => new GuildRank { Position = (byte)rank, Name = Texts.Guild.RankMember.Format(language) })
                .Prepend(leaderRank)
                .ToList(),
            MaxMemberCount = GuildConstants.MEMBERS_MAX_DEFAULT
        };
#pragma warning disable VSTHRD103 // use async overload - no because efcore
        _db.Guilds.Add(guild);
#pragma warning restore VSTHRD103
        try
        {
            await _db.SaveChangesAsync(token);
        }
        catch (DbUpdateException e) when (UniqueNames.Violates(e, UniqueNames.GUILD_INDEX))
        {
            // another create took the name (in any case) after the name check: the index refused this one
            // the guild, its ranks and its leader were not written: drop them, keep what the scope had loaded
            foreach (var entry in _db.ChangeTracker.Entries().Where(x => x.State == EntityState.Added).ToList())
            {
                entry.State = EntityState.Detached;
            }
            throw new NameInUseException($"The guild name {name} is in use", e);
        }

        if (withLeader)
        {
            await _db.Players
                .Where(x => x.Id == leaderId)
                .ExecuteUpdateAsync(setter => setter
                    .SetProperty(p => p.GuildId, guild.Id), token);
        }

        return new GuildData
        {
            Id = guild.Id,
            Name = name,
            Level = guild.Level,
            MaxMemberCount = guild.MaxMemberCount,
            OwnerId = leaderId
        };
    }

    public async Task<bool> CompleteFoundingAsync(uint guildId, uint leaderId, CancellationToken token = default)
    {
        // one transaction, tried again whole (and on a clean tracker) when the database rolls it back: a deadlock, a lock that ran out
        return await TransientFailures.TransactionAsync(_db, async () =>
        {
            if (!await _db.Guilds.AnyAsync(x => x.Id == guildId, token) ||
                await _db.GuildMembers.AnyAsync(x => x.PlayerId == leaderId, token))
            {
                return false;
            }

#pragma warning disable VSTHRD103 // use async overload - no because efcore
            _db.GuildMembers.Add(new GuildMember { GuildId = guildId, PlayerId = leaderId, RankPosition = 1, IsLeader = true });
#pragma warning restore VSTHRD103
            await _db.SaveChangesAsync(token);
            await _db.Players.Where(x => x.Id == leaderId)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.GuildId, guildId), token);
            return true;
        }, token);
    }

    public async Task AbandonGuildAsync(uint guildId, CancellationToken token = default)
    {
        WaitingFoundings.TryRemove(guildId, out _);
        await _db.Guilds.Where(x => x.Id == guildId && !x.Members.Any()).ExecuteDeleteAsync(token);
    }

    public async Task<uint> CreateNewsAsync(uint guildId, string message, uint playerId,
        CancellationToken token = default)
    {
        var guildNews = new GuildNews
        {
            Message = message, PlayerId = playerId, CreatedAt = DateTime.UtcNow, GuildId = guildId
        };
#pragma warning disable VSTHRD103 // use async overload - no because efcore
        _db.GuildNews.Add(guildNews);
#pragma warning restore VSTHRD103
        await _db.SaveChangesAsync(token);
        return guildNews.Id;
    }

    public async Task<bool> HasPermissionAsync(uint playerId, GuildRankPermissions perm,
        CancellationToken token = default)
    {
        var perms = await _db.GuildMembers
            .Where(x => x.PlayerId == playerId)
            .Select(x => x.Rank.Permissions)
            .FirstAsync(token);

        return perms.HasAnyFlags(perm);
    }

    public async Task<ImmutableArray<GuildNewsData>> GetGuildNewsAsync(uint guildId, CancellationToken token = default)
    {
        return
        [
            .. await _db.GuildNews
                .OrderByDescending(x => x.CreatedAt)
                .Where(x => x.GuildId == guildId)
                .Take(GuildConstants.MAX_NEWS_LOAD)
                .Select(x => new GuildNewsData(x.Id, x.Player.Name, x.Message))
                .ToArrayAsync(token)
        ];
    }

    public async Task<bool> DeleteNewsAsync(uint guildId, uint newsId, uint? authorId,
        CancellationToken token = default)
    {
        return await _db.GuildNews
            .Where(x => x.GuildId == guildId && x.Id == newsId && (authorId == null || x.PlayerId == authorId))
            .ExecuteDeleteAsync(token) == 1;
    }

    public Task<bool> IsLeaderAsync(uint playerId, CancellationToken token = default)
    {
        return _db.GuildMembers
            .Where(x => x.PlayerId == playerId && x.IsLeader)
            .AnyAsync(token);
    }

    public async Task<ImmutableArray<GuildRankData>> GetRanksAsync(uint guildId, CancellationToken token)
    {
        return
        [
            .. await _db.GuildRanks
                .Where(x => x.GuildId == guildId)
                .OrderBy(x => x.Position)
                .Take(GuildConstants.RANKS_LENGTH)
                .Select(x => new GuildRankData { Name = x.Name, Permissions = x.Permissions, Position = x.Position })
                .ToArrayAsync(token)
        ];
    }

    public async Task RenameRankAsync(uint guildId, byte position, string packetName, CancellationToken token)
    {
        await _db.GuildRanks
            .Where(x => x.GuildId == guildId && x.Position == position)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.Name, packetName), token);
    }

    public Task RemoveGuildAsync(uint guildId, CancellationToken token = default) => RemoveAsync(guildId, false, token);

    public Task<bool> TryDisbandGuildAsync(uint guildId, CancellationToken token = default) => RemoveAsync(guildId, true, token);

    public Task<bool> IsAtWarAsync(uint guildId, CancellationToken token = default) => _db.GuildWars.AnyAsync(
        x => (x.GuildAId == guildId || x.GuildBId == guildId) &&
             (x.Status == GuildWarStatus.Waiting || x.Status == GuildWarStatus.OnWar), token);

    private async Task<bool> RemoveAsync(uint guildId, bool unlessAtWar, CancellationToken token)
    {
        // one transaction, tried again whole (and on a clean tracker) when the database rolls it back: a deadlock, a lock that ran out
        return await TransientFailures.TransactionAsync(_db, async () =>
        {
            // one transaction: the penalties only count if the guild is really gone, and the other way round
            if (unlessAtWar) await LockGuildAsync(guildId, token);
            if (unlessAtWar && await IsAtWarAsync(guildId, token)) return false;
            var now = Now;
            await _db.Players
                .Where(x => x.Members.Any(m => m.GuildId == guildId))
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.GuildWithdrawnAt, now), token);
            await _db.Players
                .Where(x => x.GuildsToLead.Any(g => g.Id == guildId))
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.GuildDisbandedAt, now), token);
            await _db.Guilds
                .Where(x => x.Id == guildId)
                .ExecuteDeleteAsync(token);
            return true;
        }, token);
    }

    public async Task ChangePermissionAsync(uint guildId, byte position, GuildRankPermissions permissions,
        CancellationToken token = default)
    {
        await _db.GuildRanks
            .Where(x => x.GuildId == guildId && x.Position == position)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.Permissions, permissions), token);
    }

    public async Task<bool> AddMemberAsync(uint guildId, uint inviteeId, byte rank, CancellationToken token = default)
    {
        // one transaction, tried again whole (and on a clean tracker) when the database rolls it back: a deadlock, a lock that ran out
        return await TransientFailures.TransactionAsync(_db, async () =>
        {
            // The guild row is locked first (a no-op update), so a second accept waits here until the first commits and
            // then counts its member: the count and the insert are one unit on every provider (MySQL takes its snapshot at
            // the first read, after the lock; SQLite has one writer)
            await _db.Guilds.Where(x => x.Id == guildId)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.MaxMemberCount, g => g.MaxMemberCount), token);
            var max = await _db.Guilds.Where(x => x.Id == guildId).Select(x => (int?)x.MaxMemberCount)
                .FirstOrDefaultAsync(token);
            if (max is null || await _db.GuildMembers.CountAsync(x => x.GuildId == guildId, token) >= max) return false;

#pragma warning disable VSTHRD103 // use async overload - no because efcore
            _db.GuildMembers.Add(new GuildMember { PlayerId = inviteeId, GuildId = guildId, RankPosition = rank });
#pragma warning restore VSTHRD103
            await _db.SaveChangesAsync(token);
            await _db.Players.Where(x => x.Id == inviteeId).ExecuteUpdateAsync(x => x.SetProperty(p => p.GuildId, guildId), token);
            return true;
        }, token);
    }

    /// <summary>
    /// Takes the write lock of the guild row (a no-op update, as the accept of a war does for both guilds), so that a removal and an
    /// accept of a war on the same guild never run side by side, on this process or another: whoever takes the row first wins, and
    /// the other reads what it did. A guild never loses a member, or disbands, while a war is accepted or running.
    /// </summary>
    private Task<int> LockGuildAsync(uint guildId, CancellationToken token) =>
        _db.Guilds.Where(x => x.Id == guildId).ExecuteUpdateAsync(x => x.SetProperty(g => g.LadderPoints, g => g.LadderPoints), token);

    public async Task<bool> TryRemoveMemberAsync(uint guildId, uint playerId, CancellationToken token = default)
    {
        // one transaction, tried again whole (and on a clean tracker) when the database rolls it back: a deadlock, a lock that ran out
        return await TransientFailures.TransactionAsync(_db, async () =>
        {
            await LockGuildAsync(guildId, token); // the war's accept takes this row too: one of the two goes first, the other sees it
            if (await IsAtWarAsync(guildId, token)) return false;
            if (await _db.GuildMembers.Where(x => x.GuildId == guildId && x.PlayerId == playerId).ExecuteDeleteAsync(token) == 0) return false;
            var now = Now;
            await _db.Players.Where(x => x.Id == playerId)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.GuildWithdrawnAt, now).SetProperty(p => p.GuildId, (uint?)null), token);
            return true;
        }, token);
    }

    public async Task RemoveMemberAsync(uint playerId, CancellationToken token = default)
    {
        // one transaction, tried again whole (and on a clean tracker) when the database rolls it back: a deadlock, a lock that ran out
        await TransientFailures.TransactionAsync(_db, async () =>
        {
            // one transaction: a member must never leave without the withdraw penalty
            await _db.GuildMembers
                .Where(x => x.PlayerId == playerId)
                .ExecuteDeleteAsync(token);
            var now = Now;
            await _db.Players
                .Where(x => x.Id == playerId)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.GuildWithdrawnAt, now), token);
            return true;
        }, token);
    }

    public async Task<GuildJoinPenalty> GetJoinPenaltyAsync(uint playerId, CancellationToken token = default)
    {
        var times = await _db.Players
            .Where(x => x.Id == playerId)
            .Select(x => new { x.GuildWithdrawnAt, x.GuildDisbandedAt })
            .FirstOrDefaultAsync(token);
        var now = Now;
        return new GuildJoinPenalty(
            times?.GuildWithdrawnAt > now.AddDays(-_options.WithdrawDelayDays) ? _options.WithdrawDelayDays : 0,
            times?.GuildDisbandedAt > now.AddDays(-_options.DisbandDelayDays) ? _options.DisbandDelayDays : 0);
    }

    public async Task<bool> SetMemberRankAsync(uint guildId, uint playerId, byte rank, CancellationToken token = default)
    {
        if (rank is < 2 or > GuildConstants.RANKS_LENGTH) return false;
        return await _db.GuildMembers.Where(x => x.GuildId == guildId && x.PlayerId == playerId && x.RankPosition != 1)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.RankPosition, rank), token) == 1;
    }

    public async Task<bool> SetLeaderAsync(uint guildId, uint playerId, bool toggle,
        CancellationToken token = default)
    {
        return await _db.GuildMembers.Where(x => x.GuildId == guildId && x.PlayerId == playerId)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.IsLeader, toggle), token) == 1;
    }

    public virtual async Task<uint> AddExperienceAsync(uint spenderId, uint guildId, uint amount,
        CancellationToken token = default)
    {
        // The guild row is locked first (a no-op update), so two donations at once are added one after the other and
        // each reads what the other left. Level and experience are read from the row, not from what the scope tracked.
        var commitStarted = false;
        try
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(token);
            await _db.Guilds.Where(x => x.Id == guildId)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.MaxMemberCount, g => g.MaxMemberCount), token);
            var guild = await _db.Guilds.AsNoTracking().Where(x => x.Id == guildId)
                .Select(x => new { x.Level, x.Experience, x.MaxMemberCount }).FirstOrDefaultAsync(token);
            if (guild is null) return 0;

            var (level, experience, used) = Absorb(_experienceManager, guild.Level, guild.Experience, amount);
            if (used == 0) return 0;

            var maxMembers = level == guild.Level ? guild.MaxMemberCount : _experienceManager.GetMaxPlayers(level);
            // the spender may have left this guild: then nothing is added
            var spent = await _db.GuildMembers.Where(x => x.PlayerId == spenderId && x.GuildId == guildId)
                .ExecuteUpdateAsync(x => x.SetProperty(m => m.SpentExperience, m => m.SpentExperience + used), token);
            if (spent == 0) return 0;

            await _db.Guilds.Where(x => x.Id == guildId).ExecuteUpdateAsync(x => x
                .SetProperty(g => g.Level, level)
                .SetProperty(g => g.Experience, experience)
                .SetProperty(g => g.MaxMemberCount, maxMembers), token);
            // a level gained fills the spirit completely (null is full)
            if (level != guild.Level)
            {
                await _db.Guilds.Where(x => x.Id == guildId).ExecuteUpdateAsync(x => x.SetProperty(g => g.Spirit, (int?)null), token);
            }

            commitStarted = true;
            await transaction.CommitAsync(CancellationToken.None); // once committing, commit
            return used;
        }
        catch (Exception e) when (commitStarted)
        {
            // the commit (or the end of the transaction after it) failed: it may have landed, so the caller must
            // not give back what it charged
            throw new WriteOutcomeUnknownException("The guild's experience may or may not have been written", e);
        }
    }

    /// <summary>
    /// Gives skill <paramref name="index"/> (0 to 5) one level, in one conditional update: only while the skill is below 7 and the guild has a point free
    /// (a point for each level after the first, minus the levels given). Two members, or two processes, cannot both take the last point.
    /// </summary>
    /// <returns><c>false</c> if nothing was free or the skill is at 7 (nothing changed)</returns>
    public async Task<bool> RaiseSkillAsync(uint guildId, int index, CancellationToken token = default)
    {
        var free = _db.Guilds.Where(x => x.Id == guildId &&
            x.Level - 1 > x.SkillBlood + x.SkillBenediction + x.SkillArmour + x.SkillAcceleration + x.SkillWrath + x.SkillCasting);
        var max = (byte)GuildSkills.MaxLevel;
        return index switch
        {
            0 => await free.Where(x => x.SkillBlood < max).ExecuteUpdateAsync(x => x.SetProperty(g => g.SkillBlood, g => (byte)(g.SkillBlood + 1)), token) == 1,
            1 => await free.Where(x => x.SkillBenediction < max).ExecuteUpdateAsync(x => x.SetProperty(g => g.SkillBenediction, g => (byte)(g.SkillBenediction + 1)), token) == 1,
            2 => await free.Where(x => x.SkillArmour < max).ExecuteUpdateAsync(x => x.SetProperty(g => g.SkillArmour, g => (byte)(g.SkillArmour + 1)), token) == 1,
            3 => await free.Where(x => x.SkillAcceleration < max).ExecuteUpdateAsync(x => x.SetProperty(g => g.SkillAcceleration, g => (byte)(g.SkillAcceleration + 1)), token) == 1,
            4 => await free.Where(x => x.SkillWrath < max).ExecuteUpdateAsync(x => x.SetProperty(g => g.SkillWrath, g => (byte)(g.SkillWrath + 1)), token) == 1,
            5 => await free.Where(x => x.SkillCasting < max).ExecuteUpdateAsync(x => x.SetProperty(g => g.SkillCasting, g => (byte)(g.SkillCasting + 1)), token) == 1,
            _ => false,
        };
    }

    /// <summary>
    /// Takes <paramref name="cost"/> of the guild's spirit in one conditional update, only while the guild has that much (a spirit never saved is full:
    /// the maximum of its level). Two casts at once, on any process, cannot both spend the same spirit.
    /// </summary>
    /// <returns><c>false</c> if the guild has less (nothing changed)</returns>
    public virtual async Task<bool> SpendSpiritAsync(uint guildId, int cost, CancellationToken token = default)
    {
        if (cost <= 0) return true;
        return await _db.Guilds
            .Where(g => g.Id == guildId && (g.Spirit ?? 400 + 100 * (g.Level - 1)) >= cost)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.Spirit, g => (g.Spirit ?? 400 + 100 * (g.Level - 1)) - cost), token) == 1;
    }

    /// <summary>
    /// Adds <paramref name="add"/> to the guild's spirit in one conditional update, only while it still fits in the maximum of the guild's level (a spirit never
    /// saved is full). The write unit of a refill does the same inside its transaction (<c>WriteBehindQueue.FillGuildSpirit</c>); this is for a host without that queue.
    /// </summary>
    /// <returns><c>false</c> if it does not fit (nothing changed)</returns>
    public async Task<bool> FillSpiritAsync(uint guildId, int add, CancellationToken token = default) =>
        add > 0 && await _db.Guilds
            .Where(g => g.Id == guildId && (g.Spirit ?? 400 + 100 * (g.Level - 1)) + add <= 400 + 100 * (g.Level - 1))
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.Spirit, g => (g.Spirit ?? 400 + 100 * (g.Level - 1)) + add), token) == 1;

    /// <summary>Gives back spirit a cast took and did not use (never above the maximum of the guild's level)</summary>
    public async Task GiveBackSpiritAsync(uint guildId, int cost, CancellationToken token = default)
    {
        if (cost <= 0) return;
        await _db.Guilds.Where(g => g.Id == guildId && g.Spirit != null)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.Spirit,
                g => g.Spirit + cost > 400 + 100 * (g.Level - 1) ? (int?)(400 + 100 * (g.Level - 1)) : g.Spirit + cost), token);
    }

    /// <summary>
    /// What a guild at <paramref name="level"/> with <paramref name="experience"/> takes of <paramref name="amount"/>:
    /// each level up needs the experience of its table row, and the guild takes nothing from its maximum level on
    /// </summary>
    internal static (byte Level, uint Experience, uint Used) Absorb(IGuildExperienceManager table, byte level,
        uint experience, uint amount)
    {
        uint used = 0;
        while (amount > 0 && level < GuildConstants.MAX_LEVEL)
        {
            var needed = table.GetNeededExperience(level);
            if (needed <= experience) break; // no row for this level (the last one of the table), or an old value
            var take = Math.Min(amount, needed - experience);
            experience += take;
            amount -= take;
            used += take;
            if (experience == needed)
            {
                level++;
                experience = 0;
            }
        }

        return (level, experience, used);
    }

    public bool TrackInvite(uint inviteeId, uint guildId, uint inviterId)
    {
        var now = _time.GetUtcNow();
        var invite = (inviterId, now + GuildConstants.INVITE_TIMEOUT);
        var key = (inviteeId, guildId);
        // the original sends nothing while the first invite is pending; an expired one is replaced
        while (true)
        {
            if (_pendingInvites.TryAdd(key, invite)) return true;
            if (!_pendingInvites.TryGetValue(key, out var old)) continue;
            if (old.Expiry > now) return false;
            if (_pendingInvites.TryUpdate(key, invite, old)) return true;
        }
    }

    public (bool Exists, uint InviterId) GetPendingInvite(uint inviteeId, uint guildId) =>
        _pendingInvites.TryGetValue((inviteeId, guildId), out var invite) && invite.Expiry > _time.GetUtcNow()
            ? (true, invite.InviterId)
            : (false, 0);

    public void ClearInvite(uint inviteeId, uint guildId) => _pendingInvites.TryRemove((inviteeId, guildId), out _);
}

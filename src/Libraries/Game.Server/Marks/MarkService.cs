using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Packets.Guild;
using Pallasite.Caching;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;
using GuildSymbol = Pallasite.Game.Persistence.Entities.Guilds.GuildSymbol;
using SymbolPacket = Pallasite.API.Packets.Guild.GuildSymbol;
namespace Pallasite.Game.Marks;

/// <summary>
/// The guild mark connection (docs/docs/Configuration/guild-marks.md). It reads the database and the cache and touches nothing of the world,
/// so it runs where its packets are read, off the tick
/// </summary>
public sealed class MarkService(ICacheManager cache, IServiceScopeFactory scopes, ILogger<MarkService> logger, TimeProvider? time = null)
{
    /// <summary>Mark connections an account may hold at once, and requests and uploads it may make in a minute (our choice)</summary>
    internal const int MostConnections = 2, MostRequests = 60, MostUploads = 5;

    /// <summary>Emblems are asked one by one, for each guild with a plot the client sees: a count of their own, and above it they go unanswered</summary>
    internal const int MostEmblemRequests = 240;

    /// <summary>The guild level from which a guild may have a mark</summary>
    internal const int FromGuildLevel = 3;

    private static readonly TimeSpan PairLife = TimeSpan.FromDays(1); // the session behind it is asked each time

    private readonly ConcurrentDictionary<Guid, int> _open = new();
    private readonly ConcurrentDictionary<(Guid Account, Kind Kind), (long Since, int Count)> _asked = new();
    private int _tooHighTold;

    private enum Kind { Request, Upload, Emblem }

    /// <summary>A new pair for a session: what the client shows to open its mark connection, on any process of the realm</summary>
    public async Task<(uint Handle, uint Key)> IssueAsync(Guid account, uint sessionKey)
    {
        Span<byte> random = stackalloc byte[8];
        RandomNumberGenerator.Fill(random);
        var (handle, key) = (BinaryPrimitives.ReadUInt32LittleEndian(random), BinaryPrimitives.ReadUInt32LittleEndian(random[4..]));
        await cache.Shared.SetAsync(Entry(handle), string.Create(CultureInfo.InvariantCulture, $"{key}:{sessionKey}:{account}"), PairLife);
        return (handle, key);
    }

    /// <summary>The session of a right pair, taking one of its account's places; null otherwise. <see cref="Release"/> gives the place back</summary>
    public async Task<(Guid Account, uint SessionKey)?> OpenAsync(uint handle, uint key)
    {
        var parts = (await cache.Shared.GetAsync<string>(Entry(handle)))?.Split(':');
        if (parts is not [var k, var s, var a] || k != key.ToString(CultureInfo.InvariantCulture) ||
            !uint.TryParse(s, CultureInfo.InvariantCulture, out var sessionKey) || !Guid.TryParse(a, out var account) ||
            !await AliveAsync(account, sessionKey)) return null;
        if (_open.AddOrUpdate(account, 1, (_, open) => open + 1) <= MostConnections) return (account, sessionKey);
        Release(account);
        return null;
    }

    public void Release(Guid account) => _open.AddOrUpdate(account, 0, (_, open) => open - 1);

    /// <summary>The session still lives and has not asked too much</summary>
    public async Task<bool> MayAskAsync(Guid account, uint sessionKey) =>
        Count(account, Kind.Request) <= MostRequests && await AliveAsync(account, sessionKey);

    /// <summary>One more of the account in this minute</summary>
    private int Count(Guid account, Kind kind)
    {
        var clock = time ?? TimeProvider.System;
        var now = clock.GetTimestamp();
        return _asked.AddOrUpdate((account, kind), (now, 1),
            (_, was) => clock.GetElapsedTime(was.Since, now) >= TimeSpan.FromMinutes(1) ? (now, 1) : (was.Since, was.Count + 1)).Count;
    }

    /// <summary>
    /// The guild's mark, when a character of the account owns the guild and the guild is high enough; anything else does nothing, the packet
    /// has no answer. A picture of zeros takes the mark down and keeps the guild's number
    /// </summary>
    public async Task UploadAsync(Guid account, uint guildId, byte[] picture)
    {
        if (Count(account, Kind.Upload) > MostUploads) return;
        var mark = picture.AsSpan().ContainsAnyExcept((byte)0) ? picture : [];

        // two first uploads at once may choose the same number: the unique index refuses one, which chooses again
        for (var attempt = 1;; attempt++)
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            if (!await db.Guilds.AnyAsync(g => g.Id == guildId && g.Level >= FromGuildLevel &&
                                               db.Players.Any(p => p.Id == g.OwnerId && p.AccountId == account))) return;

            var row = await db.GuildMarks.FirstOrDefaultAsync(x => x.GuildId == guildId);
            if (row is not null) row.Picture = mark;
            else if (mark.Length == 0) return;
            else
            {
                var taken = (await db.GuildMarks.Select(x => x.Number).ToListAsync()).ToHashSet();
                var number = 0;
                while (taken.Contains(number)) number++;
                if (number >= MarkSheets.Sheets * MarkSheets.MarksPerSheet) return; // every place of the client is taken
                db.GuildMarks.Add(new GuildMark { GuildId = guildId, Number = number, Picture = mark });
            }

            try
            {
                await db.SaveChangesAsync();
                return;
            }
            catch (DbUpdateException) when (attempt < 3)
            {
            }
        }
    }

    private async Task<bool> AliveAsync(Guid account, uint sessionKey) =>
        sessionKey != 0 && await cache.Shared.GetAsync<uint>($"account:token:{account}") == sessionKey;

    /// <summary>The session lives and this emblem request is within the minute's count</summary>
    public async Task<bool> MayAskEmblemAsync(Guid account, uint sessionKey) =>
        Count(account, Kind.Emblem) <= MostEmblemRequests && await AliveAsync(account, sessionKey);

    /// <summary>
    /// The guild's emblem, when a character of the account owns the guild, the guild has a plot and the picture passes
    /// <see cref="SymbolImage"/>; anything else does nothing. Uploads are counted together with the marks'
    /// </summary>
    public async Task UploadEmblemAsync(Guid account, uint guildId, byte[] image)
    {
        if (Count(account, Kind.Upload) > MostUploads || !SymbolImage.IsValid(image)) return;

        for (var attempt = 1;; attempt++)
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            if (!await db.GuildLands.AnyAsync(l => l.GuildId == guildId &&
                                                  db.Players.Any(p => p.Id == l.Guild.OwnerId && p.AccountId == account))) return;

            var row = await db.GuildSymbols.FirstOrDefaultAsync(x => x.GuildId == guildId);
            if (row is null) db.GuildSymbols.Add(new GuildSymbol { GuildId = guildId, Image = image });
            else row.Image = image;

            try
            {
                await db.SaveChangesAsync();
                return;
            }
            catch (DbUpdateException) when (attempt < 2) // two first uploads at once
            {
            }
        }
    }

    /// <summary>The emblem, when the guild has one and it is not the one the client told of</summary>
    public async Task<SymbolPacket?> EmblemAsync(uint guildId, uint crc, uint length)
    {
        using var scope = scopes.CreateScope();
        var image = await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildSymbols.AsNoTracking()
            .Where(x => x.GuildId == guildId).Select(x => x.Image).FirstOrDefaultAsync();
        return image is null || (image.Length == length && MarkSheets.Crc32(image) == crc) ? null : new SymbolPacket { GuildId = guildId, Data = image };
    }

    private static string Entry(uint handle) => string.Create(CultureInfo.InvariantCulture, $"mark:{handle}");

    public async Task<MarkIndex> IndexAsync()
    {
        using var scope = scopes.CreateScope();
        var rows = await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildMarks.AsNoTracking()
            .Where(x => x.Picture.Length > 0).OrderBy(x => x.GuildId).Select(x => new { x.GuildId, x.Number }).ToListAsync();
        // the packet has two bytes for the guild's number
        var told = rows.Where(x => x.GuildId <= ushort.MaxValue).Take(ushort.MaxValue).ToList();
        if (told.Count < rows.Count && Interlocked.Exchange(ref _tooHighTold, 1) == 0)
            logger.LogWarning("{Count} guilds have a number above {Most}: the client cannot be told of their marks", rows.Count - told.Count, ushort.MaxValue);

        var data = new byte[told.Count * 4];
        for (var i = 0; i < told.Count; i++)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(i * 4), (ushort)told[i].GuildId);
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(i * 4 + 2), (ushort)told[i].Number);
        }

        return new MarkIndex { Count = (ushort)told.Count, Data = data };
    }

    public async Task<MarkSheet> SheetAsync(byte sheet, uint[] theirs)
    {
        if (sheet >= MarkSheets.Sheets) return new MarkSheet { Sheet = sheet };
        var (first, past) = (sheet * MarkSheets.MarksPerSheet, (sheet + 1) * MarkSheets.MarksPerSheet);
        using var scope = scopes.CreateScope();
        var rows = await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildMarks.AsNoTracking()
            .Where(x => x.Number >= first && x.Number < past).Select(x => new { x.Number, x.Picture }).ToListAsync();
        var blocks = MarkSheets.Draw(rows.Where(x => x.Picture.Length == MarkSheets.MarkBytes).Select(x => (x.Number - first, x.Picture)));
        var (count, data) = MarkSheets.Changed(blocks, theirs);
        return new MarkSheet { Sheet = sheet, Count = count, Data = data };
    }
}

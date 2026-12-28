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
namespace Pallasite.Game.Marks;

/// <summary>
/// The guild mark connection (docs/docs/Configuration/guild-marks.md). It reads the database and the cache and touches nothing of the world,
/// so it runs where its packets are read, off the tick
/// </summary>
public sealed class MarkService(ICacheManager cache, IServiceScopeFactory scopes, ILogger<MarkService> logger, TimeProvider? time = null) : IDisposable
{
    /// <summary>Mark connections an account may hold at once, and requests and uploads it may make in a minute (our choice)</summary>
    internal const int MostConnections = 2, MostRequests = 60, MostUploads = 5;

    /// <summary>The guild level from which a guild may have a mark</summary>
    internal const int FromGuildLevel = 3;

    private static readonly TimeSpan PairLife = TimeSpan.FromDays(1); // the session behind it is asked each time
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    /// <summary>How long a built list or sheet is served: what another process changed is seen after it</summary>
    private static readonly TimeSpan BuiltLife = TimeSpan.FromSeconds(30);

    private const int ListSlot = MarkSheets.Sheets; // after the sheets

    private readonly SemaphoreSlim _building = new(1, 1);
    private readonly Built?[] _built = new Built?[MarkSheets.Sheets + 1];
    private readonly int[] _changes = new int[MarkSheets.Sheets + 1];
    private long _sweptAt;

    private sealed record Built(object Value, int Changes, long At);

    private TimeProvider Time => time ?? TimeProvider.System;

    /// <summary>The mark with this number changed: its sheet and the list are built again when next asked</summary>
    internal void Changed(int number)
    {
        Interlocked.Increment(ref _changes[number / MarkSheets.MarksPerSheet]);
        Interlocked.Increment(ref _changes[ListSlot]);
    }

    /// <summary>The accounts it holds a count or a connection for</summary>
    internal int Held => _open.Count + _asked.Count;

    private readonly ConcurrentDictionary<Guid, int> _open = new();
    private readonly ConcurrentDictionary<(Guid Account, bool Upload), (long Since, int Count)> _asked = new();
    private int _tooHighTold;

    /// <summary>A new pair for a session: what the client shows to open its mark connection, on any process of the realm</summary>
    public async Task<(uint Handle, uint Key)> IssueAsync(Guid account, uint sessionKey)
    {
        Span<byte> random = stackalloc byte[8];
        RandomNumberGenerator.Fill(random);
        var (handle, key) = (BinaryPrimitives.ReadUInt32LittleEndian(random), BinaryPrimitives.ReadUInt32LittleEndian(random[4..]));
        await KeepAsync((handle, key), account, sessionKey);
        return (handle, key);
    }

    /// <summary>The pair lasts as long as its session: written with the list, and again with each pong that renews the session</summary>
    public async Task KeepAsync((uint Handle, uint Key) pair, Guid account, uint sessionKey) => await cache.Shared.SetAsync(Entry(pair.Handle),
        string.Create(CultureInfo.InvariantCulture, $"{pair.Key}:{sessionKey}:{account}"), PairLife);

    /// <summary>
    /// The session of a right pair, taking one of its account's places; <see cref="Release"/> gives the place back. No session when the pair is
    /// unknown, its key is wrong, its session is over or the account has no place left. <c>Wrong</c> is a wrong key for a handle the server
    /// knows: a handle it does not know may be an honest client's from before a restart
    /// </summary>
    public async Task<(bool Wrong, (Guid Account, uint SessionKey)? Session)> OpenAsync(uint handle, uint key)
    {
        var parts = (await cache.Shared.GetAsync<string>(Entry(handle)))?.Split(':');
        if (parts is not [var k, var s, var a] || !uint.TryParse(s, CultureInfo.InvariantCulture, out var sessionKey) ||
            !Guid.TryParse(a, out var account)) return (false, null);
        if (k != key.ToString(CultureInfo.InvariantCulture)) return (true, null);
        if (!await AliveAsync(account, sessionKey)) return (false, null);
        if (_open.AddOrUpdate(account, 1, (_, open) => open + 1) <= MostConnections) return (false, (account, sessionKey));
        Release(account);
        return (false, null);
    }

    public void Release(Guid account)
    {
        if (_open.AddOrUpdate(account, 0, (_, open) => open - 1) <= 0) _open.TryRemove(KeyValuePair.Create(account, 0));
    }

    /// <summary>The session still lives and has not asked too much</summary>
    public async Task<bool> MayAskAsync(Guid account, uint sessionKey) =>
        Count(account, upload: false) <= MostRequests && await AliveAsync(account, sessionKey);

    /// <summary>One more of the account in this minute</summary>
    private int Count(Guid account, bool upload)
    {
        var now = Time.GetTimestamp();
        Sweep(now);
        return _asked.AddOrUpdate((account, upload), (now, 1),
            (_, was) => Time.GetElapsedTime(was.Since, now) >= Minute ? (now, 1) : (was.Since, was.Count + 1)).Count;
    }

    /// <summary>
    /// The guild's mark, when a character of the account owns the guild and the guild is high enough; anything else does nothing, the packet
    /// has no answer. A picture of zeros takes the mark down and keeps the guild's number
    /// </summary>
    public async Task UploadAsync(Guid account, uint guildId, byte[] picture)
    {
        if (Count(account, upload: true) > MostUploads) return;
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
                var free = 0;
                while (taken.Contains(free)) free++;
                if (free >= MarkSheets.Sheets * MarkSheets.MarksPerSheet) return; // every place of the client is taken
                row = db.GuildMarks.Add(new GuildMark { GuildId = guildId, Number = free, Picture = mark }).Entity;
            }

            try
            {
                await db.SaveChangesAsync();
                Changed(row.Number); // this process serves it at once
                logger.LogInformation("Guild mark of the guild {GuildId} {Change} by the account {AccountId}",
                    guildId, mark.Length == 0 ? "taken down" : "set", account);
                return;
            }
            catch (DbUpdateException) when (attempt < 3)
            {
            }
        }
    }

    /// <summary>Once a minute, the counts whose minute is over are let go</summary>
    private void Sweep(long now)
    {
        var last = Interlocked.Read(ref _sweptAt);
        if (Time.GetElapsedTime(last, now) < Minute || Interlocked.CompareExchange(ref _sweptAt, now, last) != last) return;
        foreach (var asked in _asked)
        {
            if (Time.GetElapsedTime(asked.Value.Since, now) >= Minute) _asked.TryRemove(asked); // not when it counted again meanwhile
        }
    }

    /// <summary>The session of a pair still lives</summary>
    public async Task<bool> AliveAsync(Guid account, uint sessionKey) =>
        sessionKey != 0 && await cache.Shared.GetAsync<uint>($"account:token:{account}") == sessionKey;

    public void Dispose() => _building.Dispose();

    private static string Entry(uint handle) => string.Create(CultureInfo.InvariantCulture, $"mark:{handle}");

    /// <summary>What is in the slot, built by one caller at a time when it is missing, old or from before a change</summary>
    private async Task<T> ReadyAsync<T>(int slot, Func<Task<T>> build) where T : class
    {
        if (Ready(slot) is { } ready) return (T)ready;
        await _building.WaitAsync();
        try
        {
            if (Ready(slot) is { } built) return (T)built;
            var changes = Volatile.Read(ref _changes[slot]); // one during the build makes it old at once
            var at = Time.GetTimestamp();
            var value = await build();
            Volatile.Write(ref _built[slot], new Built(value, changes, at));
            return value;
        }
        finally
        {
            _building.Release();
        }
    }

    private object? Ready(int slot) => Volatile.Read(ref _built[slot]) is { } built && built.Changes == Volatile.Read(ref _changes[slot]) &&
                                       Time.GetElapsedTime(built.At) < BuiltLife ? built.Value : null;

    public Task<MarkIndex> IndexAsync() => ReadyAsync(ListSlot, BuildIndexAsync);

    private async Task<MarkIndex> BuildIndexAsync()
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
        var packed = await ReadyAsync(sheet, () => BuildSheetAsync(sheet));
        var (count, data) = packed.Changed(theirs);
        return new MarkSheet { Sheet = sheet, Count = count, Data = data };
    }

    private async Task<MarkSheets.Packed> BuildSheetAsync(byte sheet)
    {
        var (first, past) = (sheet * MarkSheets.MarksPerSheet, (sheet + 1) * MarkSheets.MarksPerSheet);
        using var scope = scopes.CreateScope();
        var rows = await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildMarks.AsNoTracking()
            .Where(x => x.Number >= first && x.Number < past).Select(x => new { x.Number, x.Picture }).ToListAsync();
        var blocks = MarkSheets.Draw(rows.Where(x => x.Picture.Length == MarkSheets.MarkBytes).Select(x => (x.Number - first, x.Picture)));
        return MarkSheets.Pack(blocks);
    }
}

using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;

namespace Pallasite.Game.Market;

/// <summary>What the search asks (every filter is a limit, clamped before use)</summary>
internal sealed record MarketFilter(byte Job, byte ItemType, byte ItemSubtype, byte MinLevel, byte MaxLevel, long MinPrice, long MaxPrice, string Name);

/// <summary>
/// The search of the market (ME5): an immutable copy in memory of what is on sale, loaded when it is first asked for and again when it is
/// older than a minute or a local commit changed it. The search reads the copy outside the tick and never touches the world. What it
/// shows may be old; the hold decides. One process: listings made on another one are seen after the next reload.
/// </summary>
internal sealed class MarketIndex(IItemManager items, TimeProvider time, ILogger<MarketIndex>? logger = null) : IDisposable
{
    public const int PageSize = 25;
    public const int MaxResults = 100;
    private static readonly TimeSpan Reload = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan SoonDelay = TimeSpan.FromSeconds(2);

    /// <summary>The most listings the copy holds (the newest numbers): the memory and the time of one search are bounded</summary>
    public const int MaxIndexed = 20_000;

    /// <summary>The least time between the start of two rebuilds of the copy, whatever changed</summary>
    private static readonly TimeSpan MinBetweenBuilds = TimeSpan.FromSeconds(10);

    /// <summary>The whole copy is read again at least this often; between, only the numbers are read and the rows already known are kept (so the usual prices are up to this old)</summary>
    internal static TimeSpan FullEvery { get; set; } = TimeSpan.FromMinutes(5); // set by the benchmarks only

    private readonly object _gate = new();
    private MarketCopy _copy = MarketCopy.Empty;
    private DateTimeOffset _loaded = DateTimeOffset.MinValue;
    private DateTimeOffset _started = DateTimeOffset.MinValue;
    private DateTimeOffset _full = DateTimeOffset.MinValue;
    private readonly List<uint> _numbers = new(MaxIndexed); // reused by each light rebuild (one runs at a time)
    private DateTimeOffset _dirtyAt = DateTimeOffset.MaxValue;
    private Task<MarketCopy>? _building;
    private bool _warnedFull;

    /// <summary>The rebuild that runs now, if any (tests wait for it)</summary>
#pragma warning disable VSTHRD003 // a plain read for tests
    internal Task<MarketCopy>? Building { get { lock (_gate) return _building; } }
#pragma warning restore VSTHRD003

    public void Dispose()
    {
        // nothing to release: the copy is plain memory
    }

    /// <summary>A commit of this process changed what is on sale: the copy is read again soon (not at each change)</summary>
    public void Changed()
    {
        lock (_gate) _dirtyAt = time.GetUtcNow() + SoonDelay;
    }

    /// <summary>
    /// The copy. The first one is waited for; after that nobody waits for a rebuild: the older copy is served and, when it is old or was changed and
    /// 10 seconds passed since the last rebuild started, one rebuild runs in the background on the pool with a scope of its own. A rebuild that fails
    /// leaves the older copy.
    /// </summary>
    public Task<MarketCopy> CopyAsync(Func<IServiceScope> scopes)
    {
        var now = time.GetUtcNow();
        lock (_gate)
        {
            var first = _loaded == DateTimeOffset.MinValue;
            var due = now - _loaded >= Reload || now >= _dirtyAt;
            if (_building is null && (first || (due && now - _started >= MinBetweenBuilds)))
            {
                _started = now;
                var dirty = _dirtyAt;
                _building = Task.Run(() => RebuildAsync(scopes, dirty));
            }

#pragma warning disable VSTHRD003 // started above with Task.Run: it waits for nothing of this context
            return first ? _building! : Task.FromResult(_copy);
#pragma warning restore VSTHRD003
        }
    }

    private async Task<MarketCopy> RebuildAsync(Func<IServiceScope> scopes, DateTimeOffset dirtyBefore)
    {
        try
        {
            using var scope = scopes();
            var repo = scope.ServiceProvider.GetRequiredService<IMarketRepository>();
            MarketCopy previous;
            DateTimeOffset full;
            lock (_gate) (previous, full) = (_copy, _full);
            var startedAt = time.GetUtcNow();
            var light = full != DateTimeOffset.MinValue && startedAt - full < FullEvery;
            MarketCopy copy;
            if (light)
            {
                copy = await LightAsync(previous, repo);
            }
            else
            {
                var rows = await repo.OnSaleAsync(MaxIndexed);
                if (rows.Count >= MaxIndexed && !_warnedFull)
                {
                    _warnedFull = true;
                    logger?.LogWarning("The market has {Max} listings or more: the copy of the search keeps the newest {Max}", MaxIndexed, MaxIndexed);
                }

                copy = await BuildAsync(rows, repo);
            }

            lock (_gate)
            {
                _copy = copy;
                if (!light) _full = startedAt;
                _loaded = time.GetUtcNow();
                if (_dirtyAt == dirtyBefore) _dirtyAt = DateTimeOffset.MaxValue; // a change that came meanwhile stays due
            }

            return copy;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            bool older;
            lock (_gate) older = _loaded != DateTimeOffset.MinValue;
            if (!older) throw; // the first load: the search says try later
            logger?.LogError(e, "The market copy was not rebuilt; the older one is served");
            return _copy;
        }
        finally
        {
            lock (_gate) _building = null;
        }
    }

    /// <summary>
    /// The light rebuild: a listing never changes after it is made (price, end, visibility, item, seller), so only the numbers on sale are read, the rows
    /// already in the copy are kept as they are, and only the numbers the copy did not have are read in full. Sold, ended and boxed ones just drop out
    /// (the database's clock decides what ended, and a search still filters by the server's clock). Nothing came or went: the same copy comes back.
    /// Every process keeps a copy of its own; nothing here assumes to be the only one.
    /// </summary>
    internal async Task<MarketCopy> LightAsync(MarketCopy previous, IMarketRepository repo)
    {
        _numbers.Clear();
        await repo.OnSaleNumbersAsync(MaxIndexed, _numbers);
        var old = new Dictionary<uint, IndexRow>(previous.Rows.Length);
        foreach (var x in previous.Rows) old[x.Row.Number] = x;
        List<uint>? added = null;
        foreach (var n in _numbers)
        {
            if (!old.ContainsKey(n)) (added ??= []).Add(n);
        }

        if (added is null && _numbers.Count == previous.Rows.Length) return previous;

        var fresh = new Dictionary<uint, IndexRow>();
        var usual = previous.Usual;
        if (added is not null)
        {
            var more = await BuildAsync(await repo.OnSaleByNumberAsync(added), repo);
            foreach (var x in more.Rows) fresh[x.Row.Number] = x;
            var merged = new Dictionary<uint, uint>(previous.Usual);
            foreach (var (vnum, price) in more.Usual) merged[vnum] = price;
            usual = merged;
        }

        var built = ImmutableArray.CreateBuilder<IndexRow>(_numbers.Count);
        foreach (var n in _numbers)
        {
            if (old.TryGetValue(n, out var row) || fresh.TryGetValue(n, out row)) built.Add(row);
        }

        return new MarketCopy(built.ToImmutable(), usual);
    }

    /// <summary>What a search needs of each listing, made once here and not at each search: the folded name, the group, the kind, the level, the jobs, the unit price</summary>
    internal async Task<MarketCopy> BuildAsync(IReadOnlyList<MarketListing> rows, IMarketRepository repo)
    {
        var built = ImmutableArray.CreateBuilder<IndexRow>(rows.Count);
        foreach (var row in rows)
        {
            var data = items.GetItem(row.Vnum);
            if (data is null) continue;
            var level = data.Limits.Where(x => x.Type == (byte)ELimitType.LEVEL).Select(x => x.Value).FirstOrDefault();
            built.Add(new IndexRow(row, Fold(data.TranslatedName), data.Type, data.Subtype, level, data.AntiFlags, row.Price / Math.Max(1, (int)row.Count)));
        }

        // the usual price of each item on sale, in one query for the copy: an entry of a page does not ask the database for it
        var prices = await repo.UsualPricesAsync([.. built.Select(x => x.Row.Vnum).Distinct()], 10);
        var usual = prices.ToDictionary(x => x.Key, x => (uint)Math.Min(uint.MaxValue, x.Value));

        return new MarketCopy(built.ToImmutable(), usual);
    }

    /// <summary>Without capitals and accents, to compare the beginning of a name</summary>
    internal static string Fold(string text)
    {
        var d = (text ?? "").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.ToLowerInvariant(c));
        }

        return sb.ToString();
    }

    /// <summary>
    /// The listings that pass the filter, the lowest price of one unit first (200 for 210,000 comes before 1 for 1,100), at most 100.
    /// A name of fewer than 3 letters with no other filter finds nothing. Listings still hidden (the first minute) or the asker's own
    /// are left out. Ranges are clamped, never an error.
    /// </summary>
    /// <summary>Seen by tests: called at the start of each search, on the thread that runs it</summary>
    internal static Action? SearchProbe { get; set; }

    public static IReadOnlyList<MarketListing> Search(MarketCopy copy, MarketFilter f, Guid asker, DateTime now, IReadOnlySet<Guid>? hidden)
    {
        SearchProbe?.Invoke();
        var name = Fold((f.Name ?? "").Trim());
        var other = f.Job != 255 || f.ItemType != 255 || f.ItemSubtype != 255 || f.MinLevel > 0 || f.MaxLevel < 255 || f.MinPrice > 0 || f.MaxPrice < uint.MaxValue;
        if (name.Length is > 0 and < 3 && !other) return [];
        var (minLevel, maxLevel) = f.MinLevel <= f.MaxLevel ? (f.MinLevel, f.MaxLevel) : (f.MaxLevel, f.MinLevel);
        var (minPrice, maxPrice) = f.MinPrice <= f.MaxPrice ? (f.MinPrice, f.MaxPrice) : (f.MaxPrice, f.MinPrice);
        // the best 101 only (a heap whose top is the worst kept): no sort of everything that matches
        var best = new PriorityQueue<IndexRow, (long Unit, uint Number)>(MaxResults + 2);
        foreach (var x in copy.Rows)
        {
            var row = x.Row;
            if (row.VisibleAt > now || row.EndsAt <= now || row.SellerAccountId == asker) continue;
            if (row.Price < minPrice || row.Price > maxPrice) continue;
            if (f.ItemType != 255 && x.Type != f.ItemType) continue;
            if (f.ItemSubtype != 255 && x.Subtype != f.ItemSubtype) continue;
            if (f.Job != 255 && !AllowsJob(x.Anti, f.Job)) continue;
            if (x.Level < minLevel || x.Level > maxLevel) continue;
            if (name.Length > 0 && !x.Name.StartsWith(name, StringComparison.Ordinal)) continue;
            if (hidden is not null && hidden.Contains(row.SellerAccountId)) continue;
            best.Enqueue(x, (-x.Unit, uint.MaxValue - row.Number));
            if (best.Count > MaxResults + 1) best.Dequeue();
        }

        var kept = new List<IndexRow>(best.Count);
        while (best.Count > 0) kept.Add(best.Dequeue());
        kept.Sort((a, b) => a.Unit != b.Unit ? a.Unit.CompareTo(b.Unit) : a.Row.Number.CompareTo(b.Row.Number));
        return [.. kept.Take(MaxResults).Select(x => x.Row)];
    }

    /// <summary>The job byte of the window: 0 warrior, 1 assassin, 2 sura, 3 shaman</summary>
    private static bool AllowsJob(uint anti, byte job)
    {
        var flag = job switch { 0 => EAntiFlags.WARRIOR, 1 => EAntiFlags.ASSASSIN, 2 => EAntiFlags.SURA, 3 => EAntiFlags.SHAMAN, _ => (EAntiFlags)0 };
        return flag == 0 || (anti & (uint)flag) == 0;
    }
}

/// <summary>A listing with what a search compares, made once when the copy is loaded</summary>
internal readonly record struct IndexRow(MarketListing Row, string Name, byte Type, byte Subtype, uint Level, uint Anti, long Unit);

/// <summary>The immutable copy the search reads: the rows, and the usual price of each item on sale</summary>
internal sealed record MarketCopy(ImmutableArray<IndexRow> Rows, IReadOnlyDictionary<uint, uint> Usual)
{
    public static readonly MarketCopy Empty = new([], new Dictionary<uint, uint>());

    /// <summary>The accounts that sell in this copy, once each (the sanctions are asked for these)</summary>
    public Guid[] Sellers { get; } = [.. Rows.Select(x => x.Row.SellerAccountId).Distinct()];
}

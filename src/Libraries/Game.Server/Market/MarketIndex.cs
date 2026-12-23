using System.Collections.Immutable;
using System.Globalization;
using System.Text;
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
internal sealed class MarketIndex(IItemManager items, TimeProvider time) : IDisposable
{
    public const int PageSize = 25;
    public const int MaxResults = 100;
    private static readonly TimeSpan Reload = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan SoonDelay = TimeSpan.FromSeconds(2);

    /// <summary>The most listings the copy holds (the oldest numbers first): the memory and the time of one search are bounded</summary>
    public const int MaxIndexed = 20_000;

    private readonly SemaphoreSlim _loading = new(1, 1);
    private MarketCopy _copy = MarketCopy.Empty;
    private long _highest;

    /// <summary>The highest listing number the copy has seen: a number far above it was never issued (the window only sends numbers it was given)</summary>
    public bool NeverIssued(uint number) => number == 0 || (_loaded != DateTimeOffset.MinValue && !_capped && number > Interlocked.Read(ref _highest) + 10_000);

    private volatile bool _capped; // the copy was cut at the bound: it does not see the highest number
    private DateTimeOffset _loaded = DateTimeOffset.MinValue;
    private DateTimeOffset _dirtyAt = DateTimeOffset.MaxValue;

    public void Dispose() => _loading.Dispose();

    /// <summary>A commit of this process changed what is on sale: the copy is read again soon (not at each change)</summary>
    public void Changed() => _dirtyAt = time.GetUtcNow() + SoonDelay;

    /// <summary>The copy, read again when it is old or was changed more than a moment ago</summary>
    public async Task<MarketCopy> CopyAsync(IMarketRepository repo)
    {
        var now = time.GetUtcNow();
        if (now - _loaded < Reload && now < _dirtyAt) return _copy;
        await _loading.WaitAsync();
        try
        {
            now = time.GetUtcNow();
            if (now - _loaded < Reload && now < _dirtyAt) return _copy;
            _copy = await BuildAsync(await repo.OnSaleAsync(MaxIndexed), repo);
            _loaded = now;
            _dirtyAt = DateTimeOffset.MaxValue;
            return _copy;
        }
        finally
        {
            _loading.Release();
        }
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

        // the usual price of each item on sale, once for the copy: an entry of a page does not ask the database for it
        var usual = new Dictionary<uint, uint>();
        foreach (var vnum in built.Select(x => x.Row.Vnum).Distinct())
        {
            usual[vnum] = (uint)Math.Min(uint.MaxValue, await repo.UsualPriceAsync(vnum, 10) ?? 0);
        }

        _capped = rows.Count >= MaxIndexed;
        var top = rows.Count == 0 ? 0 : rows.Max(x => x.Number);
        if (top > Interlocked.Read(ref _highest)) Interlocked.Exchange(ref _highest, top);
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

    public static IReadOnlyList<MarketListing> Search(MarketCopy copy, MarketFilter f, Guid asker, DateTime now, IReadOnlySet<Guid>? hidden, out bool more)
    {
        SearchProbe?.Invoke();
        var name = Fold((f.Name ?? "").Trim());
        var other = f.Job != 255 || f.ItemType != 255 || f.ItemSubtype != 255 || f.MinLevel > 0 || f.MaxLevel < 255 || f.MinPrice > 0 || f.MaxPrice < uint.MaxValue;
        more = false;
        if (name.Length is > 0 and < 3 && !other) return [];
        var (minLevel, maxLevel) = f.MinLevel <= f.MaxLevel ? (f.MinLevel, f.MaxLevel) : (f.MaxLevel, f.MinLevel);
        var (minPrice, maxPrice) = f.MinPrice <= f.MaxPrice ? (f.MinPrice, f.MaxPrice) : (f.MaxPrice, f.MinPrice);
        // the best 101 only (a heap whose top is the worst kept): no sort of everything that matches
        var best = new PriorityQueue<IndexRow, (long Unit, uint Number)>(MaxResults + 2);
        var matched = 0;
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
            matched++;
            best.Enqueue(x, (-x.Unit, uint.MaxValue - row.Number));
            if (best.Count > MaxResults + 1) best.Dequeue();
        }

        more = matched > MaxResults;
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

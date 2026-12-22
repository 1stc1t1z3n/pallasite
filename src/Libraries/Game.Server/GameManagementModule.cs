using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.Game.Extensions;
using Pallasite.Game.Management;
using Pallasite.API;
using Pallasite.API.Game.Types.Players;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Management;

namespace Pallasite.Game;

public sealed record ManagedChannel(string Name, bool Online, int Players);

/// <summary>The experience rate in percent from this level up to the next band</summary>
public sealed record ManagedExpBand(int From, int Rate);

/// <summary>The rates in force (BAL-01); the experience ones are the effective bands, x1 from level 0 when none is configured; the others are in percent (100 is x1)</summary>
public sealed record ManagedRates(IReadOnlyList<ManagedExpBand> Exp, int Item, int GoldDrop, int GoldAmount);

/// <summary>The most a sash absorbs, in percent (BAL-11)</summary>
public sealed record ManagedSash(int MaxAbsorption);

public sealed record ManagedStatus(string Realm, bool Online, int PlayersOnline, IReadOnlyList<ManagedChannel> Channels, ManagedRates Rates,
    ManagedSash Sash);

public sealed record ManagedChannelHealth(string Name, string State, int? Players, double? TickP99Ms, int? Entities, DateTime? StartedAtUtc);

/// <summary>Null is "not applicable or not known", never zero</summary>
public sealed record ManagedHealth(DateTime ReadAtUtc, int PlayersOnline, double? TickP99Ms, double TickLimitMs, long WriteQueueLength,
    long RefusedWrites, IReadOnlyList<ManagedChannelHealth> Channels, double WriteQueueOldestSeconds = 0);

public sealed record ManagedItem(Guid Id, uint Vnum, string Name, int Count, string Window, uint Position,
    IReadOnlyList<string> Bonuses, IReadOnlyList<string> Sockets);

public sealed record ManagedCharacter(uint Id, Guid AccountId, string Name, int Level, string Class, long Yang, string? Guild, bool Online,
    string? Channel, DateTime ReadAtUtc, string Source, IReadOnlyList<ManagedItem> Items);

/// <summary>What the staff sees of a character of an account</summary>
public sealed record ManagedAccountCharacter(uint Id, string Name, int Level, string Class, string Kingdom, long Yang, string? Guild, bool Online);

/// <summary>What the owner sees: only what the site needs, no items, no yang</summary>
public sealed record OwnCharacter(uint Id, string Name, int Level, string Class, string Kingdom);

/// <summary>A line of the public ranking of characters: no id, no account</summary>
public sealed record RankedCharacter(int Rank, string Name, int Level, string Class, string Kingdom, string? Guild);

/// <summary>A line of the public ranking of guilds; without a leader when his account is banned</summary>
public sealed record RankedGuild(int Rank, string Name, int Level, int Members, string? Leader);

public sealed record ManagedGmCommand(long Id, DateTime AtUtc, string Author, string Command, string? Target, string Result);

/// <summary>The part of the management API (ADR-007) that belongs to the game: status, health, character sheets, the GM command log</summary>
public sealed class GameManagementModule(IConfiguration configuration, TickStats tickStats, ManagementCommandService commands,
    IOptions<GameOptions>? game = null, TimeProvider? time = null, ILogger<GameManagementModule>? logger = null) : IManagementModule
{
    /// <summary>The time one tick may take: a second divided by the tick rate</summary>
    private readonly double _tickLimitMs = 1000.0 / (game?.Value ?? new GameOptions()).TickRate;
    private readonly ManagedSash _sash = new((game?.Value ?? new GameOptions()).Sash.MaxAbsorption);
    private readonly ManagedRates _rates = Rates((game?.Value ?? new GameOptions()).Rates);
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly string _channel = Channels.ChannelInfo.From(configuration, game?.Value.Channels).Name;
    private readonly string _realm = configuration["Management:Realm"] is { Length: > 0 and <= 32 } realm ? realm : "realm";

    public void Map(ManagementRoutes routes)
    {
        ArgumentNullException.ThrowIfNull(routes);
        routes.Get("/status", ManagementScope.Site, call => Task.FromResult(Status(call)));
        routes.Get("/health", ManagementScope.Read, call => Task.FromResult(Health(call)));
        routes.Get("/characters/{id:long}", ManagementScope.Read, CharacterAsync);
        routes.Get("/accounts/{id:guid}/characters", ManagementScope.Read, call => CharactersOfAsync(call, owner: false));
        routes.Get("/accounts/mine/{id:guid}/characters", ManagementScope.Site, call => CharactersOfAsync(call, owner: true));
        routes.Get("/gm-commands", ManagementScope.Read, GmCommandsAsync);
        routes.Get("/rankings/level", ManagementScope.Site, LevelRankingAsync);
        routes.Get("/rankings/guilds", ManagementScope.Site, GuildRankingAsync);
        if (!commands.Enabled) return; // without a public key there is no command route
        routes.Post("/commands", ManagementScope.Command, SendCommandAsync, ManagementOptions.MaxBodyBytes);
        routes.Get("/commands/{id:guid}", ManagementScope.Read, async call =>
            await commands.ReceiptAsync(Guid.Parse((string)call.Http.Request.RouteValues["id"]!), call.Token) is { } receipt
                ? Results.Json(receipt, ManagementJson.Strict) : ManagementJson.NotFound("command-not-found"));
    }

    private static ManagedRates Rates(RatesOptions rates) => new(Bands(rates), rates.Item, rates.GoldDrop, rates.GoldAmount);

    private static List<ManagedExpBand> Bands(RatesOptions rates) =>
        rates.Exp.Count == 0 ? [new ManagedExpBand(0, 100)] : [.. rates.Exp.OrderBy(b => b.From).Select(b => new ManagedExpBand(b.From, b.Rate))];

    private int Online() => tickStats.Online.Count;

    private IResult Status(ManagementCall call)
    {
        var online = Online();
        return Results.Json(new ManagedStatus(_realm, true, online, [new ManagedChannel(_channel, true, online)], _rates, _sash), ManagementJson.Strict);
    }

    private IResult Health(ManagementCall call)
    {
        var queue = call.Services.GetService<WriteBehindQueue>();
        var online = Online();
        var p99 = tickStats.P99();
        return Results.Json(new ManagedHealth(_time.GetUtcNow().UtcDateTime, online, p99, _tickLimitMs, queue?.Pending ?? 0, queue?.Refused ?? 0,
            [new ManagedChannelHealth(_channel, p99 is null ? "offline" : call.Services.GetService<Channels.MapClaims>() is { Lost.Count: > 0 } ? "unhealthy" : "online", online, p99, null, null)], queue?.OldestWait.TotalSeconds ?? 0), ManagementJson.Strict);
    }

    /// <summary>Without a valid signature: 403 and no receipt. With one, the server decides again and answers with the receipt</summary>
    private async Task<IResult> SendCommandAsync(ManagementCall call)
    {
        var http = call.Http;
        if (!http.Request.Headers.TryGetValue("X-Qcx-Signature", out var header) || header.ToString() is not { Length: <= 128 } text) return Results.StatusCode(403);
        byte[] signature;
        try
        {
            signature = Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            return Results.StatusCode(403);
        }

        byte[] body;
        try
        {
            using var buffer = new MemoryStream();
            await http.Request.Body.CopyToAsync(buffer, call.Token);
            body = buffer.ToArray();
        }
        catch (BadHttpRequestException)
        {
            return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
        }

        var (signed, request) = commands.Open(body, signature);
        if (!signed) return Results.StatusCode(403);
        if (request is null) return Results.BadRequest();
        var result = await commands.SubmitAsync(request, body, signature, call.Token);
        var status = result.Status == 200 && result.Receipt is { IsFinal: false } ? 202 : result.Status;
        return Results.Json(result.Receipt, ManagementJson.Strict, statusCode: status);
    }

    private async Task<IResult> CharacterAsync(ManagementCall call)
    {
        if (!uint.TryParse((string)call.Http.Request.RouteValues["id"]!, out var id)) return ManagementJson.NotFound("character-not-found");
        var db = call.Services.GetRequiredService<GameDbContext>();
        var p = await db.Players.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.Id, x.AccountId, x.Name, x.Level, x.PlayerClass, x.Gold, Guild = x.Guild == null ? null : x.Guild.Name })
            .FirstOrDefaultAsync(call.Token);
        if (p is null) return ManagementJson.NotFound("character-not-found");
        var items = await db.Items.AsNoTracking().Where(i => i.PlayerId == id).OrderBy(i => i.Window).ThenBy(i => i.Position).ToListAsync(call.Token);
        var itemManager = call.Services.GetService<IItemManager>();
        var snapshot = tickStats.Online; // from the tick, up to a second old
        var online = snapshot.Contains(id);
        var cls = Enum.IsDefined((EPlayerClass)p.PlayerClass) ? ((EPlayerClass)p.PlayerClass).ToString().ToLowerInvariant() : "?";
        return Results.Json(new ManagedCharacter(p.Id, p.AccountId, p.Name, p.Level, cls, p.Gold, p.Guild, online,
            online ? _channel : null, _time.GetUtcNow().UtcDateTime, "database",
            [.. items.Select(i => new ManagedItem(i.Id, i.ItemId, itemManager?.GetItem(i.ItemId)?.Name ?? "", i.Count,
                i.Window switch { 1 => "inventory", 2 => "equipment", var w => $"window-{w}" }, i.Position, Bonuses(i), Sockets(i)))]),
            ManagementJson.Strict);
    }

    /// <summary>The login server owns the accounts: an account without characters here is an empty list, never a 404</summary>
    private async Task<IResult> CharactersOfAsync(ManagementCall call, bool owner)
    {
        var account = Guid.Parse((string)call.Http.Request.RouteValues["id"]!);
        var rows = await call.Services.GetRequiredService<GameDbContext>().Players.AsNoTracking().Where(x => x.AccountId == account).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.Name, x.Level, x.PlayerClass, x.Empire, x.Gold, Guild = x.Guild == null ? null : x.Guild.Name }).ToListAsync(call.Token);
        var snapshot = tickStats.Online;
        static string Class(byte c) => Enum.IsDefined((EPlayerClass)c) ? ((EPlayerClass)c).ToString().ToLowerInvariant() : "?";
        return owner
            ? Results.Json(rows.Select(r => new OwnCharacter(r.Id, r.Name, r.Level, Class(r.PlayerClass), r.Empire.ToString().ToLowerInvariant())), ManagementJson.Strict)
            : Results.Json(rows.Select(r => new ManagedAccountCharacter(r.Id, r.Name, r.Level, Class(r.PlayerClass), r.Empire.ToString().ToLowerInvariant(), r.Gold,
                r.Guild, snapshot.Contains(r.Id))), ManagementJson.Strict);
    }

    private static List<string> Bonuses(Item i)
    {
        (byte Type, short Value)[] all = [(i.AttrType0, i.AttrValue0), (i.AttrType1, i.AttrValue1), (i.AttrType2, i.AttrValue2),
            (i.AttrType3, i.AttrValue3), (i.AttrType4, i.AttrValue4), (i.AttrType5, i.AttrValue5), (i.AttrType6, i.AttrValue6)];
        return [.. all.Where(a => a.Type != 0).Select(a => $"{a.Type}: {a.Value}")];
    }

    private static List<string> Sockets(Item i) => [.. new[] { i.Socket0, i.Socket1, i.Socket2 }.Where(s => s != 0).Select(s => s.ToString(System.Globalization.CultureInfo.InvariantCulture))];

    private async Task<IResult> GmCommandsAsync(ManagementCall call)
    {
        var q = call.Http.Request.Query;
        DateTime? before = null;
        if (q.ContainsKey("before"))
        {
            if (!DateTime.TryParse(q["before"], System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed))
                return Results.BadRequest();
            before = parsed;
        }

        var max = Math.Clamp(int.TryParse(q["max"], out var n) ? n : 100, 1, 200);
        var db = call.Services.GetRequiredService<GameDbContext>();
        // the page after (OccurredAt, Id): entries of the same instant are not lost between two pages
        long? beforeId = long.TryParse(q["before-id"], out var bid) ? bid : null;
        var rows = await db.GmCommandLog.AsNoTracking()
            .Where(e => before == null || e.OccurredAt < before || (beforeId != null && e.OccurredAt == before && e.Id < beforeId))
            .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id).Take(max)
            .Select(e => new { e.Id, e.OccurredAt, e.PlayerName, e.Command, e.Target, Outcome = EF.Property<GmCommandResult>(e, "Result") })
            .ToListAsync(call.Token);
        return Results.Json(rows.Select(e => new ManagedGmCommand(e.Id, DateTime.SpecifyKind(e.OccurredAt, DateTimeKind.Utc), e.PlayerName,
            e.Command, e.Target, e.Outcome.ToString().ToLowerInvariant())), ManagementJson.Strict);
    }

    // ---- rankings (credential Site): what the site shows to everyone ---------------------------------------------

    private const int RankingCacheSeconds = 30;
    private const int RankingFailureSeconds = 5;
    private const int RankingMaxPage = 100;
    private const int RankingMaxOffset = 1000;
    private const int RankingTop = RankingMaxOffset + RankingMaxPage;

    // ponytail: twice the lines, so that the banned ones leave no hole; with more than 1,100 banned among the first 2,200 the list is only shorter
    private const int RankingRead = 2 * RankingTop;

    /// <summary>The site waits a few seconds for a ranking: an auth server that hangs must not take the ranking with it</summary>
    private static readonly TimeSpan BannedLimit = TimeSpan.FromSeconds(2);

    private readonly Top<RankedCharacter> _levelTop = new();
    private readonly Top<RankedGuild> _guildTop = new();
    private HashSet<Guid> _bannedPlayers = [], _bannedLeaders = []; // of the last read that worked

    /// <summary>
    /// The first 1,100 lines of one ranking, read once for everybody and kept 30 s: the pages are cut from this list, so a site
    /// that asks often (or with any offset) never becomes more than one indexed query per half minute. The read has a scope and a
    /// time limit of its own: it does not belong to the call that happened to start it.
    /// </summary>
    internal sealed class Top<T>
    {
        private readonly object _lock = new();
        private (DateTime At, Task<List<T>> Rows)? _hit;

#pragma warning disable VSTHRD003 // the shared task is started with a scope and a limit of its own
        public Task<List<T>> GetAsync(DateTime now, Func<Task<List<T>>> read)
        {
            lock (_lock)
            {
                // a failed read (the database is down) is kept a few seconds too, so each request does not start another
                if (_hit is { } h && h.At.AddSeconds(h.Rows.IsFaulted || h.Rows.IsCanceled ? RankingFailureSeconds : RankingCacheSeconds) > now) return h.Rows;
                var rows = read();
                _hit = (now, rows);
                return rows;
            }
        }
#pragma warning restore VSTHRD003
    }

    private async Task<IResult> PageAsync<T>(ManagementCall call, Top<T> top, Func<IServiceProvider, CancellationToken, Task<List<T>>> read,
        Func<T, int, T> rank)
    {
        var q = call.Http.Request.Query;
        if (q.ContainsKey("max") && !int.TryParse(q["max"], out _) || q.ContainsKey("offset") && !int.TryParse(q["offset"], out _)) return Results.BadRequest();
        var max = Math.Clamp(int.TryParse(q["max"], out var n) ? n : 50, 1, RankingMaxPage);
        var offset = Math.Clamp(int.TryParse(q["offset"], out var o) ? o : 0, 0, RankingMaxOffset);
        var scopes = call.Services.GetRequiredService<IServiceScopeFactory>();
#pragma warning disable VSTHRD003 // the shared read is started with a scope and a limit of its own, never with this call's
        var rows = await top.GetAsync(_time.GetUtcNow().UtcDateTime, async () =>
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var scope = scopes.CreateScope();
            return await read(scope.ServiceProvider, limit.Token);
        }).WaitAsync(call.Token);
#pragma warning restore VSTHRD003
        return Results.Json(rows.Skip(offset).Take(max).Select((r, i) => rank(r, offset + i + 1)).ToList(), ManagementJson.Strict);
    }

    private Task<IResult> LevelRankingAsync(ManagementCall call) => PageAsync(call, _levelTop, ReadLevelTopAsync, (r, rank) => r with { Rank = rank });

    private Task<IResult> GuildRankingAsync(ManagementCall call) => PageAsync(call, _guildTop, ReadGuildTopAsync, (r, rank) => r with { Rank = rank });

    /// <summary>By level, then experience, then who came first (the index of the table has this order). Staff characters (any permission group) and banned accounts are not in it</summary>
    private async Task<List<RankedCharacter>> ReadLevelTopAsync(IServiceProvider services, CancellationToken token)
    {
        var db = services.GetRequiredService<GameDbContext>();
        var rows = await db.Players.AsNoTracking().Where(x => !db.PermissionUsers.Any(u => u.PlayerId == x.Id))
            .OrderByDescending(x => x.Level).ThenByDescending(x => x.Experience).ThenBy(x => x.Id).Take(RankingRead)
            .Select(x => new { x.AccountId, x.Name, x.Level, x.PlayerClass, x.Empire, Guild = x.Guild == null ? null : x.Guild.Name }).ToListAsync(token);
        var banned = _bannedPlayers = await BannedAsync(services, "level", rows.Select(r => r.AccountId), _bannedPlayers, token);
        return [.. rows.Where(r => !banned.Contains(r.AccountId)).Take(RankingTop).Select(r => new RankedCharacter(0, r.Name, r.Level,
            Enum.IsDefined((EPlayerClass)r.PlayerClass) ? ((EPlayerClass)r.PlayerClass).ToString().ToLowerInvariant() : "?",
            r.Empire.ToString().ToLowerInvariant(), r.Guild))];
    }

    /// <summary>By level, then experience, then the older guild. Guilds with no member (a founding still waiting) are not in it, and one whose leader is banned shows without him</summary>
    private async Task<List<RankedGuild>> ReadGuildTopAsync(IServiceProvider services, CancellationToken token)
    {
        var db = services.GetRequiredService<GameDbContext>();
        var rows = await db.Guilds.AsNoTracking().Where(x => x.Members.Any())
            .OrderByDescending(x => x.Level).ThenByDescending(x => x.Experience).ThenBy(x => x.Id).Take(RankingTop)
            .Select(x => new { x.Name, x.Level, Members = x.Members.Count, Leader = x.Leader.Name, x.Leader.AccountId }).ToListAsync(token);
        var banned = _bannedLeaders = await BannedAsync(services, "guilds", rows.Select(r => r.AccountId), _bannedLeaders, token);
        return [.. rows.Select(r => new RankedGuild(0, r.Name, r.Level, r.Members, banned.Contains(r.AccountId) ? null : r.Leader))];
    }

    /// <summary>
    /// Of these accounts, the banned ones. The sanctions belong to the auth server, so they are asked for apart, once per read of a ranking. Without
    /// an answer the ranking goes out all the same, with the ones known from the last time: the log says so.
    /// </summary>
    private async Task<HashSet<Guid>> BannedAsync(IServiceProvider services, string ranking, IEnumerable<Guid> accounts, HashSet<Guid> last, CancellationToken token)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
            limit.CancelAfter(BannedLimit);
            var banned = (await services.GetRequiredService<ISanctionService>().BannedAmongAsync([.. accounts.Distinct()], limit.Token).WaitAsync(limit.Token)).ToHashSet();
            logger?.LogDebug("Ranking {Ranking}: the {Count} banned accounts among its lines are left out", ranking, banned.Count);
            return banned;
        }
        catch (Exception e) when (!token.IsCancellationRequested)
        {
            logger?.LogWarning(e, "Ranking {Ranking}: the bans could not be read; it is served leaving out only the {Count} banned accounts known from the last time", ranking, last.Count);
            return last;
        }
    }
}

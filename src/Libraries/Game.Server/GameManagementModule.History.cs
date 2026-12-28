using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API.Core.Models;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Management;

namespace Pallasite.Game;

/// <summary>A line of the item log. A null player is the ground, or nothing: before the item was made and after it was gone</summary>
public sealed record ManagedItemMovement(long Id, DateTime AtUtc, string Reason, Guid OperationId, Guid ItemId, uint Vnum, uint? PreviousVnum,
    int Count, int Events, uint? FromPlayerId, uint? ToPlayerId, Guid? RelatedItemId);

public sealed record ManagedYangMovement(long Id, DateTime AtUtc, string Reason, Guid OperationId, uint PlayerId, long Delta, long BalanceAfter, int Events);

public sealed record ManagedGuildMoneyMove(Guid Id, DateTime AtUtc, uint PlayerId, long Amount);

/// <summary>
/// The history of what items, yang and guild money did (S2-63), for the staff (credential Read). Every route is of one character, account, item
/// or guild: none goes over a whole table. Each read says who asks and why (<c>staff</c> and <c>reason</c>) and leaves a line in the server's log.
/// </summary>
public sealed partial class GameManagementModule
{
    private const int HistoryPage = 100, HistoryMaxPage = 200;

    /// <summary>More than an account can have: a bound on the queries of one call</summary>
    private const int HistoryCharacters = 10;

    private static void MapHistory(ManagementRoutes routes)
    {
        routes.Get("/characters/{id:long}/item-movements", ManagementScope.Read, call => ItemsOfAsync(call, "character", CharacterIdAsync));
        routes.Get("/characters/{id:long}/yang-movements", ManagementScope.Read, call => YangOfAsync(call, "character", CharacterIdAsync));
        routes.Get("/accounts/{id:guid}/item-movements", ManagementScope.Read, call => ItemsOfAsync(call, "account", AccountCharactersAsync));
        routes.Get("/accounts/{id:guid}/yang-movements", ManagementScope.Read, call => YangOfAsync(call, "account", AccountCharactersAsync));
        routes.Get("/items/{id:guid}/movements", ManagementScope.Read, ItemAsync);
        routes.Get("/guilds/{id:long}/money-moves", ManagementScope.Read, GuildMoneyAsync);
    }

    private static string RouteId(ManagementCall call) => (string)call.Http.Request.RouteValues["id"]!;

    /// <summary>The storage and the market have numbers of their own in the log: their lines are everybody's, not a character's</summary>
    private static Task<IReadOnlyList<uint>> CharacterIdAsync(ManagementCall call) =>
        Task.FromResult<IReadOnlyList<uint>>(uint.TryParse(RouteId(call), out var id) && id < WriteBehindQueue.MarketOwner ? [id] : []);

    /// <summary>The characters the account has now: the log knows players only, and a deleted character is read by its own id</summary>
    private static async Task<IReadOnlyList<uint>> AccountCharactersAsync(ManagementCall call)
    {
        var account = Guid.Parse(RouteId(call));
        return await call.Services.GetRequiredService<GameDbContext>().Players.AsNoTracking().Where(x => x.AccountId == account)
            .Select(x => x.Id).Take(HistoryCharacters).ToListAsync(call.Token);
    }

    private static async Task<IResult> ItemsOfAsync(ManagementCall call, string of, Func<ManagementCall, Task<IReadOnlyList<uint>>> players)
    {
        if (!TryAsk<long>(call, long.TryParse, out var ask)) return Results.BadRequest();
        Audit(call, "item movements", of, ask);
        var rows = await call.Services.GetRequiredService<IMovementRepository>().GetPlayerItemMovementsAsync(await players(call), ask.Page, call.Token);
        return Results.Json(rows.Select(To), ManagementJson.Strict);
    }

    private static async Task<IResult> YangOfAsync(ManagementCall call, string of, Func<ManagementCall, Task<IReadOnlyList<uint>>> players)
    {
        if (!TryAsk<long>(call, long.TryParse, out var ask)) return Results.BadRequest();
        Audit(call, "yang movements", of, ask);
        var rows = await call.Services.GetRequiredService<IMovementRepository>().GetYangMovementsAsync(await players(call), ask.Page, call.Token);
        return Results.Json(rows.Select(x => new ManagedYangMovement(x.Id, Utc(x.At), ReasonName(x.Reason), x.OperationId, x.PlayerId, x.Delta,
            x.BalanceAfter, x.Events)), ManagementJson.Strict);
    }

    private static async Task<IResult> ItemAsync(ManagementCall call)
    {
        if (!TryAsk<long>(call, long.TryParse, out var ask)) return Results.BadRequest();
        Audit(call, "movements", "item", ask);
        var rows = await call.Services.GetRequiredService<IMovementRepository>().GetItemMovementsAsync(Guid.Parse(RouteId(call)), ask.Page, call.Token);
        return Results.Json(rows.Select(To), ManagementJson.Strict);
    }

    /// <summary>The same pages over the index (guild, date); the id of a move is not a number</summary>
    private static async Task<IResult> GuildMoneyAsync(ManagementCall call)
    {
        if (!uint.TryParse(RouteId(call), out var guild) || !TryAsk<Guid>(call, Guid.TryParse, out var ask)) return Results.BadRequest();
        Audit(call, "money moves", "guild", ask);
        var db = call.Services.GetRequiredService<GameDbContext>();
        var moves = db.GuildMoneyMoves.AsNoTracking().Where(x => x.GuildId == guild);
        if (ask.BeforeGuid is { } before)
        {
            var at = await db.GuildMoneyMoves.Where(x => x.Id == before).Select(x => (DateTime?)x.At).FirstOrDefaultAsync(call.Token);
            if (at is not { } t) return Results.Json(Array.Empty<ManagedGuildMoneyMove>(), ManagementJson.Strict);
            moves = moves.Where(x => x.At <= t && (x.At < t || x.Id.CompareTo(before) < 0));
        }

        if (ask.Page.From is { } from) moves = moves.Where(x => x.At >= from);
        if (ask.Page.To is { } to) moves = moves.Where(x => x.At < to);
        var rows = await moves.OrderByDescending(x => x.At).ThenByDescending(x => x.Id).Take(ask.Page.Limit).ToListAsync(call.Token);
        return Results.Json(rows.Select(x => new ManagedGuildMoneyMove(x.Id, Utc(x.At), x.PlayerId, x.Amount)), ManagementJson.Strict);
    }

    private static ManagedItemMovement To(ItemMovement x) => new(x.Id, Utc(x.At), ReasonName(x.Reason), x.OperationId, x.ItemId, x.Vnum,
        x.PreviousVnum, x.Count, x.Events, x.FromPlayerId, x.ToPlayerId, x.RelatedItemId);

    private static DateTime Utc(DateTime at) => DateTime.SpecifyKind(at, DateTimeKind.Utc);

    private static string ReasonName(short reason) => ((MoveReason)reason).ToString();

    private delegate bool Parse<T>(string? text, out T value);

    private readonly record struct Ask(string Staff, string Why, MovementPage Page, Guid? BeforeGuid);

    /// <summary>The query of a history route; false for anything that is there and cannot be read, or without who asks and why</summary>
    private static bool TryAsk<TId>(ManagementCall call, Parse<TId> parse, out Ask ask) where TId : struct
    {
        ask = default;
        var q = call.Http.Request.Query;
        if (Line(q["staff"], 64) is not { } staff || Line(q["reason"], 200) is not { } why) return false;
        object? before = null;
        if (q.ContainsKey("before-id"))
        {
            if (!parse(q["before-id"], out var id)) return false;
            before = id;
        }

        if (!TryInstant(q, "from", out var from) || !TryInstant(q, "to", out var to)) return false;
        var max = HistoryPage;
        if (q.ContainsKey("max") && !int.TryParse(q["max"], out max)) return false;
        ask = new Ask(staff, why, new MovementPage(Math.Clamp(max, 1, HistoryMaxPage), before as long?, from, to), before as Guid?);
        return true;
    }

    private static bool TryInstant(IQueryCollection q, string name, out DateTime? instant)
    {
        instant = null;
        if (!q.ContainsKey(name)) return true;
        if (!DateTime.TryParse(q[name], CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed))
            return false;
        instant = parsed;
        return true;
    }

    /// <summary>A text that goes to the log: one line, no control or direction characters, cut to its size; null when nothing is left</summary>
    private static string? Line(string? text, int max)
    {
        var clean = string.Concat((text ?? "").Where(c => char.GetUnicodeCategory(c) is not (UnicodeCategory.Control or UnicodeCategory.Format or
            UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator))).Trim();
        return clean.Length == 0 ? null : clean.Length <= max ? clean : clean[..max];
    }

    private static void Audit(ManagementCall call, string what, string of, Ask ask) =>
        call.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Pallasite.Game.Management").LogInformation(
            "The {What} of {Of} {Id} were read with the credential Read by {Staff}: {Reason}", what, of, RouteId(call), ask.Staff, ask.Why);
}

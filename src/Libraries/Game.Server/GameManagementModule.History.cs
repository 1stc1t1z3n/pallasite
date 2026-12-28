using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.Cache;
using Pallasite.Core.Networking;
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
/// A read can cost a few queries: only <c>Management:HistoryReads:AtOnce</c> (2) run at one time, so the database connections of the game are
/// left to it, and <c>Management:HistoryReads:PerHour</c> (600) in one hour, for the whole staff together.
/// </summary>
public sealed partial class GameManagementModule : IDisposable
{
    private const int HistoryPage = 100, HistoryMaxPage = 200;

    /// <summary>More than an account can have: a bound on the queries of one call</summary>
    private const int HistoryCharacters = 10;

    private static readonly TimeSpan HistoryWait = TimeSpan.FromSeconds(2);
    private SemaphoreSlim? _historySlots;

    internal SemaphoreSlim HistorySlots => LazyInitializer.EnsureInitialized(ref _historySlots, () =>
    {
        var atOnce = Math.Max(1, configuration.GetValue("Management:HistoryReads:AtOnce", 2));
        return new SemaphoreSlim(atOnce, atOnce);
    });

    public void Dispose() => _historySlots?.Dispose();

    private void MapHistory(ManagementRoutes routes)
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
            .OrderBy(x => x.Id).Select(x => x.Id).Take(HistoryCharacters).ToListAsync(call.Token);
    }

    private static IMovementRepository Log(ManagementCall call) => call.Services.GetRequiredService<IMovementRepository>();

    private Task<IResult> ItemsOfAsync(ManagementCall call, string of, Func<ManagementCall, Task<IReadOnlyList<uint>>> players) =>
        HistoryAsync<long>(call, "item movements", of, long.TryParse, async ask => Results.Json(
            (await Log(call).GetPlayerItemMovementsAsync(await players(call), ask.Page, call.Token)).Select(To), ManagementJson.Strict));

    private Task<IResult> YangOfAsync(ManagementCall call, string of, Func<ManagementCall, Task<IReadOnlyList<uint>>> players) =>
        HistoryAsync<long>(call, "yang movements", of, long.TryParse, async ask => Results.Json(
            (await Log(call).GetYangMovementsAsync(await players(call), ask.Page, call.Token)).Select(x => new ManagedYangMovement(x.Id, Utc(x.At),
                ReasonName(x.Reason), x.OperationId, x.PlayerId, x.Delta, x.BalanceAfter, x.Events)), ManagementJson.Strict));

    private Task<IResult> ItemAsync(ManagementCall call) =>
        HistoryAsync<long>(call, "movements", "item", long.TryParse, async ask => Results.Json(
            (await Log(call).GetItemMovementsAsync(Guid.Parse(RouteId(call)), ask.Page, call.Token)).Select(To), ManagementJson.Strict));

    private Task<IResult> GuildMoneyAsync(ManagementCall call)
    {
        if (!uint.TryParse(RouteId(call), out var guild)) return Task.FromResult(Results.BadRequest());
        return HistoryAsync<Guid>(call, "money moves", "guild", Guid.TryParse, async ask => Results.Json(
            (await Log(call).GetGuildMoneyMovesAsync(guild, ask.Page, ask.BeforeGuid, call.Token))
            .Select(x => new ManagedGuildMoneyMove(x.Id, Utc(x.At), x.PlayerId, x.Amount)), ManagementJson.Strict));
    }

    /// <summary>What every history route does around its read: the query, the two ceilings and the lines of the log</summary>
    private async Task<IResult> HistoryAsync<TId>(ManagementCall call, string what, string of, Parse<TId> parse, Func<Ask, Task<IResult>> read)
        where TId : struct
    {
        if (!TryAsk(call, parse, out var ask)) return Results.BadRequest();
        var log = call.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Pallasite.Game.Management");
        var page = ask.Page;
        var asked = string.Create(CultureInfo.InvariantCulture,
            $"{what} of {of} {RouteId(call)} (from {page.From:O} to {page.To:O}, before {(object?)page.BeforeId ?? ask.BeforeGuid}, max {page.Limit})");
        var slots = HistorySlots;
        if (!await slots.WaitAsync(HistoryWait, call.Token))
        {
            log.LogWarning("Too many history reads at one time: refused {Asked}, asked by {Staff}: {Reason}", asked, ask.Staff, ask.Why);
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        try
        {
            var perHour = configuration.GetValue("Management:HistoryReads:PerHour", 600);
            if (await CountWindow.CountAsync(call.Services.GetRequiredService<ICacheManager>().Shared, "staff-history", TimeSpan.FromHours(1),
                    _time.GetUtcNow()) > perHour)
            {
                log.LogWarning("Over the {PerHour} history reads of an hour: refused {Asked}, asked by {Staff}: {Reason}", perHour, asked, ask.Staff, ask.Why);
                return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            }

            log.LogInformation("The credential Read asks for the {Asked} by {Staff}: {Reason}", asked, ask.Staff, ask.Why);
            return await read(ask);
        }
        catch (Exception e)
        {
            log.LogWarning("The read of the {Asked}, asked by {Staff}, failed ({Error})", asked, ask.Staff, e.GetType().Name);
            throw;
        }
        finally
        {
            slots.Release();
        }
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
        if (LogText.Clean(q["staff"], 64) is not { } staff || LogText.Clean(q["reason"], 200) is not { } why) return false;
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
}

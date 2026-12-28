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
/// or guild: none goes over a whole table. What is asked goes in the JSON body of a POST, never in the address: who asks and why (<c>staff</c> and
/// <c>reason</c>) stay out of what proxies write down, and each read leaves a line in the server's log, or is refused when that line would not be written.
/// A read can cost a few queries: only <c>Management:HistoryReads:AtOnce</c> (2) run at one time, so the game's database is left to it, and
/// <c>Management:HistoryReads:PerHour</c> (600) in one hour, for the whole staff together.
/// </summary>
public sealed partial class GameManagementModule : IDisposable
{
    private const int HistoryPage = 100, HistoryMaxPage = 200;

    /// <summary>More than an account can have: a bound on the queries of one call</summary>
    private const int HistoryCharacters = 10;

    private const int HistoryMaxBody = 2048;
    private static readonly TimeSpan HistoryWait = TimeSpan.FromSeconds(2), HistoryCountWait = TimeSpan.FromSeconds(2);
    private SemaphoreSlim? _historySlots;

    internal SemaphoreSlim HistorySlots => LazyInitializer.EnsureInitialized(ref _historySlots, () =>
    {
        var atOnce = HistorySetting("AtOnce", 2, 10);
        return new SemaphoreSlim(atOnce, atOnce);
    });

    public void Dispose() => _historySlots?.Dispose();

    private int HistorySetting(string name, int usual, int most) => Math.Clamp(configuration.GetValue("Management:HistoryReads:" + name, usual), 1, most);

    private void MapHistory(ManagementRoutes routes)
    {
        Post("/characters/{id:long}/item-movements", call => ItemsOfAsync(call, "character", CharacterIdAsync));
        Post("/characters/{id:long}/yang-movements", call => YangOfAsync(call, "character", CharacterIdAsync));
        Post("/accounts/{id:guid}/item-movements", call => ItemsOfAsync(call, "account", AccountCharactersAsync));
        Post("/accounts/{id:guid}/yang-movements", call => YangOfAsync(call, "account", AccountCharactersAsync));
        Post("/items/{id:guid}/movements", ItemAsync);
        Post("/guilds/{id:long}/money-moves", GuildMoneyAsync);

        void Post(string path, Func<ManagementCall, Task<IResult>> handler) => routes.Post(path, ManagementScope.Read, handler, HistoryMaxBody);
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
        HistoryAsync<long>(call, "item movements", of, async ask => Results.Json(
            (await Log(call).GetPlayerItemMovementsAsync(await players(call), ask.Page, call.Token)).Select(To), ManagementJson.Strict));

    private Task<IResult> YangOfAsync(ManagementCall call, string of, Func<ManagementCall, Task<IReadOnlyList<uint>>> players) =>
        HistoryAsync<long>(call, "yang movements", of, async ask => Results.Json(
            (await Log(call).GetYangMovementsAsync(await players(call), ask.Page, call.Token)).Select(x => new ManagedYangMovement(x.Id, Utc(x.At),
                ReasonName(x.Reason), x.OperationId, x.PlayerId, x.Delta, x.BalanceAfter, x.Events)), ManagementJson.Strict));

    private Task<IResult> ItemAsync(ManagementCall call) =>
        HistoryAsync<long>(call, "movements", "item", async ask => Results.Json(
            (await Log(call).GetItemMovementsAsync(Guid.Parse(RouteId(call)), ask.Page, call.Token)).Select(To), ManagementJson.Strict));

    private Task<IResult> GuildMoneyAsync(ManagementCall call)
    {
        if (!uint.TryParse(RouteId(call), out var guild)) return Task.FromResult(Results.BadRequest());
        return HistoryAsync<Guid>(call, "money moves", "guild", async ask => Results.Json(
            (await Log(call).GetGuildMoneyMovesAsync(guild, ask.Page, ask.BeforeGuid, call.Token))
            .Select(x => new ManagedGuildMoneyMove(x.Id, Utc(x.At), x.PlayerId, x.Amount)), ManagementJson.Strict));
    }

    /// <summary>What every history route does around its read: the body, the two ceilings and the lines of the log</summary>
    private async Task<IResult> HistoryAsync<TId>(ManagementCall call, string what, string of, Func<Ask, Task<IResult>> read)
        where TId : struct
    {
        var log = call.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Pallasite.Game.Management");
        if (!log.IsEnabled(LogLevel.Information))
        {
            log.LogWarning("History reads are refused: the log category Pallasite.Game.Management is not written at Information");
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        if (await AskedAsync<TId>(call) is not { } ask) return Results.BadRequest();
        var page = ask.Page;
        var asked = string.Create(CultureInfo.InvariantCulture,
            $"{what} of {of} {RouteId(call)} (from {page.From:O} to {page.To:O}, before {(object?)page.BeforeId ?? ask.BeforeGuid}, max {page.Limit})");

        // the hour before the place: who is over it takes no place from another
        var perHour = HistorySetting("PerHour", 600, 10_000);
        var now = _time.GetUtcNow();
        long count;
        try
        {
            count = await CountWindow.CountAsync(call.Services.GetRequiredService<ICacheManager>().Shared, "staff-history", TimeSpan.FromHours(1), now)
                .AsTask().WaitAsync(HistoryCountWait, call.Token);
        }
        catch (Exception e) when (!call.Token.IsCancellationRequested)
        {
            log.LogWarning("The history reads could not be counted ({Error}): refused {Asked}, asked by {Staff}: {Reason}", e.GetType().Name, asked, ask.Staff, ask.Why);
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }

        if (count > perHour)
        {
            log.LogWarning("Over the {PerHour} history reads of an hour: refused {Asked}, asked by {Staff}: {Reason}", perHour, asked, ask.Staff, ask.Why);
            return TooMany(call, 3600 - now.ToUnixTimeSeconds() % 3600);
        }

        var slots = HistorySlots;
        if (!await slots.WaitAsync(HistoryWait, call.Token))
        {
            log.LogWarning("Too many history reads at one time: refused {Asked}, asked by {Staff}: {Reason}", asked, ask.Staff, ask.Why);
            return TooMany(call, (long)HistoryWait.TotalSeconds);
        }

        try
        {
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

    private static IResult TooMany(ManagementCall call, long seconds)
    {
        call.Http.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
        return Results.StatusCode(StatusCodes.Status429TooManyRequests);
    }

    private static ManagedItemMovement To(ItemMovement x) => new(x.Id, Utc(x.At), ReasonName(x.Reason), x.OperationId, x.ItemId, x.Vnum,
        x.PreviousVnum, x.Count, x.Events, x.FromPlayerId, x.ToPlayerId, x.RelatedItemId);

    private static DateTime Utc(DateTime at) => DateTime.SpecifyKind(at, DateTimeKind.Utc);

    private static string ReasonName(short reason) => ((MoveReason)reason).ToString();

    private sealed record HistoryRequest<TId>(string Staff, string Reason, TId? BeforeId = null, DateTime? From = null, DateTime? To = null,
        int? Max = null) where TId : struct;

    private readonly record struct Ask(string Staff, string Why, MovementPage Page, Guid? BeforeGuid);

    /// <summary>The body of a history route; null for anything that cannot be read, or without who asks and why</summary>
    private static async Task<Ask?> AskedAsync<TId>(ManagementCall call) where TId : struct
    {
        if (!call.Http.Request.HasJsonContentType() || await ManagementJson.ReadAsync<HistoryRequest<TId>>(call.Http) is not { } body ||
            LogText.Clean(body.Staff, 64) is not { } staff || LogText.Clean(body.Reason, 200) is not { } why) return null;
        object? before = body.BeforeId;
        var page = new MovementPage(Math.Clamp(body.Max ?? HistoryPage, 1, HistoryMaxPage), before as long?, Instant(body.From), Instant(body.To));
        return new Ask(staff, why, page, before as Guid?);
    }

    /// <summary>A time without an offset is UTC</summary>
    private static DateTime? Instant(DateTime? at) => at is not { } x ? null
        : x.Kind == DateTimeKind.Local ? x.ToUniversalTime() : DateTime.SpecifyKind(x, DateTimeKind.Utc);
}

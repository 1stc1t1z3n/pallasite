using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Core.Models;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Persistence.Entities.Guilds;
using Xunit;

namespace E2E;

/// <summary>S2-63: the item and yang movements and the guild's money moves, read through the management API</summary>
public sealed partial class ManagementApiTests
{
    private static Dictionary<string, object> Asked(params (string Key, object Value)[] more)
    {
        var body = new Dictionary<string, object> { ["staff"] = "Ana", ["reason"] = "theft report" };
        foreach (var (key, value) in more) body[key] = value;
        return body;
    }

    private static Task<HttpResponseMessage> AskAsync(HttpClient http, string route, object body, CancellationToken ct) =>
        http.PostAsJsonAsync("/management/v1" + route, body, ct);

    private static async Task<JsonElement[]> RowsAsync(HttpClient http, string route, CancellationToken ct, object? body = null)
    {
        using var response = await AskAsync(http, route, body ?? Asked(), ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, route);
        return [.. (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).EnumerateArray()];
    }

    private static long[] Ids(IEnumerable<JsonElement> rows) => [.. rows.Select(r => r.GetProperty("id").GetInt64())];

    [Fact]
    public async Task TheHistoryRoutes_AreOfTheReadCredential_AskWhoAndWhy_AndShowAPlayedMovementAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, port) = await StartAsync();
        await using var _ = server;
        var (bot, character) = await server.EnterGameAsync("historia", "Historia", ct);
        await using var __ = bot;
        var player = server.Player("Historia");
        var given = await server.GiveItemAsync(player, TestServer.Sword);
        await server.Services.GetRequiredService<WriteBehindQueue>().FlushAsync();
        var account = player.Player.AccountId;
        string[] routes =
        [
            $"/characters/{character.Id}/item-movements", $"/characters/{character.Id}/yang-movements", $"/accounts/{account}/item-movements",
            $"/accounts/{account}/yang-movements", $"/items/{given.Id}/movements", "/guilds/1/money-moves",
        ];
        using var none = Client(port, null);
        using var site = Client(port, Site);
        using var command = Client(port, Command);
        using var read = Client(port, Read);

        foreach (var route in routes)
        {
            (await AskAsync(none, route, Asked(), ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized, route);
            (await AskAsync(site, route, Asked(), ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, route);
            (await AskAsync(command, route, Asked(), ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, route);
            (await AskAsync(read, route, Asked(), ct)).StatusCode.Should().Be(HttpStatusCode.OK, route);
            object[] bad =
            [
                new { }, new { staff = "Ana" }, new { reason = "x" }, Asked(("max", "many")), Asked(("beforeId", "x")), Asked(("from", "yesterday")),
                Asked(("before-id", 1)), // a name that is not one of the body's
            ];
            foreach (var body in bad)
                (await AskAsync(read, route, body, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest, route + JsonSerializer.Serialize(body));
            (await read.GetAsync($"/management/v1{route}?staff=Ana&reason=x", ct)).StatusCode.Should().Be(HttpStatusCode.NotFound, "nothing is asked in the address");
        }

        var line = (await RowsAsync(read, $"/items/{given.Id}/movements", ct)).Should().ContainSingle().Subject;
        line.GetProperty("toPlayerId").GetUInt32().Should().Be(character.Id);
        line.GetProperty("vnum").GetUInt32().Should().Be(TestServer.Sword);
        line.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["id", "atUtc", "reason", "operationId", "itemId", "vnum", "previousVnum",
            "count", "events", "fromPlayerId", "toPlayerId", "relatedItemId"], "ids and numbers, no name, address or key");
        Ids(await RowsAsync(read, $"/accounts/{account}/item-movements", ct)).Should().Contain(line.GetProperty("id").GetInt64());
        (await RowsAsync(read, $"/items/{Guid.Empty}/movements", ct)).Should().BeEmpty("the totals of everybody are not an item");
        (await RowsAsync(read, $"/characters/{WriteBehindQueue.StorageOwner}/item-movements", ct)).Should().BeEmpty("the storage is not a character");
        server.Logs.Should().Contain(l => l.Contains("item movements of account", StringComparison.Ordinal) && l.Contains("max 100)", StringComparison.Ordinal) &&
                                          l.Contains("by Ana: theft report", StringComparison.Ordinal));
        foreach (var nothing in new[] { "\u3164\u3164", "\u200B", "..." }) // Hangul fillers, a zero width space, only dots
            (await AskAsync(read, $"/items/{given.Id}/movements", new { staff = "Ana", reason = nothing }, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest, nothing);
    }

    [Fact]
    public async Task HistoryReads_HaveACeilingAtOneTime_AndOneAnHourAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, port) = await StartAsync(extra: new() { ["Management:HistoryReads:AtOnce"] = "1", ["Management:HistoryReads:PerHour"] = "2" });
        await using var _ = server;
        using var read = Client(port, Read);
        const string route = "/guilds/1/money-moves";
        var slots = server.Services.GetServices<Pallasite.Management.IManagementModule>().OfType<Pallasite.Game.GameManagementModule>().Single().HistorySlots;

        await slots.WaitAsync(ct); // a read that is still running
        var refused = await AskAsync(read, route, Asked(), ct); // the first of the hour: it counts, then finds no place
        refused.StatusCode.Should().Be(HttpStatusCode.TooManyRequests, "the one place is taken");
        refused.Headers.RetryAfter!.Delta.Should().Be(TimeSpan.FromSeconds(2));
        slots.Release();
        (await AskAsync(read, route, Asked(), ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        refused = await AskAsync(read, route, Asked(), ct);
        refused.StatusCode.Should().Be(HttpStatusCode.TooManyRequests, "two an hour here, the refused one among them");
        refused.Headers.RetryAfter!.Delta.Should().BePositive().And.BeLessThanOrEqualTo(TimeSpan.FromHours(1));
        server.Logs.Should().Contain(l => l.Contains("history reads of an hour", StringComparison.Ordinal));
    }

    [Fact]
    public async Task HistoryReads_AreRefused_WhenTheyCannotBeCountedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, port) = await StartAsync();
        await using var _ = server;
        using var read = Client(port, Read);
        var shared = server.Services.GetRequiredService<Pallasite.API.ICacheManager>().Shared;
        // what stands where the count is cannot be counted: of this hour and of the next, in case it turns
        foreach (var at in new[] { DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddHours(1) })
            await shared.SetAsync(Pallasite.Core.Networking.CountWindow.Key("staff-history", TimeSpan.FromHours(1), at), "not a number");

        (await AskAsync(read, "/guilds/1/money-moves", Asked(), ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task HistoryReads_AreRefused_WhenTheirLineWouldNotBeWrittenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, port) = await StartAsync(extra: new() { ["Logging:LogLevel:Pallasite.Game.Management"] = "Warning" });
        await using var _ = server;
        using var read = Client(port, Read);

        (await AskAsync(read, "/guilds/1/money-moves", Asked(), ct)).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public async Task TheHistory_PagesNewestFirst_ByDateAndId_WithinThePeriodAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, port) = await StartAsync();
        await using var _ = server;
        const uint me = 900_001, other = 900_002;
        var day = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        var guildMoves = Enumerable.Range(0, 5).Select(i => new GuildMoneyMove { Id = Guid.NewGuid(), GuildId = 77, PlayerId = me, Amount = i, At = day.AddDays(i / 2) }).ToList();
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            // ids out of the order of the dates, two of one instant, both sides and a line that is on both
            (long Id, int Days, uint? From, uint? To)[] lines = [(1001, 0, me, null), (1002, 2, null, me), (1003, 1, me, other), (1004, 1, other, me), (1005, 3, me, me), (1006, 3, other, null)];
            db.ItemMovements.AddRange(lines.Select(x => new ItemMovement { Id = x.Id, At = day.AddDays(x.Days), Reason = (short)MoveReason.Trade, ItemId = Guid.NewGuid(), Count = 1, FromPlayerId = x.From, ToPlayerId = x.To }));
            db.YangMovements.AddRange(Enumerable.Range(0, 5).Select(i => new YangMovement { Id = 2001 + i, At = day.AddDays(i / 2), Reason = (short)MoveReason.ShopSold, PlayerId = me, Delta = i }));
            db.GuildMoneyMoves.AddRange(guildMoves);
            await db.SaveChangesAsync(ct);
        }

        using var read = Client(port, Read);

        async Task<List<string>> AllAsync(string path, int size)
        {
            var seen = new List<string>();
            object? before = null;
            for (var page = 0; page < 10; page++)
            {
                var body = Asked(("max", size));
                if (before is not null) body["beforeId"] = before;
                var rows = await RowsAsync(read, path, ct, body);
                if (rows.Length == 0) break;
                rows.Length.Should().BeLessThanOrEqualTo(size);
                seen.AddRange(rows.Select(r => r.GetProperty("id").ToString()));
                before = rows[^1].GetProperty("id");
            }

            return seen;
        }

        (await AllAsync($"/characters/{me}/item-movements", 2)).Should().Equal("1005", "1002", "1004", "1003", "1001");
        (await AllAsync($"/characters/{me}/yang-movements", 2)).Should().Equal("2005", "2004", "2003", "2002", "2001");
        var guild = await AllAsync("/guilds/77/money-moves", 2);
        guild.Should().BeEquivalentTo(guildMoves.Select(m => m.Id.ToString())).And.OnlyHaveUniqueItems().And.HaveCount(5);
        guild.Select(id => guildMoves.Single(m => m.Id.ToString() == id).At).Should().BeInDescendingOrder("newest first");
        // a cursor that is somebody else's line gives only the asked character's lines
        Ids(await RowsAsync(read, $"/characters/{other}/item-movements", ct, Asked(("beforeId", 1005)))).Should().Equal(1004, 1003);
        var period = Asked(("from", day.AddDays(1)), ("to", day.AddDays(3)));
        Ids(await RowsAsync(read, $"/characters/{me}/item-movements", ct, period)).Should().Equal(1002, 1004, 1003);
        Ids(await RowsAsync(read, $"/characters/{me}/item-movements", ct, Asked(("beforeId", 999999)))).Should().BeEmpty("a line that is not there has nothing older");
        (await RowsAsync(read, $"/characters/{me}/item-movements", ct, Asked(("max", 100000)))).Should().HaveCount(5);
    }
}

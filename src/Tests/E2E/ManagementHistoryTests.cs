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
    private const string Ask = "staff=Ana&reason=theft%20report";

    private static async Task<JsonElement[]> RowsAsync(HttpClient http, string path, CancellationToken ct) =>
        [.. (await http.GetFromJsonAsync<JsonElement>("/management/v1" + path, ct)).EnumerateArray()];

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
            var url = $"/management/v1{route}?{Ask}";
            (await none.GetAsync(url, ct)).StatusCode.Should().Be(HttpStatusCode.Unauthorized, route);
            (await site.GetAsync(url, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, route);
            (await command.GetAsync(url, ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden, route);
            (await read.GetAsync(url, ct)).StatusCode.Should().Be(HttpStatusCode.OK, route);
            foreach (var bad in new[] { "", "?staff=Ana", "?reason=x", $"?{Ask}&max=many", $"?{Ask}&before-id=x", $"?{Ask}&from=yesterday" })
                (await read.GetAsync("/management/v1" + route + bad, ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest, route + bad);
        }

        var line = (await RowsAsync(read, $"/items/{given.Id}/movements?{Ask}", ct)).Should().ContainSingle().Subject;
        line.GetProperty("toPlayerId").GetUInt32().Should().Be(character.Id);
        line.GetProperty("vnum").GetUInt32().Should().Be(TestServer.Sword);
        line.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo(["id", "atUtc", "reason", "operationId", "itemId", "vnum", "previousVnum",
            "count", "events", "fromPlayerId", "toPlayerId", "relatedItemId"], "ids and numbers, no name, address or key");
        Ids(await RowsAsync(read, $"/accounts/{account}/item-movements?{Ask}", ct)).Should().Contain(line.GetProperty("id").GetInt64());
        (await RowsAsync(read, $"/items/{Guid.Empty}/movements?{Ask}", ct)).Should().BeEmpty("the totals of everybody are not an item");
        (await RowsAsync(read, $"/characters/{WriteBehindQueue.StorageOwner}/item-movements?{Ask}", ct)).Should().BeEmpty("the storage is not a character");
        server.Logs.Should().Contain(l => l.Contains("item movements of account", StringComparison.Ordinal) && l.Contains("max 100)", StringComparison.Ordinal) &&
                                          l.Contains("by Ana: theft report", StringComparison.Ordinal));
        foreach (var nothing in new[] { "%E3%85%A4%E3%85%A4", "%E2%80%8B", "..." }) // Hangul fillers, a zero width space, only dots
            (await read.GetAsync($"/management/v1/items/{given.Id}/movements?staff=Ana&reason={nothing}", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest, nothing);
    }

    [Fact]
    public async Task HistoryReads_HaveACeilingAtOneTime_AndOneAnHourAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, port) = await StartAsync(extra: new() { ["Management:HistoryReads:AtOnce"] = "1", ["Management:HistoryReads:PerHour"] = "2" });
        await using var _ = server;
        using var read = Client(port, Read);
        var url = $"/management/v1/guilds/1/money-moves?{Ask}";
        var slots = server.Services.GetServices<Pallasite.Management.IManagementModule>().OfType<Pallasite.Game.GameManagementModule>().Single().HistorySlots;

        await slots.WaitAsync(ct); // a read that is still running
        (await read.GetAsync(url, ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests, "the one place is taken");
        slots.Release();
        (await read.GetAsync(url, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await read.GetAsync(url, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await read.GetAsync(url, ct)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests, "two an hour here");
        server.Logs.Should().Contain(l => l.Contains("history reads of an hour", StringComparison.Ordinal));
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
            var cursor = "";
            for (var page = 0; page < 10; page++)
            {
                var rows = await RowsAsync(read, $"{path}?{Ask}&max={size}{cursor}", ct);
                if (rows.Length == 0) break;
                rows.Length.Should().BeLessThanOrEqualTo(size);
                seen.AddRange(rows.Select(r => r.GetProperty("id").ToString()));
                cursor = $"&before-id={rows[^1].GetProperty("id")}";
            }

            return seen;
        }

        (await AllAsync($"/characters/{me}/item-movements", 2)).Should().Equal("1005", "1002", "1004", "1003", "1001");
        (await AllAsync($"/characters/{me}/yang-movements", 2)).Should().Equal("2005", "2004", "2003", "2002", "2001");
        var guild = await AllAsync("/guilds/77/money-moves", 2);
        guild.Should().BeEquivalentTo(guildMoves.Select(m => m.Id.ToString())).And.OnlyHaveUniqueItems().And.HaveCount(5);
        guild.Select(id => guildMoves.Single(m => m.Id.ToString() == id).At).Should().BeInDescendingOrder("newest first");
        // a cursor that is somebody else's line gives only the asked character's lines
        Ids(await RowsAsync(read, $"/characters/{other}/item-movements?{Ask}&before-id=1005", ct)).Should().Equal(1004, 1003);
        var period = $"from={Uri.EscapeDataString(day.AddDays(1).ToString("O"))}&to={Uri.EscapeDataString(day.AddDays(3).ToString("O"))}";
        Ids(await RowsAsync(read, $"/characters/{me}/item-movements?{Ask}&{period}", ct)).Should().Equal(1002, 1004, 1003);
        Ids(await RowsAsync(read, $"/characters/{me}/item-movements?{Ask}&before-id=999999", ct)).Should().BeEmpty("a line that is not there has nothing older");
        (await RowsAsync(read, $"/characters/{me}/item-movements?{Ask}&max=100000", ct)).Should().HaveCount(5);
    }
}

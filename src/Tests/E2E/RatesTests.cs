using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game.Extensions;
using Pallasite.HeadlessClient;
using Pallasite.Management;
using Xunit;

namespace E2E;

/// <summary>BAL-01: the experience rate of the configuration, in the kill and in the management API's status</summary>
public sealed class RatesTests
{
    private const string Site = "site-credential-0123456789abcdefghijk";

    private static readonly Dictionary<string, string?> Config = new()
    {
        ["Management:Address"] = "http://127.0.0.1:0",
        ["Management:Credentials:Site"] = Site,
    };

    private static async Task<JsonElement> StatusAsync(TestServer server, CancellationToken ct)
    {
        var port = server.Services.GetServices<IHostedService>().OfType<ManagementServer>().Single().Port!.Value;
        using var site = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        site.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Site);
        return await site.GetFromJsonAsync<JsonElement>("/management/v1/status", ct);
    }

    private static List<(int From, int Rate)> Bands(JsonElement status) =>
        [.. status.GetProperty("rates").GetProperty("exp").EnumerateArray()
            .Select(b => (b.GetProperty("from").GetInt32(), b.GetProperty("rate").GetInt32()))];

    private static void Launch(GameOptions o) => o.Rates.Exp =
        [new ExpRateBand { From = 1, Rate = 250 }, new ExpRateBand { From = 70, Rate = 200 }, new ExpRateBand { From = 99, Rate = 100 }];

    [Fact]
    public async Task AKillAtLevel1_GivesTheLaunchRate_AndTheStatusShowsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = Launch, Configuration = Config };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("taxado", "Taxado", ct);
        await using var _ = bot;
        var player = server.Player("Taxado");
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);

        await TestServer.KillAsync(bot, player, dog, ct, 0);

        // 15 XP of the dog x2.5, cut: 37
        var points = await bot.WaitForAsync<CharacterPoints>(p => p.Points[(int)EPoint.EXPERIENCE] > 0, HeadlessClient.DefaultTimeout, ct);
        points.Points[(int)EPoint.EXPERIENCE].Should().Be(37);

        Bands(await StatusAsync(server, ct)).Should().Equal((1, 250), (70, 200), (99, 100));
    }

    [Fact]
    public async Task WithoutConfiguration_TheStatusShowsX1ForEveryLevelAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { Configuration = Config };
        await server.InitializeAsync();
        Bands(await StatusAsync(server, ct)).Should().Equal((0, 100));
    }
}

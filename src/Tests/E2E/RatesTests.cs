using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Sash;
using Pallasite.Game.World.Entities;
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

        // 15 XP of the dog x2.5 is 37, and a kill gives at most a tenth of the 300 that level 1 needs (BAL-04)
        var points = await bot.WaitForAsync<CharacterPoints>(p => p.Points[(int)EPoint.EXPERIENCE] > 0, HeadlessClient.DefaultTimeout, ct);
        points.Points[(int)EPoint.EXPERIENCE].Should().Be(30);

        Bands(await StatusAsync(server, ct)).Should().Equal((1, 250), (70, 200), (99, 100));
    }

    [Fact]
    public async Task WithoutConfiguration_TheStatusShowsX1ForEveryLevelAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { Configuration = Config };
        await server.InitializeAsync();
        var status = await StatusAsync(server, ct);
        Bands(status).Should().Equal((0, 100));
        var rates = status.GetProperty("rates");
        (rates.GetProperty("item").GetInt32(), rates.GetProperty("goldDrop").GetInt32(), rates.GetProperty("goldAmount").GetInt32())
            .Should().Be((100, 100, 100), "no configuration: x1");
        status.GetProperty("sash").GetProperty("maxAbsorption").GetInt32().Should().Be(20);
    }

    /// <summary>BAL-11: with the cap at 12, the combination of two 11 % sashes stops at 12 and the status shows the cap</summary>
    [Fact]
    public async Task TheSashCombination_StopsAtTheConfiguredCap_AndTheStatusShowsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Sash.MaxAbsorption = 12, Configuration = Config };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("faixa", "Faixa", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Faixa");
        var npc = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, HeadlessClient.DefaultTimeout, ct);
        var first = await server.GiveItemAsync(player, TestServer.Sash, s => s.Sockets[0] = 11);
        var second = await server.GiveItemAsync(player, TestServer.Sash, s => s.Sockets[0] = 11);
        await server.OnTheTickAsync(() => player.AddPoint(EPoint.GOLD, 600_000));
        player.RollInclusive = (min, max) => min == 1 ? 1 : max; // success, the highest absorption

        await server.OnTheTickAsync(() => player.SashWindow.Open(player, npc, combination: true));
        await bot.WaitForAsync<SashReply>(r => r.Event == SashEvent.Open && r.Combination == 1, HeadlessClient.DefaultTimeout, ct);
        foreach (var (item, slot) in new[] { (first, (byte)0), (second, (byte)1) })
        {
            await bot.SendAsync(new SashRequest
            {
                Action = SashAction.Add, Slot = slot, ItemWindow = WindowType.INVENTORY, ItemCell = (ushort)item.Position,
            }, ct);
        }

        var added = await bot.WaitForAsync<SashReply>(r => r.Event == SashEvent.Added && r.Slot == 1, HeadlessClient.DefaultTimeout, ct);
        (added.MinAbsorption, added.MaxAbsorption).Should().Be((11u, 12u));
        await bot.SendAsync(new SashRequest { Action = SashAction.Refine }, ct);
        await bot.WaitForAsync<SetItem>(i => i.Position == first.Position && i.Sockets[0] == 12, HeadlessClient.DefaultTimeout, ct);

        (await StatusAsync(server, ct)).GetProperty("sash").GetProperty("maxAbsorption").GetInt32().Should().Be(12);
    }
}

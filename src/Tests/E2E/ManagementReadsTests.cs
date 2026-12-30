#pragma warning disable CA2000 // tests: the clients live as long as the test
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pallasite;
using Pallasite.API;
using Pallasite.Auth.Persistence;
using Pallasite.API.Game.Types;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Pallasite.API.Game.Guild;
using Pallasite.Management;
using Xunit;

namespace E2E;

/// <summary>ADR-007, later parts (S2-63): the reads of the site that are not about one account</summary>
public sealed class ManagementReadsTests
{
    private const string Site = "site-credential-0123456789abcdefghijk";
    private const string Read = "read-credential-0123456789abcdefghijk";
    private const string Command = "command-credential-0123456789abcdefghij";

    private static HttpClient Client(TestServer server, string credential)
    {
        var port = server.Services.GetServices<IHostedService>().OfType<ManagementServer>().Single().Port!.Value;
        var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", credential);
        return http;
    }

    private static async Task<TestServer> StartAsync(Action<IServiceCollection>? replace = null)
    {
        var server = new TestServer
        {
            ReplaceServices = replace ?? (_ => { }),
            Configuration = new Dictionary<string, string?>
            {
                ["Management:Address"] = "http://127.0.0.1:0",
                ["Management:Credentials:Site"] = Site,
                ["Management:Credentials:Read"] = Read,
                ["Management:Credentials:Command"] = Command,
            }
        };
        await server.InitializeAsync();
        return server;
    }

    private static Player NewPlayer(uint id, string name, byte level, uint experience, uint? guild = null, Guid? account = null) => new()
    {
        Id = id, AccountId = account ?? Guid.NewGuid(), Name = name, Empire = EEmpire.SHINSOO, CreatedAt = default, UpdatedAt = default,
        PlayerClass = 0, SkillGroup = 0, PlayTime = 0, Level = level, Experience = experience, Gold = 12345, St = 0, Ht = 0, Dx = 0,
        Iq = 0, PositionX = 0, PositionY = 0, Health = 1, Mana = 1, Stamina = 0, BodyPart = 0, HairPart = 0, GivenStatusPoints = 0,
        AvailableStatusPoints = 0, AvailableSkillPoints = 0, GuildId = guild
    };

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Ahead { get; set; }
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + Ahead;
    }

    /// <summary>Ana leads Lobos and Rui leads Corvos; each has an account that can be sanctioned. The clock jumps over the 30 seconds of the cached list.</summary>
    private static async Task<(TestServer Server, Clock Clock, Guid Ana, Guid Rui)> StartWithLeadersAsync(Func<string, Task>? onSanctions, CancellationToken ct)
    {
        var clock = new Clock();
        var server = await StartAsync(services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            if (onSanctions is not null) CloseSaveTests.Decorate<ISanctionService>(services, onSanctions);
        });
        var accounts = new List<Guid>();
        foreach (var name in new[] { "contaana", "contarui" }) await server.CreateAccountAsync(name);
        await using var scope = server.Services.CreateAsyncScope();
        foreach (var name in new[] { "contaana", "contarui" })
            accounts.Add((await scope.ServiceProvider.GetRequiredService<IAccountManager>().FindByNameAsync(name))!.Id);
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        db.Players.AddRange(NewPlayer(101, "Ana", 60, 0, account: accounts[0]), NewPlayer(102, "Rui", 50, 0, account: accounts[1]), NewPlayer(103, "Zé", 40, 0));
        await db.SaveChangesAsync(ct);
        var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
        await guilds.CreateGuildAsync("Lobos", 101, ct);
        await guilds.CreateGuildAsync("Corvos", 102, ct);
        return (server, clock, accounts[0], accounts[1]);
    }

    private static async Task<List<string?>> ColumnAsync(HttpClient site, string ranking, string field, CancellationToken ct) =>
        [.. (await site.GetFromJsonAsync<JsonElement>("/management/v1/rankings/" + ranking, ct)).EnumerateArray().Select(x => x.GetProperty(field).GetString())];

    /// <summary>A character keeps its look (0 to 7), and the site and the ranking name its class: the female warrior is a warrior, not "?"</summary>
    [Theory]
    [InlineData(0, "warrior")]
    [InlineData(1, "ninja")]
    [InlineData(2, "sura")]
    [InlineData(3, "shaman")]
    [InlineData(4, "warrior")]
    [InlineData(5, "ninja")]
    [InlineData(6, "sura")]
    [InlineData(7, "shaman")]
    public async Task EveryLook_IsShownAsItsClass_InTheCharacterPage_TheAccountAndTheRankingAsync(byte look, string expected)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        var account = Guid.NewGuid();
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            var player = NewPlayer(101, "Ana", 60, 0, account: account);
            player.PlayerClass = look;
            db.Players.Add(player);
            await db.SaveChangesAsync(ct);
        }

        using var read = Client(server, Read);
        using var site = Client(server, Site);
        async Task<string?> ClassAsync(HttpClient http, string route)
        {
            var json = await http.GetFromJsonAsync<JsonElement>("/management/v1/" + route, ct);
            return (json.ValueKind == JsonValueKind.Array ? json[0] : json).GetProperty("class").GetString();
        }

        (await ClassAsync(read, "characters/101")).Should().Be(expected);
        (await ClassAsync(read, $"accounts/{account}/characters")).Should().Be(expected);
        (await ClassAsync(site, $"accounts/mine/{account}/characters")).Should().Be(expected);
        (await ClassAsync(site, "rankings/level")).Should().Be(expected);
    }

    [Fact]
    public async Task ABannedAccount_IsNotInTheRanking_AndItsGuildShowsNoLeader_UntilTheBanIsLiftedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, clock, ana, rui) = await StartWithLeadersAsync(null, ct);
        await using var _ = server;
        using var site = Client(server, Site);
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var sanctions = scope.ServiceProvider.GetRequiredService<ISanctionService>();
            await sanctions.ApplyAsync(ana, SanctionKind.BAN, "x", "GM", token: ct);
            await sanctions.ApplyAsync(rui, SanctionKind.SUSPEND, "x", "GM", DateTime.UtcNow.AddDays(1), token: ct); // it ends by itself: he stays
        }

        (await ColumnAsync(site, "level", "name", ct)).Should().Equal("Rui", "Zé");
        (await site.GetFromJsonAsync<JsonElement>("/management/v1/rankings/level", ct))[0].GetProperty("rank").GetInt32().Should().Be(1); // the places close up
        (await ColumnAsync(site, "guilds", "name", ct)).Should().Equal("Lobos", "Corvos");
        (await ColumnAsync(site, "guilds", "leader", ct)).Should().Equal(null, "Rui");

        await using (var scope = server.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ISanctionService>().LiftAllAsync(ana, "GM", token: ct);
        clock.Ahead = TimeSpan.FromSeconds(31);
        (await ColumnAsync(site, "level", "name", ct)).Should().Equal("Ana", "Rui", "Zé");
        (await ColumnAsync(site, "guilds", "leader", ct)).Should().Equal("Ana", "Rui");
    }

    /// <summary>The auth server fails or hangs: before its first answer the ranking is not ready (503, in time); after it, the ranking comes with the bans known from the last time, and the log says it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithoutTheBans_TheRankingIsNotReadyUntilTheFirstAnswer_ThenServedWithTheLastOnesKnownAsync(bool hangs)
    {
        var ct = TestContext.Current.CancellationToken;
        var down = true;
        var (server, clock, ana, _) = await StartWithLeadersAsync(method =>
            !down || method != nameof(ISanctionService.BannedAmongAsync) ? Task.CompletedTask
            : hangs ? Task.Delay(Timeout.Infinite, ct) : throw new HttpRequestException("the auth server is down"), ct);
        await using var stop = server;
        using var site = Client(server, Site);
        await using (var scope = server.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ISanctionService>().ApplyAsync(ana, SanctionKind.BAN, "x", "GM", token: ct);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        (await site.GetAsync("/management/v1/rankings/level", ct)).StatusCode.Should().Be(System.Net.HttpStatusCode.ServiceUnavailable); // nothing is known yet: not shown
        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
        server.Logs.Should().Contain(l => l.Contains("the ranking is not ready", StringComparison.Ordinal));

        (down, clock.Ahead) = (false, TimeSpan.FromSeconds(31));
        (await ColumnAsync(site, "level", "name", ct)).Should().Equal("Rui", "Zé");
        (down, clock.Ahead) = (true, TimeSpan.FromSeconds(62));
        (await ColumnAsync(site, "level", "name", ct)).Should().Equal("Rui", "Zé");
        server.Logs.Should().Contain(l => l.Contains("only the 1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheRankings_AreForTheSite_OrderedByLevelThenExperience_AndShowNoStaffNoIdNoAccountAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.Players.AddRange(NewPlayer(101, "Ana", 50, 10), NewPlayer(102, "Rui", 50, 900), NewPlayer(103, "Zé", 60, 0),
                NewPlayer(104, "Lia", 10, 0));
            await db.SaveChangesAsync(ct);
            var manager = scope.ServiceProvider.GetRequiredService<IGuildManager>();
            var lobos = await manager.CreateGuildAsync("Lobos", 101, ct);
            var corvos = await manager.CreateGuildAsync("Corvos", 102, ct);
            await manager.AddMemberAsync(corvos.Id, 103, 5, ct);
            await manager.ReserveGuildAsync("Vazia", 104, ct);
            await db.Guilds.Where(g => g.Id == lobos.Id).ExecuteUpdateAsync(x => x.SetProperty(g => g.Level, (byte)2).SetProperty(g => g.Experience, 5u), ct);
            await db.Guilds.Where(g => g.Id == corvos.Id).ExecuteUpdateAsync(x => x.SetProperty(g => g.Level, (byte)3), ct);
            await db.Guilds.Where(g => g.Name == "Vazia").ExecuteUpdateAsync(x => x.SetProperty(g => g.Level, (byte)9), ct);
            await db.Players.Where(p => p.Id == 101).ExecuteUpdateAsync(x => x.SetProperty(p => p.GuildId, (uint?)lobos.Id), ct);
            await db.Players.Where(p => p.Id == 102 || p.Id == 103).ExecuteUpdateAsync(x => x.SetProperty(p => p.GuildId, (uint?)corvos.Id), ct);
        }

        using var site = Client(server, Site);
        using var read = Client(server, Read);

        var text = await site.GetStringAsync("/management/v1/rankings/level", ct);
        var level = JsonDocument.Parse(text).RootElement.EnumerateArray().ToList();
        level.Select(x => x.GetProperty("name").GetString()).Should().Equal("Zé", "Rui", "Ana", "Lia"); // the seeded staff character is not there
        level[0].GetProperty("rank").GetInt32().Should().Be(1);
        level[1].GetProperty("guild").GetString().Should().Be("Corvos");
        text.Should().NotContainEquivalentOf("accountId").And.NotContainEquivalentOf("\"id\"").And.NotContainEquivalentOf("yang")
            .And.NotContainEquivalentOf("gold");

        // the pages are cut from one list read once: a character that appears now is not in it for 30 seconds
        await using (var scope = server.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.Add(NewPlayer(105, "Nova", 99, 0));
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().SaveChangesAsync(ct);
        }

        (await site.GetStringAsync("/management/v1/rankings/level", ct)).Should().Be(text);

        // a page: the second line on, one line; ranks keep counting
        var page = JsonDocument.Parse(await site.GetStringAsync("/management/v1/rankings/level?max=1&offset=1", ct)).RootElement.EnumerateArray().ToList();
        page.Should().ContainSingle().Which.GetProperty("rank").GetInt32().Should().Be(2);

        var guilds = (await site.GetFromJsonAsync<JsonElement>("/management/v1/rankings/guilds", ct)).EnumerateArray().ToList();
        guilds.Select(x => x.GetProperty("name").GetString()).Should().Equal("Corvos", "Lobos"); // the guild with no member is not there
        guilds[0].GetProperty("members").GetInt32().Should().Be(2);
        guilds[0].GetProperty("leader").GetString().Should().Be("Rui");

        (await site.GetAsync("/management/v1/rankings/level?max=abc", ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await read.GetAsync("/management/v1/rankings/level", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await read.GetAsync("/management/v1/rankings/guilds", ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}

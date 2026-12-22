#pragma warning disable CA2000 // tests: the clients live as long as the test
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pallasite;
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

    private static async Task<TestServer> StartAsync()
    {
        var server = new TestServer
        {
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

    private static Player NewPlayer(uint id, string name, byte level, uint experience, uint? guild = null) => new()
    {
        Id = id, AccountId = Guid.NewGuid(), Name = name, Empire = EEmpire.SHINSOO, CreatedAt = default, UpdatedAt = default,
        PlayerClass = 0, SkillGroup = 0, PlayTime = 0, Level = level, Experience = experience, Gold = 12345, St = 0, Ht = 0, Dx = 0,
        Iq = 0, PositionX = 0, PositionY = 0, Health = 1, Mana = 1, Stamina = 0, BodyPart = 0, HairPart = 0, GivenStatusPoints = 0,
        AvailableStatusPoints = 0, AvailableSkillPoints = 0, GuildId = guild
    };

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

using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Pallasite.Game;
using Pallasite.HeadlessClient;
using Pallasite.Game.Lands;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.World.Entities;
using Xunit;

namespace E2E;

// CG-14: a plot is lost with the disbanding of the Guild, and after the days of the options with no member entering the game
public sealed partial class GuildLandTests
{
    private sealed class DayClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public void Days(int days) => Now = Now.AddDays(days);
    }

    /// <summary>Plot 1 for the guild of this player, with a building on it, written as of the clock's day</summary>
    private static async Task GivePlotAsync(TestServer server, Visitor owner, DayClock clock, CancellationToken ct)
    {
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.GuildLands.Add(new GuildLand
            {
                PlotId = 1, GuildId = owner.Player.Player.GuildId!.Value, BoughtAt = clock.Now.UtcDateTime,
                LastLoginAt = clock.Now.UtcDateTime, CountedDay = GuildLand.DayOf(clock.Now.UtcDateTime),
            });
            db.GuildBuildings.Add(new GuildBuilding { PlotId = 1, Number = Stone, X = 60_400, Y = 60_400 });
            await db.SaveChangesAsync(ct);
        }

        await server.OnTheTickAsync(() => server.Services.GetRequiredService<LandService>().RefreshAsync());
    }

    private static Task PassAsync(TestServer server) =>
        server.OnTheTickAsync(() => server.Services.GetRequiredService<LandService>().PassAsync());

    private static async Task<(int Idle, int Buildings)?> PlotAsync(TestServer server)
    {
        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var row = await db.GuildLands.AsNoTracking().SingleOrDefaultAsync();
        return row is null ? null : (row.IdleDays, await db.GuildBuildings.CountAsync());
    }

    [Fact]
    public async Task APlotWithNoLoginForTheDaysTheRealmWasUp_IsLost_AndSellsAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new DayClock();
        await using var server = await StartAsync(Lands, buildings: Buildings, clock: clock, options: o => o.GuildLand.IdleDays = 3);
        await using (var owner = await ArriveAsync(server, "Ausente", ct, guild: "Ausentes"))
        {
            await GivePlotAsync(server, owner, clock, ct);
        }

        await server.WaitForTheSessionToEndAsync("ausente", ct);

        clock.Days(1);
        await PassAsync(server);
        await PassAsync(server);
        (await PlotAsync(server)).Should().Be((1, 1), "a day counts once");

        clock.Days(200);
        await server.RestartAsync(); // the start counts
        (await PlotAsync(server)).Should().Be((2, 1), "a stopped realm does not count, and a restart does not count again or anew");
        await PassAsync(server);
        (await PlotAsync(server)).Should().Be((2, 1));

        // one day before the end a member enters the game: the count starts again
        var (back, _) = await server.EnterGameAsync("ausente", "Ausente", ct);
        await using (back)
        {
            await TestServer.WaitUntilAsync(async () => await PlotAsync(server) == (0, 1), "the login is written", ct);
        }

        await server.WaitForTheSessionToEndAsync("ausente", ct);
        await using var visitor = await ArriveAsync(server, "Vizinho", ct, guild: "Novos");
        foreach (var days in new[] { 1, 2 })
        {
            clock.Days(1);
            await PassAsync(server);
            (await PlotAsync(server)).Should().Be((days, 1));
        }

        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.Where(x => x.Name == "Ausentes")
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.Gold, 1000u), ct);
        }

        await visitor.Bot.SyncAsync(ct);
        clock.Days(1);
        await PassAsync(server);

        (await PlotAsync(server)).Should().BeNull();
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            (await db.GuildBuildings.CountAsync(ct)).Should().Be(0);
            (await db.Guilds.SingleAsync(x => x.Name == "Ausentes", ct)).Gold.Should().Be(1000, "only the plot is lost, the guild money stays");
        }

        await visitor.Bot.WaitForAsync<LandList>(l => l.Lands is [{ Id: 1, GuildId: 0 }], HeadlessClient.DefaultTimeout, ct);
        await visitor.Bot.WaitForAsync<RemoveCharacter>(null, HeadlessClient.DefaultTimeout, ct); // the building
        await OpenAsync(visitor, await AgentOfAsync(server, visitor, 1, ct), ct);
        await BuyAsync(visitor, ct);
        await HearsAsync(visitor, Pt(Texts.Lands.Bought), ct);
    }

    /// <summary>The login arrives after the pass read the idle plots and before it deletes: the database calls, in that order</summary>
    [Fact]
    public async Task ALoginBetweenTheReadingAndTheDelete_KeepsThePlotAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new DayClock();
        await using var server = await StartAsync(Lands, buildings: Buildings, clock: clock, options: o => o.GuildLand.IdleDays = 3);
        await using var owner = await ArriveAsync(server, "Tardio", ct, guild: "Tarde");
        await GivePlotAsync(server, owner, clock, ct);
        var guild = owner.Player.Player.GuildId!.Value;
        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await db.GuildLands.ExecuteUpdateAsync(x => x.SetProperty(l => l.IdleDays, 3), ct);

        var idle = await GuildLand.CountAsync(db, [1], 3, clock.Now.UtcDateTime, ct);
        idle.Should().Equal((1u, guild));
        await GuildLand.LoginAsync(db, guild, clock.Now.UtcDateTime, ct);

        (await GuildLand.LoseAsync(db, 1, guild, 3, ct)).Should().BeFalse();
        (await PlotAsync(server)).Should().Be((0, 1));
    }

    [Fact]
    public async Task ADisbandedGuildsBuildingsGo_AndItsPlotIsBoughtAnewAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new DayClock();
        await using var server = await StartAsync(Lands, buildings: Buildings, clock: clock, options: o => o.GuildLand.IdleDays = 0);
        await using var leader = await ArriveAsync(server, "Desmonta", ct, guild: "Poeira");
        await using var next = await ArriveAsync(server, "Herdeiro", ct, guild: "Herdeiros");
        await GivePlotAsync(server, leader, clock, ct);
        await SeesBuildingAsync(next, Stone, ct);
        clock.Days(1000);
        await PassAsync(server);
        (await PlotAsync(server)).Should().Be((0, 1), "0 days: nothing is counted or lost");

        await next.Bot.SyncAsync(ct);
        await server.OnTheTickAsync(() => GuildFounding.DisbandAsync((PlayerEntity)leader.Player, ct));

        await next.Bot.WaitForAsync<RemoveCharacter>(null, HeadlessClient.DefaultTimeout, ct);
        await next.Bot.WaitForAsync<LandList>(l => l.Lands is [{ Id: 1, GuildId: 0 }], HeadlessClient.DefaultTimeout, ct);
        (await PlotAsync(server)).Should().BeNull();
        await OpenAsync(next, await AgentOfAsync(server, next, 1, ct), ct);
        await BuyAsync(next, ct);
        await HearsAsync(next, Pt(Texts.Lands.Bought), ct);
        (await PlotAsync(server)).Should().Be((0, 0));
    }
}

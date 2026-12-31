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
        (await PlotAsync(server)).Should().Be((1, 1), "a stopped realm does not count, and a restart does not count again or anew");
        clock.Days(1);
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

    private static async Task SetCountAsync(TestServer server, int idle, int countedDay)
    {
        using var scope = server.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildLands
            .ExecuteUpdateAsync(x => x.SetProperty(l => l.IdleDays, idle).SetProperty(l => l.CountedDay, countedDay));
    }

    private static async Task<(int Idle, int CountedDay)> CountOfAsync(TestServer server)
    {
        using var scope = server.Services.CreateScope();
        var row = await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildLands.AsNoTracking().SingleAsync();
        return (row.IdleDays, row.CountedDay);
    }

    [Fact]
    public async Task AMemberInTheGame_KeepsThePlot_AndADayAheadIsSetBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new DayClock();
        int Today() => GuildLand.DayOf(clock.Now.UtcDateTime);
        await using var server = await StartAsync(Lands, buildings: Buildings, clock: clock, options: o => o.GuildLand.IdleDays = 3);
        await using (var owner = await ArriveAsync(server, "Sempre", ct, guild: "Sempre"))
        {
            await GivePlotAsync(server, owner, clock, ct);
            foreach (var _ in Enumerable.Range(0, 5))
            {
                clock.Days(1);
                await PassAsync(server);
            }

            (await CountOfAsync(server)).Should().Be((0, Today()), "somebody is in the game all the while");
        }

        await server.WaitForTheSessionToEndAsync("sempre", ct);

        // the clock was once far ahead: nothing is counted today, and the count goes on tomorrow
        await SetCountAsync(server, 1, Today() + 1000);
        await PassAsync(server);
        (await CountOfAsync(server)).Should().Be((1, Today()));
        clock.Days(1);
        await PassAsync(server);
        (await CountOfAsync(server)).Should().Be((2, Today()));

        // the login is written once a day: a second entry the same day sends nothing
        var lands = server.Services.GetRequiredService<LandService>();
        var writes = lands.LoginWrites;
        var (first, _) = await server.EnterGameAsync("sempre", "Sempre", ct);
        await using (first)
        {
            await TestServer.WaitUntilAsync(async () => await CountOfAsync(server) == (0, Today()), "the login is written", ct);
        }

        await server.WaitForTheSessionToEndAsync("sempre", ct);
        var (second, _) = await server.EnterGameAsync("sempre", "Sempre", ct);
        await using (second)
        {
            var after = 0;
            await server.OnTheTickAsync(() => after = lands.LoginWrites);
            after.Should().Be(writes + 1, "this process wrote this day's login already");
        }
    }

    /// <summary>
    /// Six days, two looks a day from each process, the second clock ahead by some days. Once a day at most, never once a look; one day more
    /// when the process ahead takes over (1 and 2 days), and from 4 days apart the count stands
    /// </summary>
    [Theory]
    [InlineData(0, 6)]
    [InlineData(1, 7)]
    [InlineData(2, 7)]
    [InlineData(3, 6)]
    [InlineData(4, 1)]
    [InlineData(1000, 1)]
    public async Task TwoProcessesWithClocksApart_DoNotCountAtEveryLookAsync(int apart, int counted)
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new DayClock();
        await using var server = await StartAsync(Lands, buildings: Buildings, clock: clock, options: o => o.GuildLand.IdleDays = 0);
        await using var owner = await ArriveAsync(server, "Relogios", ct, guild: "Horas");
        await GivePlotAsync(server, owner, clock, ct);
        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();

        for (var day = 1; day <= 6; day++)
        {
            foreach (var skew in new[] { 0, apart, 0, apart })
            {
                var now = clock.Now.UtcDateTime.AddDays(day + skew);
                await GuildLand.ResyncAsync(db, [1], now, ct);
                await GuildLand.CountAsync(db, [1], 90, now, ct);
            }
        }

        (await CountOfAsync(server)).Idle.Should().Be(counted);
    }

    /// <summary>The write of one guild's login fails: its plot waits, the others are counted</summary>
    [Fact]
    public async Task ALoginThatCannotBeWritten_HoldsItsOwnPlotOnlyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new DayClock();
        await using var server = await StartAsync(Lands, clock: clock, options: o => o.GuildLand.IdleDays = 3);
        await using var here = await ArriveAsync(server, "Presente", ct, guild: "Aqui");
        uint away;
        await using (var gone = await ArriveAsync(server, "Longinquo", ct, guild: "Fora"))
        {
            away = gone.Player.Player.GuildId!.Value;
        }

        await server.WaitForTheSessionToEndAsync("longinquo", ct);
        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var day = GuildLand.DayOf(clock.Now.UtcDateTime);
        foreach (var (plot, guild) in new[] { (1u, here.Player.Player.GuildId!.Value), (2u, away) })
        {
            db.GuildLands.Add(new GuildLand
            {
                PlotId = plot, GuildId = guild, BoughtAt = clock.Now.UtcDateTime, LastLoginAt = clock.Now.UtcDateTime, CountedDay = day,
            });
        }

        await db.SaveChangesAsync(ct);
        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER NoLogin BEFORE UPDATE OF LastLoginAt ON GuildLands BEGIN SELECT RAISE(ABORT, 'test'); END", ct);
        await server.OnTheTickAsync(() => server.Services.GetRequiredService<LandService>().RefreshAsync());
        clock.Days(1);

        await PassAsync(server);

        var rows = await db.GuildLands.AsNoTracking().OrderBy(x => x.PlotId).Select(x => x.IdleDays).ToListAsync(ct);
        rows.Should().Equal(0, 1);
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

        (await GuildLand.LoseAsync(db, 1, guild, 3, ct)).Should().BeNull();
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

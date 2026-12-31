using AwesomeAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Lands;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.Services;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>CG-14, the first step (docs/design/guilds/guild-land.md): a guild buys a plot from the Land Agent. The plots and the agent are the test's own</summary>
public sealed partial class GuildLandTests
{
    private const uint Agent = 9107, Price = 1_000_000, Yang = 1_500_000;

    // the start map begins at (409600, 896000); the plots are metres from its corner, the agent in the middle of each
    private static string Lands => $$"""
        { "agent": {{Agent}}, "lands": [
          { "id": 1, "map": "{{TestServer.MapName}}", "x": 600, "y": 600, "width": 20, "height": 20, "price": {{Price}}, "guildLevel": 1 },
          { "id": 2, "map": "{{TestServer.MapName}}", "x": 630, "y": 600, "width": 20, "height": 20, "price": {{Price}}, "guildLevel": 1 }
        ] }
        """;

    private static (int X, int Y) At(uint plot) => (409_600 + (plot == 1 ? 610 : 640) * 100, 896_000 + 610 * 100);

    private static string Pt(Text text, params object[] args) => args.Length == 0 ? text.Format(Language.Pt) : text.Format(Language.Pt, args);

    /// <summary>Runs <see cref="Between"/> once while the maps are loaded: after the services have read, before the agents are placed</summary>
    private sealed class BetweenLoadAndStart : IMapAttributeProvider
    {
        public Func<Task>? Between { get; set; }

        public async Task<IMapAttributeSet?> GetAttributesAsync(string mapName, Coordinates position, uint mapWidth, uint mapHeight,
            CancellationToken cancellationToken = default)
        {
            var run = Between;
            Between = null;
            if (run is not null) await run();
            return null;
        }
    }

    private static async Task<TestServer> StartAsync(string? lands, IMapAttributeProvider? attributes = null, string? regen = null, string? buildings = null,
        Action<GameOptions>? options = null, TimeProvider? clock = null, IInterceptor? database = null, string? mining = null)
    {
        var files = new Dictionary<string, string>();
        if (regen is not null) files[$"maps/{TestServer.MapName}/regen.txt"] = regen;
        if (buildings is not null) files["buildings.json"] = buildings;
        if (mining is not null) files["mining.json"] = mining;
        var server = new TestServer
        {
            Npcs = mining is null ? [Agent, SmithNpc] : [Agent, SmithNpc, TestServer.Smith, TestServer.OtherSmith], Lands = lands,
            DataFiles = files,
            ReplaceServices = s =>
            {
                if (attributes is not null) s.AddSingleton(attributes);
                if (database is not null) s.AddSingleton(database);
                if (options is not null) s.PostConfigure(options);
                if (clock is not null) s.AddSingleton(clock);
            },
        };
        await server.InitializeAsync();
        return server;
    }

    private sealed record Visitor(HeadlessClient Bot, IPlayerEntity Player) : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Bot.DisposeAsync();
    }

    /// <summary>A bot that stands at the agent of a plot with <see cref="Yang"/>, the leader of a guild of its own unless told otherwise</summary>
    private static async Task<Visitor> ArriveAsync(TestServer server, string name, CancellationToken ct, uint plot = 1, string? guild = null)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        var player = server.Player(name);
        if (guild is not null)
        {
            using var scope = server.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IGuildManager>().CreateGuildAsync(guild, player.Player.Id, ct);
        }

        await server.OnTheTickAsync(() => player.RefreshGuildAsync());
        await server.OnTheTickAsync(() => player.SetPoint(EPoint.GOLD, Yang));
        await MoveToAsync(server, player, plot);
        return new Visitor(bot, player);
    }

    private static Task MoveToAsync(TestServer server, IPlayerEntity player, uint plot) =>
        server.OnTheTickAsync(() => player.Move(At(plot).X - 100, At(plot).Y));

    private static async Task<uint> AgentOfAsync(TestServer server, Visitor who, uint plot, CancellationToken ct)
    {
        IEntity? found = null;
        await server.WaitOnTheTickAsync(() => (found = who.Player.NearbyEntities.FirstOrDefault(e =>
            (e.PositionX, e.PositionY) == At(plot) && e is not IPlayerEntity)) is not null, "the agent is in sight", ct);
        return found!.Vid;
    }

    /// <summary>Talks to the agent up to his question; nothing is answered</summary>
    private static async Task OpenAsync(Visitor who, uint agent, CancellationToken ct)
    {
        await who.Bot.SendAsync(new ClickNpc { Vid = agent }, ct);
        await who.Bot.WaitForAsync<QuestScript>(s => s.Source.Contains("[QUESTION", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
    }

    private static Task BuyAsync(Visitor who, CancellationToken ct) => who.Bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);

    private static Task<ChatOutcoming> HearsAsync(Visitor who, string line, CancellationToken ct) =>
        who.Bot.WaitForAsync<ChatOutcoming>(m => m.Message == line, HeadlessClient.DefaultTimeout, ct);

    private static async Task<(List<(uint Plot, uint Guild)> Plots, uint Gold)> SavedAsync(TestServer server, uint playerId)
    {
        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var plots = await db.GuildLands.AsNoTracking().ToListAsync();
        var gold = await db.Players.AsNoTracking().Where(x => x.Id == playerId).Select(x => x.Gold).SingleAsync();
        return (plots.Select(x => (x.PlotId, x.GuildId)).ToList(), gold);
    }

    [Fact]
    public async Task AGuildTakesAPlot_EverybodyIsTold_ASecondGuildIsRefused_AndItIsStillOwnedAfterARestartAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands);
        await using var leader = await ArriveAsync(server, "Terreiro", ct, guild: "Donos");
        await using var other = await ArriveAsync(server, "Segundo", ct, guild: "Outros");
        var agent = await AgentOfAsync(server, leader, 1, ct);
        await OpenAsync(leader, agent, ct);
        await OpenAsync(other, agent, ct); // both look at the same free plot

        await BuyAsync(leader, ct);

        await HearsAsync(leader, Pt(Texts.Lands.Bought), ct);
        var guild = leader.Player.Player.GuildId!.Value;
        var list = await other.Bot.WaitForAsync<LandList>(l => l.Lands.Any(x => x.GuildId == guild), HeadlessClient.DefaultTimeout, ct);
        await HearsAsync(other, Pt(Texts.Lands.Sold, "Donos"), ct); // the list comes first
        list.Lands.Should().ContainSingle().Which.Should().BeEquivalentTo(new LandElement
        {
            Id = 1, X = 469_600, Y = 956_000, Width = 2000, Height = 2000, GuildId = guild
        });
        leader.Player.GetPoint(EPoint.GOLD).Should().Be(Yang - Price);
        await TestServer.WaitUntilAsync(async () => (await SavedAsync(server, leader.Player.Player.Id)).Gold == Yang - Price, "the price is saved", ct);
        await server.WaitOnTheTickAsync(() => leader.Player.Guild?.HasLand == true, "the guild window knows", ct);
        await server.WaitOnTheTickAsync(() => !leader.Player.NearbyEntities.Any(e => e.Vid == agent), "the agent is gone", ct);

        await BuyAsync(other, ct); // the dialogue of before the sale
        await HearsAsync(other, Pt(Texts.Lands.Taken), ct);
        other.Player.GetPoint(EPoint.GOLD).Should().Be(Yang);

        await MoveToAsync(server, leader.Player, 2);
        await OpenAsync(leader, await AgentOfAsync(server, leader, 2, ct), ct);
        await BuyAsync(leader, ct);
        await HearsAsync(leader, Pt(Texts.Lands.OnePlot), ct);
        leader.Player.GetPoint(EPoint.GOLD).Should().Be(Yang - Price);

        await server.RestartAsync();

        await using var back = await ArriveAsync(server, "Visita", ct);
        var after = await back.Bot.WaitForAsync<LandList>(l => l.Lands.Length == 2, HeadlessClient.DefaultTimeout, ct);
        after.Lands.Select(x => (x.Id, x.GuildId)).Should().Equal((1u, guild), (2u, 0u));
        await back.Bot.SyncAsync(ct);
        await server.WaitOnTheTickAsync(() => back.Player.NearbyEntities.Any(e => (e.PositionX, e.PositionY) == At(2) && e is not IPlayerEntity), "the free plot has its agent", ct);
        back.Player.NearbyEntities.Should().NotContain(e => e.PositionX == At(1).X && e.PositionY == At(1).Y, "the sold plot has none");

        // the start told nobody of a sale, and a later reading of the same owners tells nothing either
        await server.OnTheTickAsync(() => server.Services.GetRequiredService<LandService>().RefreshAsync());
        await back.Bot.SyncAsync(ct);
        back.Bot.TryTake<ChatOutcoming>(m => m.Message == Pt(Texts.Lands.Sold, "Donos"), out _).Should().BeFalse();
        back.Bot.TryTake<LandList>(null, out _).Should().BeFalse("the one list of the entry is all");
    }

    /// <summary>
    /// What happens to the leader or the guild while the purchase is being written: the database is held, so the write waits. He is charged when
    /// he gets the plot and only then. "leadership" and "disband" are written by the holder itself, ahead of the purchase
    /// </summary>
    [Theory]
    [InlineData("leaves", true)]
    [InlineData("dies", true)]
    [InlineData("leadership", false)]
    [InlineData("disband", false)]
    public async Task WhileThePurchaseIsBeingWritten_NoYangGoesWithoutThePlot_NorAPlotWithoutYangAsync(string what, bool bought)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands);
        await using var leader = await ArriveAsync(server, "Meio" + what, ct, guild: "Meio");
        var (player, id) = (leader.Player, leader.Player.Player.Id);
        var guild = player.Player.GuildId!.Value;
        await OpenAsync(leader, await AgentOfAsync(server, leader, 1, ct), ct);
        await TestServer.WaitUntilAsync(async () => (await SavedAsync(server, id)).Gold == Yang, "the starting yang is saved", ct);

        await using var holder = await HoldAsync(server, ct);
        await BuyAsync(leader, ct);
        await server.WaitOnTheTickAsync(() => player.GetPoint(EPoint.GOLD) == Yang - Price, "the price is held", ct);
        (await SavedAsync(server, id)).Plots.Should().BeEmpty("nothing is written yet");

        switch (what)
        {
            case "leaves":
                await leader.Bot.DisposeAsync();
                break;
            case "dies":
                await server.OnTheTickAsync(() => player.Die());
                break;
            case "leadership":
                await RunAsync(holder, $"UPDATE Guilds SET OwnerId = (SELECT Id FROM Players WHERE Id <> {id} LIMIT 1) WHERE Id = {guild}", ct);
                break;
            default:
                await RunAsync(holder, $"DELETE FROM Guilds WHERE Id = {guild}", ct);
                break;
        }

        await RunAsync(holder, "COMMIT", ct);

        if (bought)
        {
            await TestServer.WaitUntilAsync(async () => await SavedAsync(server, id) is { Plots: [_], Gold: Yang - Price }, "the plot and the price", ct);
            if (what == "leaves") await server.WaitForTheSessionToEndAsync(("meio" + what).ToLowerInvariant(), ct);
        }
        else
        {
            await server.WaitOnTheTickAsync(() => player.GetPoint(EPoint.GOLD) == Yang, "the price is given back", ct);
            await HearsAsync(leader, Pt(Texts.Lands.TryAgain), ct);
        }

        var saved = await SavedAsync(server, id);
        saved.Plots.Should().HaveCount(bought ? 1 : 0);
        saved.Gold.Should().Be(bought ? Yang - Price : Yang);
    }

    [Fact]
    public async Task ADisbandedGuildsPlot_IsFreeAtOnce_AndItsAgentComesBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands);
        await using var leader = await ArriveAsync(server, "Desfaz", ct, guild: "Fim");
        await OpenAsync(leader, await AgentOfAsync(server, leader, 1, ct), ct);
        await BuyAsync(leader, ct);
        await HearsAsync(leader, Pt(Texts.Lands.Bought), ct);

        await server.OnTheTickAsync(() => GuildFounding.DisbandAsync((PlayerEntity)leader.Player, ct));

        await leader.Bot.WaitForAsync<LandList>(l => l.Lands is [{ Id: 1, GuildId: 0 }], HeadlessClient.DefaultTimeout, ct);
        await AgentOfAsync(server, leader, 1, ct);
        (await SavedAsync(server, leader.Player.Player.Id)).Plots.Should().BeEmpty();
    }

    /// <summary>Another process sells a plot while this one starts: no message of it will come again</summary>
    [Fact]
    public async Task APlotSoldBetweenTheLoadAndTheStart_IsSeenAtTheStart_WithoutANoticeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var hook = new BetweenLoadAndStart();
        await using var server = await StartAsync(Lands, hook);
        await using var leader = await ArriveAsync(server, "Longe", ct, guild: "Vizinhos");
        var guild = leader.Player.Player.GuildId!.Value;
        hook.Between = async () =>
        {
            using var scope = server.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.GuildLands.Add(new GuildLand { PlotId = 1, GuildId = guild, BoughtAt = DateTime.UtcNow, LastLoginAt = DateTime.UtcNow });
            await db.SaveChangesAsync(ct);
        };

        await server.RestartAsync();

        hook.Between.Should().BeNull("the row was written during the start");
        await using var visitor = await ArriveAsync(server, "Chegada", ct);
        var list = await visitor.Bot.WaitForAsync<LandList>(null, HeadlessClient.DefaultTimeout, ct);
        list.Lands.Select(x => (x.Id, x.GuildId)).Should().Equal((1u, guild), (2u, 0u));
        await server.OnTheTickAsync(() => server.Services.GetRequiredService<LandService>().RefreshAsync());
        await visitor.Bot.SyncAsync(ct);
        visitor.Bot.TryTake<ChatOutcoming>(m => m.Message == Pt(Texts.Lands.Sold, "Vizinhos"), out _).Should().BeFalse();
        visitor.Bot.TryTake<LandList>(null, out _).Should().BeFalse("the one list of the entry is all");
        visitor.Player.NearbyEntities.Any(e => e.PositionX == At(1).X && e.PositionY == At(1).Y && e is not IPlayerEntity).Should().BeFalse("no agent on the sold plot");
    }

    /// <summary>Both leaders pass every check of the game while the database is held: only the database can refuse one of them</summary>
    [Fact]
    public async Task TwoLeadersBuyingThePlotAtOnce_OneGetsIt_AndOnlyHeIsChargedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands);
        await using var first = await ArriveAsync(server, "Corrida1", ct, guild: "Um");
        await using var second = await ArriveAsync(server, "Corrida2", ct, guild: "Dois");
        var agent = await AgentOfAsync(server, first, 1, ct);
        await OpenAsync(first, agent, ct);
        await OpenAsync(second, agent, ct);
        await using var holder = await HoldAsync(server, ct);

        await BuyAsync(first, ct);
        await BuyAsync(second, ct);
        await server.WaitOnTheTickAsync(() => first.Player.GetPoint(EPoint.GOLD) == Yang - Price && second.Player.GetPoint(EPoint.GOLD) == Yang - Price, "both prices are held", ct);
        await RunAsync(holder, "COMMIT", ct);

        await server.WaitOnTheTickAsync(() => first.Player.GetPoint(EPoint.GOLD) + second.Player.GetPoint(EPoint.GOLD) == 2 * Yang - Price, "one price is given back", ct);
        var (plots, _) = await SavedAsync(server, first.Player.Player.Id);
        var winner = plots.Should().ContainSingle().Subject.Guild == first.Player.Player.GuildId ? first : second;
        winner.Player.GetPoint(EPoint.GOLD).Should().Be(Yang - Price);
    }

    /// <summary>The leader reaches the yang limit while the write waits, and another writer has the plot: what does not fit goes to his box</summary>
    [Fact]
    public async Task ARefusedPurchaseNearTheYangLimit_PutsTheRestInTheBox_AndSaysThePlotIsTakenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands);
        await using var leader = await ArriveAsync(server, "Cheio", ct, guild: "Cheios");
        await using var other = await ArriveAsync(server, "Antes", ct, guild: "Antes");
        var (player, id) = (leader.Player, leader.Player.Player.Id);
        await OpenAsync(leader, await AgentOfAsync(server, leader, 1, ct), ct);

        await using var holder = await HoldAsync(server, ct);
        await BuyAsync(leader, ct);
        await server.WaitOnTheTickAsync(() => player.GetPoint(EPoint.GOLD) == Yang - Price, "the price is held", ct);
        await server.OnTheTickAsync(() => player.SetPoint(EPoint.GOLD, (uint)YangLimit.Max - 10));
        await RunAsync(holder, "INSERT INTO GuildLands (PlotId, GuildId, BoughtAt, LastLoginAt, IdleDays) " +
                               $"VALUES (1, {other.Player.Player.GuildId}, '2026-01-01', '2026-01-01', 0)", ct);
        await RunAsync(holder, "COMMIT", ct);

        await HearsAsync(leader, Pt(Texts.Lands.Taken), ct);
        player.GetPoint(EPoint.GOLD).Should().Be((uint)YangLimit.Max - 1);
        await TestServer.WaitUntilAsync(async () =>
        {
            using var scope = server.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            return await db.MarketBalances.AsNoTracking().SumAsync(x => x.Yang, ct) == Price - 9;
        }, "the rest is in the box", ct);
        (await SavedAsync(server, id)).Plots.Should().ContainSingle().Which.Guild.Should().Be(other.Player.Player.GuildId!.Value);
    }

    /// <summary>The wild dog's line lies on plot 1: the server starts with it, and would not with an NPC, a portal or a teleporter on that line</summary>
    [Fact]
    public async Task APlotOverAMonstersLine_Starts_OverAnNpcOrAPortalItDoesNotAsync()
    {
        await using var server = await StartAsync(Lands, regen: $"m\t605\t605\t0\t0\t0\t0\t2s\t100\t1\t{TestServer.WildDog}\n");
        var monsters = server.Services.GetRequiredService<IMonsterManager>();
        var world = (Pallasite.Game.World.World)server.Services.GetRequiredService<IWorld>();
        var lands = server.Services.GetRequiredService<LandService>();
        var dog = monsters.GetMonster(TestServer.WildDog)!;

        foreach (var kind in new[] { EEntityType.NPC, EEntityType.WARP, EEntityType.GOTO })
        {
            dog.Type = kind;
            Exception? refused = null;
            await server.OnTheTickAsync(() => refused = Record.Exception(() => lands.Validate(world, monsters)));
            refused.Should().BeOfType<FatalLoadException>($"the line spawns a {kind}").Which.Message.Should().Contain("plot 1 lies over");
        }
    }

    /// <summary>A general has the leader's mark in the guild window, but the plot is bought by the one owner</summary>
    [Fact]
    public async Task AGeneralWhoIsNotTheOwner_CannotBuyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands);
        await using var owner = await ArriveAsync(server, "Dono", ct, guild: "Gerais");
        await using var general = await ArriveAsync(server, "General", ct);
        var guild = owner.Player.Player.GuildId!.Value;
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.GuildMembers.Add(new Pallasite.Game.Persistence.Entities.Guilds.GuildMember { GuildId = guild, PlayerId = general.Player.Player.Id, RankPosition = 2, IsLeader = true });
            await db.SaveChangesAsync(ct);
        }

        await server.OnTheTickAsync(() => ((PlayerEntity)general.Player).RefreshGuildAsync());
        await OpenAsync(general, await AgentOfAsync(server, general, 1, ct), ct);
        await BuyAsync(general, ct);

        await HearsAsync(general, Pt(Texts.Lands.NotLeader), ct);
        general.Player.GetPoint(EPoint.GOLD).Should().Be(Yang);
        (await SavedAsync(server, general.Player.Player.Id)).Plots.Should().BeEmpty();
    }

    private static async Task<SqliteConnection> HoldAsync(TestServer server, CancellationToken ct)
    {
        string connectionString;
        using (var scope = server.Services.CreateScope())
            connectionString = scope.ServiceProvider.GetRequiredService<GameDbContext>().Database.GetConnectionString()!;
        var holder = new SqliteConnection(connectionString);
        await holder.OpenAsync(ct);
        await RunAsync(holder, "BEGIN IMMEDIATE", ct);
        return holder;
    }

    private static async Task RunAsync(SqliteConnection holder, string sql, CancellationToken ct)
    {
        await using var command = holder.CreateCommand();
#pragma warning disable CA2100 // the statements are the test's own
        command.CommandText = sql;
#pragma warning restore CA2100
        await command.ExecuteNonQueryAsync(ct);
    }

    [Fact]
    public async Task WithoutAPlotFile_ThereIsNoAgentAndNoListAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(null);
        await using var bot = await ArriveAsync(server, "SemTerra", ct);
        await bot.Bot.SyncAsync(ct);

        bot.Player.NearbyEntities.Any(e => e.PositionX == At(1).X && e.PositionY == At(1).Y).Should().BeFalse();
        var list = async () => await bot.Bot.WaitForAsync<LandList>(null, TimeSpan.FromMilliseconds(500), ct);
        await list.Should().ThrowAsync<TimeoutException>();
    }
}

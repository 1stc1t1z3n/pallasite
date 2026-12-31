using Coordinates = Pallasite.API.Coordinates;
using Text = Pallasite.API.Text;
using AwesomeAssertions;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.HeadlessClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Lands;
using Pallasite.Game.Persistence;
using Pallasite.Game.Services;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Xunit;

namespace E2E;

// CG-14, the second step: the leader builds on his guild's plot with the line of the build mode. The buildings are the test's own
public sealed partial class GuildLandTests
{
    private const uint House = 14043, Smith = 14013, Big = 14200, NotForPlayers = 14300, Stone = 14072, Cost = 100_000;

    private static string Buildings => $$"""
        { "buildings": [
          { "number": {{House}}, "group": "house", "players": true, "yang": {{Cost}},
            "ground": { "left": 300, "back": 300, "right": 300, "front": 300 },
            "walls": [{ "left": 200, "back": 200, "right": 200, "front": 200 }],
            "materials": [{ "item": {{TestServer.NewcomerPotion}}, "count": 3 }, { "item": {{TestServer.RedPotion}}, "count": 1 }] },
          { "number": {{Smith}}, "group": "smith", "needsGroup": "house", "players": true, "yang": {{Cost}},
            "ground": { "left": 200, "back": 200, "right": 200, "front": 200 } },
          { "number": {{Big}}, "players": true, "yang": 0, "ground": { "left": 800, "back": 800, "right": 800, "front": 800 } },
          { "number": {{Stone}}, "players": true, "yang": {{Cost}}, "ground": { "left": 100, "back": 100, "right": 100, "front": 100 } },
          { "number": {{NotForPlayers}}, "yang": 0, "ground": { "left": 100, "back": 100, "right": 100, "front": 100 } },
          {{Altar(1)}}, {{Altar(2)}}, {{Altar(3)}},
          { "number": {{Tree}}, "players": true, "yang": {{Cost}}, "ground": { "left": 50, "back": 50, "right": 50, "front": 50 },
            "materials": [{ "item": {{TestServer.RedPotion}}, "count": 1 }] }
        ] }
        """;

    private const uint AltarOne = 14101, Tree = 14062;

    private static string Altar(int level) => $$"""
        { "number": {{AltarOne - 1 + level}}, "group": "altar", "altarLevel": {{level}}, "players": true, "yang": 0,
          "ground": { "left": 100, "back": 100, "right": 100, "front": 100 }, "walls": [{ "left": 60, "back": 60, "right": 60, "front": 60 }] }
        """;

    // centimetres from the map's corner: plot 1 goes from 60000 to 62000 each way
    private static string Line(uint number, int x = 60_400, int y = 60_400, int turn = 0) => $"/build c {number} {x} {y} 0 0 {turn}";

    private static Task SayAsync(Visitor who, string line, CancellationToken ct) =>
        who.Bot.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = line }, ct);

    /// <summary>A line, after the pace of one a second of each leader</summary>
    private static async Task<ChatOutcoming> AskAsync(Visitor who, string line, Text answer, CancellationToken ct)
    {
        await Task.Delay(1100, ct);
        await SayAsync(who, line, ct);
        return await HearsAsync(who, Pt(answer), ct);
    }

    /// <summary>The leader of a guild that owns plot 1, standing on it</summary>
    private static async Task<Visitor> OwnerAsync(TestServer server, string name, CancellationToken ct, uint plot = 1)
    {
        var owner = await ArriveAsync(server, name, ct, plot, guild: name);
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.GuildLands.Add(new GuildLand { PlotId = plot, GuildId = owner.Player.Player.GuildId!.Value, BoughtAt = DateTime.UtcNow, LastLoginAt = DateTime.UtcNow });
            await db.SaveChangesAsync(ct);
        }

        await server.OnTheTickAsync(() => server.Services.GetRequiredService<LandService>().RefreshAsync());
        return owner;
    }

    private static async Task GiveMaterialsAsync(TestServer server, Visitor who)
    {
        await server.GiveItemAsync(who.Player, TestServer.NewcomerPotion, x => x.Count = 2);
        await server.GiveItemAsync(who.Player, TestServer.NewcomerPotion, x => x.Count = 2);
        await server.GiveItemAsync(who.Player, TestServer.RedPotion);
    }

    private static async Task<int> CarriesAsync(TestServer server, Visitor who, uint item)
    {
        var count = 0;
        await server.OnTheTickAsync(() => count = who.Player.Inventory.Items.Where(x => x.ItemId == item).Sum(x => x.Count));
        return count;
    }

    private static async Task<List<(uint Number, int Turn)>> BuiltAsync(TestServer server)
    {
        using var scope = server.Services.CreateScope();
        var rows = await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildBuildings.AsNoTracking().ToListAsync();
        return rows.Select(x => (x.Number, x.Turn)).ToList();
    }

    private static Task<SpawnCharacter> SeesBuildingAsync(Visitor who, uint number, CancellationToken ct) =>
        who.Bot.WaitForAsync<SpawnCharacter>(s => s.CharacterType == EEntityType.BUILDING && s.Class == number, HeadlessClient.DefaultTimeout, ct);

    [Fact]
    public async Task TheLeaderBuildsTheGuildHouse_OthersSeeIt_AndItStaysAfterARestartAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: Buildings);
        await using var owner = await OwnerAsync(server, "Obreiro", ct);
        await using var other = await ArriveAsync(server, "Curioso", ct);
        await GiveMaterialsAsync(server, owner);

        await SayAsync(owner, Line(House, turn: 90), ct);

        var seen = await SeesBuildingAsync(other, House, ct);
        (seen.PositionX, seen.PositionY, seen.Angle).Should().Be((409_600 + 60_400, 896_000 + 60_400, 90f));
        await HearsAsync(owner, Pt(Texts.Lands.Built), ct);
        owner.Player.GetPoint(EPoint.GOLD).Should().Be(Yang - Cost);
        (await CarriesAsync(server, owner, TestServer.NewcomerPotion), await CarriesAsync(server, owner, TestServer.RedPotion)).Should().Be((1, 0));
        (await BuiltAsync(server)).Should().Equal((House, 90));
        await TestServer.WaitUntilAsync(async () => (await SavedAsync(server, owner.Player.Player.Id)).Gold == Yang - Cost, "the price is saved", ct);
        await other.Bot.SyncAsync(ct);
        other.Bot.TryTake<ChatOutcoming>(m => m.Message.Contains("/build", StringComparison.Ordinal), out _).Should().BeFalse("the line is not chat");

        await server.RestartAsync();

        await using var back = await ArriveAsync(server, "Regresso", ct);
        (await SeesBuildingAsync(back, House, ct)).Angle.Should().Be(90f);

        await using var again = await ArriveAsync(server, "Fim2", ct);
        await server.OnTheTickAsync(() => back.Player.Move(At(1).X - 100, At(1).Y));
        var guild = (await SavedAsync(server, back.Player.Player.Id)).Plots.Single().Guild;
        using (var scope = server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.Where(x => x.Id == guild).ExecuteDeleteAsync(ct);
        }

        await server.OnTheTickAsync(() => server.Services.GetRequiredService<LandService>().RefreshAsync());
        await back.Bot.WaitForAsync<RemoveCharacter>(null, HeadlessClient.DefaultTimeout, ct);
        (await BuiltAsync(server)).Should().BeEmpty("the buildings go with the guild");
    }

    [Fact]
    public async Task ABuildingIsRefused_AndNothingIsTaken_UnlessEveryRuleHoldsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: Buildings);
        await using var owner = await OwnerAsync(server, "Regras", ct);
        await using var member = await ArriveAsync(server, "Membro", ct);
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.GuildMembers.Add(new Pallasite.Game.Persistence.Entities.Guilds.GuildMember
                { GuildId = owner.Player.Player.GuildId!.Value, PlayerId = member.Player.Player.Id, RankPosition = 2, IsLeader = true });
            await db.SaveChangesAsync(ct);
        }

        await server.OnTheTickAsync(() => ((PlayerEntity)member.Player).RefreshGuildAsync());
        await server.OnTheTickAsync(() => member.Player.Move(At(1).X - 100, At(1).Y + 100)); // on the plot: only the owner check is left

        await AskAsync(member, Line(House), Texts.Lands.BuildNotLeader, ct);
        await Task.Delay(1100, ct); // one building or pulling down a second
        await AskAsync(member, "/build d 1", Texts.Lands.PullDownNotLeader, ct);
        await AskAsync(owner, Line(Smith), Texts.Lands.HouseFirst, ct);
        await AskAsync(owner, Line(House), Texts.Lands.NoMaterials, ct);
        await GiveMaterialsAsync(server, owner);
        await AskAsync(owner, Line(House, x: 60_100), Texts.Lands.NoRoom, ct); // over the edge of the plot
        await AskAsync(owner, Line(House, x: 60_900, y: 61_000), Texts.Lands.NoRoom, ct); // over the leader himself
        await server.OnTheTickAsync(() => owner.Player.Move(At(1).X - 2000, At(1).Y));
        await AskAsync(owner, Line(House), Texts.Lands.NotOnPlot, ct);
        await server.OnTheTickAsync(() => owner.Player.Move(At(1).X - 100, At(1).Y));
        // typed by somebody, or from a client with another list: told no, any number of times, and the connection stays
        foreach (var no in new[] { Line(NotForPlayers), "/build c 14043 60400 60400 5 0 0", "/build c 14043 60400", "/build a house please", Line(999), "/build" })
        {
            await SayAsync(owner, no, ct);
            await HearsAsync(owner, Pt(Texts.Lands.CannotBuild), ct);
        }

        await owner.Bot.SyncAsync(ct);
        (await BuiltAsync(server)).Should().BeEmpty();
        owner.Player.GetPoint(EPoint.GOLD).Should().Be(Yang);
        (await CarriesAsync(server, owner, TestServer.NewcomerPotion)).Should().Be(4);

        await AskAsync(owner, Line(House), Texts.Lands.Built, ct);
        await AskAsync(owner, Line(House, x: 61_600, y: 61_600), Texts.Lands.AlreadyBuilt, ct);
        await AskAsync(owner, Line(Smith, x: 60_500), Texts.Lands.NoRoom, ct); // over the house
        await server.OnTheTickAsync(() => owner.Player.Die());
        await Task.Delay(1100, ct);
        await SayAsync(owner, Line(Smith, x: 61_500, y: 60_400), ct);
        await owner.Bot.SyncAsync(ct);

        (await BuiltAsync(server)).Should().Equal((House, 0));
        owner.Player.GetPoint(EPoint.GOLD).Should().Be(Yang - Cost);
    }

    // a decoration: no group, so as many as have room, each paid in yang and materials
    [Fact]
    public async Task ATreeIsPlacedAndSeen_AndSoIsASecondAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: Buildings);
        await using var owner = await OwnerAsync(server, "Jardim", ct);
        await using var other = await ArriveAsync(server, "Visita", ct);
        await server.GiveItemAsync(owner.Player, TestServer.RedPotion);
        await server.GiveItemAsync(owner.Player, TestServer.RedPotion);

        await AskAsync(owner, Line(Tree), Texts.Lands.Built, ct);
        var first = await SeesBuildingAsync(other, Tree, ct);
        await AskAsync(owner, Line(Tree, x: 60_600), Texts.Lands.Built, ct);
        var second = await SeesBuildingAsync(other, Tree, ct);

        (first.PositionX, second.PositionX).Should().Be((409_600 + 60_400, 409_600 + 60_600));
        (await CarriesAsync(server, owner, TestServer.RedPotion)).Should().Be(0);
        owner.Player.GetPoint(EPoint.GOLD).Should().Be(Yang - 2 * Cost);
    }

    [Fact]
    public async Task APlotLostWhileTheBuildingIsWritten_TakesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: Buildings);
        await using var owner = await OwnerAsync(server, "Perde", ct);
        await GiveMaterialsAsync(server, owner);
        await TestServer.WaitUntilAsync(async () => (await SavedAsync(server, owner.Player.Player.Id)).Gold == Yang, "the starting yang is saved", ct);

        await using var holder = await HoldAsync(server, ct);
        await SayAsync(owner, Line(House), ct);
        await server.WaitOnTheTickAsync(() => owner.Player.GetPoint(EPoint.GOLD) == Yang - Cost, "the price is held", ct);
        await server.OnTheTickAsync(() => ((PlayerEntity)owner.Player).SavePlayerSnapshot()); // as a gain of yang would, meanwhile
        await RunAsync(holder, "DELETE FROM GuildLands", ct);
        await RunAsync(holder, "COMMIT", ct);

        await HearsAsync(owner, Pt(Texts.Lands.BuildTryAgain), ct);
        owner.Player.GetPoint(EPoint.GOLD).Should().Be(Yang);
        (await CarriesAsync(server, owner, TestServer.NewcomerPotion), await CarriesAsync(server, owner, TestServer.RedPotion)).Should().Be((4, 1));
        (await BuiltAsync(server)).Should().BeEmpty();
        await owner.Bot.SyncAsync(ct); // the session goes on
        await Task.Delay(1500, ct); // what was queued is written
        (await SavedAsync(server, owner.Player.Player.Id)).Gold.Should().Be(Yang, "no copy of the yang without the price stays behind");
    }

    [Fact]
    public async Task NoMonsterAppearsOnABuilding_AlsoAfterARestartAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: Buildings);
        await using var owner = await OwnerAsync(server, "Muro", ct);
        await server.OnTheTickAsync(() => owner.Player.Move(409_600 + 60_050, At(1).Y)); // on the plot, off the big ground
        (await DogAppearsAsync(server)).Should().BeTrue("nothing stands there yet");
        await server.OnTheTickAsync(async () =>
        {
            using var scope = server.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.GuildBuildings.Add(new GuildBuilding { PlotId = 1, Number = Big, X = 61_000, Y = 61_000 });
            await db.SaveChangesAsync(ct);
            await server.Services.GetRequiredService<LandService>().RefreshAsync();
        });
        (await DogAppearsAsync(server)).Should().BeFalse("the building covers the whole spot");

        await server.RestartAsync();

        (await DogAppearsAsync(server)).Should().BeFalse("the ground is covered from the start");
    }

    private sealed class Strip(EMapAttributes attribute) : IMapAttributeProvider, IMapAttributeSet
    {
        public Task<IMapAttributeSet?> GetAttributesAsync(string mapName, Coordinates position, uint mapWidth, uint mapHeight,
            CancellationToken cancellationToken = default) => Task.FromResult<IMapAttributeSet?>(this);

        // under the ground asked for, away from who stands on the plot
        public EMapAttributes GetAttributesAt(Coordinates coords) => coords.X is >= 409_600 + 60_150 and <= 409_600 + 60_350 ? attribute : default;
    }

    [Theory]
    [InlineData(EMapAttributes.WATER)]
    [InlineData(EMapAttributes.BLOCK)]
    public async Task NothingIsBuiltOverWaterOrBlockedGroundAsync(EMapAttributes attribute)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, new Strip(attribute), buildings: Buildings);
        await using var owner = await OwnerAsync(server, "Molhado", ct);

        await AskAsync(owner, Line(Stone, x: 60_250), Texts.Lands.NoRoom, ct);

        (await BuiltAsync(server)).Should().BeEmpty();
    }

    [Fact]
    public async Task ASecondAskAtOnceIsDroppedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: Buildings);
        await using var owner = await OwnerAsync(server, "Pressa", ct);

        await SayAsync(owner, Line(Stone), ct);
        await SayAsync(owner, Line(Stone, x: 60_900, y: 60_200), ct); // inside the second: no answer, nothing built

        await HearsAsync(owner, Pt(Texts.Lands.Built), ct);
        await owner.Bot.SyncAsync(ct);
        (await BuiltAsync(server)).Should().HaveCount(1);
        owner.Player.GetPoint(EPoint.GOLD).Should().Be(Yang - Cost);
    }

    [Fact]
    public async Task AnAskSentDuringTheWrite_WaitsForItAndSeesWhatWasBuiltAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: Buildings);
        await using var owner = await OwnerAsync(server, "Espera", ct);
        await using var holder = await HoldAsync(server, ct);

        await SayAsync(owner, Line(Stone), ct);
        await server.WaitOnTheTickAsync(() => owner.Player.GetPoint(EPoint.GOLD) == Yang - Cost, "the price is held", ct);
        await Task.Delay(1100, ct);
        await SayAsync(owner, Line(Stone), ct); // a connection's next packet waits for the one in hand
        await RunAsync(holder, "COMMIT", ct);

        await HearsAsync(owner, Pt(Texts.Lands.Built), ct);
        await HearsAsync(owner, Pt(Texts.Lands.NoRoom), ct);
        (await BuiltAsync(server)).Should().HaveCount(1);
        owner.Player.GetPoint(EPoint.GOLD).Should().Be(Yang - Cost);
    }

    [Theory]
    [InlineData("/build c 0 -1 -1 0 0 0", true)] // no build mode sends it
    [InlineData("/build a house please", false)] // somebody typed it
    public async Task OnlyForgedLinesCountToTheClosingOfTheConnectionAsync(string line, bool closes)
    {
        var ct = TestContext.Current.CancellationToken;
        // ten bad lines close; twelve lines are well inside the pace of commands, so only the counter of bad lines can do it
        await using var server = await StartAsync(Lands, buildings: Buildings, options: o => o.Chat.DroppedMessagesToKick = 10);
        await using var owner = await OwnerAsync(server, "Falso", ct);

        for (var i = 0; i < 12; i++) await SayAsync(owner, line, ct);

        if (closes) await server.WaitForTheSessionToEndAsync("falso", ct);
        else await owner.Bot.SyncAsync(ct);
    }

    private static (int X, int Y) Spot(int x, int y) => (409_600 + x, 896_000 + y); // centimetres from the map's corner

    /// <summary>What the movement check says to a report of the client at the place, from where the server last had him</summary>
    private static async Task<bool> WalksAsync(TestServer server, Visitor who, (int X, int Y) from, (int X, int Y) to)
    {
        var walked = false;
        await server.OnTheTickAsync(() => who.Player.Move(from.X, from.Y));
        await server.OnTheTickAsync(() => walked = ((PlayerEntity)who.Player).AcceptClientPosition(to.X, to.Y));
        return walked;
    }

    private static bool InTheHouse(Visitor who) =>
        who.Player.PositionX is > 409_600 + 60_200 and < 409_600 + 60_600 && who.Player.PositionY is > 896_000 + 60_200 and < 896_000 + 60_600;

    private static Task PullAsync(Visitor who, uint vid, CancellationToken ct) => SayAsync(who, $"/build d {vid}", ct);

    [Fact]
    public async Task TheWallsStopWhoWalksOrIsPushed_AndOnlyTheOwnerPullsTheBuildingDownAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: Buildings);
        await using var owner = await OwnerAsync(server, "Muralha", ct);
        await using var neighbour = await OwnerAsync(server, "Vizinho", ct, plot: 2);
        await GiveMaterialsAsync(server, owner);
        await AskAsync(owner, Line(House), Texts.Lands.Built, ct);
        var house = (await SeesBuildingAsync(owner, House, ct)).Vid;
        await AskAsync(owner, Line(Stone, x: 60_900, y: 60_200), Texts.Lands.Built, ct);

        (await WalksAsync(server, owner, Spot(60_900, 60_400), Spot(60_400, 60_400))).Should().BeFalse("the house is a wall");
        (await WalksAsync(server, owner, Spot(60_900, 60_900), Spot(60_900, 60_200))).Should().BeTrue("the stone's shape is not known");
        await server.OnTheTickAsync(() =>
        {
            owner.Player.Move(Spot(60_800, 60_400).X, Spot(60_800, 60_400).Y);
            ((PlayerEntity)owner.Player).Push(Spot(61_000, 60_400).X, Spot(61_000, 60_400).Y, 600);
            owner.Player.IsAttrOnStraightPathTo(new Coordinates((uint)Spot(60_000, 60_400).X, (uint)Spot(60_000, 60_400).Y),
                EMapAttributes.BLOCK | EMapAttributes.OBJECT).Should().BeTrue("what a monster's way is asked with");
        });
        owner.Player.PositionX.Should().BeInRange(Spot(60_590, 0).X, Spot(60_700, 0).X, "the push stopped at the wall");

        var gold = owner.Player.GetPoint(EPoint.GOLD);
        await Task.Delay(1100, ct);
        await PullAsync(neighbour, house, ct); // another guild's building, from his own plot
        await server.OnTheTickAsync(() => owner.Player.Move(Spot(58_000, 60_400).X, Spot(58_000, 60_400).Y));
        await PullAsync(owner, house, ct);
        await HearsAsync(owner, Pt(Texts.Lands.NotOnPlot), ct);
        await neighbour.Bot.SyncAsync(ct);
        (await BuiltAsync(server)).Should().HaveCount(2);

        await server.OnTheTickAsync(() => owner.Player.Move(Spot(60_900, 60_400).X, Spot(60_900, 60_400).Y));
        await Task.Delay(1100, ct);
        await PullAsync(owner, house, ct);

        await HearsAsync(owner, Pt(Texts.Lands.PulledDown), ct);
        await owner.Bot.WaitForAsync<RemoveCharacter>(r => r.Vid == house, HeadlessClient.DefaultTimeout, ct);
        (await BuiltAsync(server)).Should().Equal((Stone, 0));
        owner.Player.GetPoint(EPoint.GOLD).Should().Be(gold, "nothing comes back");
        (await WalksAsync(server, owner, Spot(60_900, 60_400), Spot(60_400, 60_400))).Should().BeTrue("the ground is free again");
    }

    [Fact]
    public async Task WhoStandsWhereAWallAppears_OrLeftTheGameThere_IsPutOutAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: Buildings);
        await using var owner = await OwnerAsync(server, "Dentro", ct);
        var gone = await ArriveAsync(server, "Ausente", ct);
        var inside = Spot(60_450, 60_400);
        await server.OnTheTickAsync(() => gone.Player.Move(inside.X, inside.Y));
        await gone.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("ausente", ct);
        await server.OnTheTickAsync(() => owner.Player.Move(inside.X, inside.Y));

        await server.OnTheTickAsync(async () =>
        {
            using var scope = server.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.GuildBuildings.Add(new GuildBuilding { PlotId = 1, Number = House, X = 60_400, Y = 60_400 });
            await db.SaveChangesAsync(ct);
            await server.Services.GetRequiredService<LandService>().RefreshAsync();
        });

        InTheHouse(owner).Should().BeFalse("he was put out when the building appeared");
        await using var back = await ArriveAgainAsync(server, "Ausente", ct);
        InTheHouse(back).Should().BeFalse("he comes back outside the walls");
        var (left, top) = Spot(60_000, 60_000);
        (back.Player.PositionX < left || back.Player.PositionX > left + 2000 || back.Player.PositionY < top || back.Player.PositionY > top + 2000)
            .Should().BeTrue("on another guild's plot with walls he comes back just outside it");
    }

    [Fact]
    public async Task ATradeClosesBeforeWhoIsInsideAWallIsMovedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: Buildings);
        await using var owner = await OwnerAsync(server, "Troca", ct);
        await using var other = await ArriveAsync(server, "Fregues", ct);
        var (x, y) = Spot(60_450, 60_400);
        await server.OnTheTickAsync(() => { owner.Player.Move(x, y); other.Player.Move(x, y + 20); });
        await server.WaitOnTheTickAsync(() => owner.Player.NearbyEntities.Any(e => e.Vid == other.Player.Vid), "they see each other", ct);
        await owner.Bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = other.Player.Vid }, ct);
        await server.WaitOnTheTickAsync(() => ((PlayerEntity)owner.Player).Trade is not null, "the trade is open", ct);

        await AppearAsync(server, new GuildBuilding { PlotId = 1, Number = House, X = 60_400, Y = 60_400 }, ct);

        await server.OnTheTickAsync(() => ((PlayerEntity)owner.Player).Trade.Should().BeNull());
        InTheHouse(owner).Should().BeFalse();
        InTheHouse(other).Should().BeFalse();
    }

    // two walls that touch at one corner of the blocked squares and nowhere else (every number a multiple of 50 from the map's corner)
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public async Task NoShortStepSlipsBetweenTwoWallsThatTouchAtACornerAsync(int side)
    {
        await using var server = await StartAsync(Lands, buildings: Buildings);
        var crossed = new List<string>();
        await server.OnTheTickAsync(() =>
        {
            var map = (Map)server.Services.GetRequiredService<IWorld>().GetMapByName(TestServer.MapName)!;
            var (x, y) = Spot(60_400, 60_400);
            var (cx, cy) = (x + side * 150, y - 150);
            // below, ending at the corner, and beside it, beginning there
            map.Wall(990, [new Footprint(cx - side * 150, cy - 50, new Ground(150, 50, 150, 50), 0)]);
            map.Wall(991, [new Footprint(cx + side * 50, cy + 150, new Ground(50, 150, 50, 150), 0)]);
            var terrain = (IMovementTerrain)map;
            for (var a = 1; a < 120; a += 3)
            for (var b = -40; b < 120; b += 3)
            for (var c = -40; c < 120; c += 3)
            for (var d = 1; d < 120; d += 3)
            {
                // from the inner side of the corner to the outer one
                var (from, to) = ((X: cx - side * a, Y: cy + b), (X: cx + side * c, Y: cy - d));
                if (Math.Abs(to.X - from.X) > 110 || Math.Abs(to.Y - from.Y) > 110 || !terrain.IsWalkable(from.X, from.Y) || !terrain.IsWalkable(to.X, to.Y)) continue;
                if (crossed.Count == 0 && new MovementValidator(from.X, from.Y).Check(to.X, to.Y, 0, 10, map) == MovementVerdict.Accepted)
                    crossed.Add($"{from.X - cx} {from.Y - cy} to {to.X - cx} {to.Y - cy}");
            }
        });

        crossed.Should().BeEmpty();
    }

    // ground that says what the test makes it say, once the world is up
    private sealed class Painted : IMapAttributeProvider, IMapAttributeSet
    {
        public Func<int, int, EMapAttributes> Paint { get; set; } = (_, _) => default;

        public Task<IMapAttributeSet?> GetAttributesAsync(string mapName, Coordinates position, uint mapWidth, uint mapHeight,
            CancellationToken cancellationToken = default) => Task.FromResult<IMapAttributeSet?>(this);

        public EMapAttributes GetAttributesAt(Coordinates coords) => Paint((int)coords.X - 409_600, (int)coords.Y - 896_000);
    }

    [Fact]
    public async Task WhoIsPutOffAnotherGuildsPlot_KeepsItsPvpRules_OrGoesToTheMapsTownAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var ground = new Painted();
        await using var server = await StartAsync(Lands, ground, buildings: Buildings);
        await using var owner = await OwnerAsync(server, "Vizinho", ct);
        await using var visitor = await ArriveAsync(server, "Visita", ct);
        await AppearAsync(server, new GuildBuilding { PlotId = 1, Number = House, X = 61_000, Y = 61_000 }, ct);

        await server.OnTheTickAsync(() =>
        {
            var lands = server.Services.GetRequiredService<LandService>();
            var map = (Map)server.Services.GetRequiredService<IWorld>().GetMapByName(TestServer.MapName)!;
            var player = (PlayerEntity)visitor.Player;
            var (x, y) = Spot(60_100, 60_400);
            player.Move(x, y);
            lands.OffAnotherPlot(map, player).Should().Be((Spot(59_900, 0).X, y), "the nearest edge");

            ground.Paint = (px, _) => px < 60_000 ? EMapAttributes.NON_PVP : default;
            var put = lands.OffAnotherPlot(map, player)!.Value;
            put.X.Should().BeGreaterThanOrEqualTo(Spot(60_000, 0).X, "not onto safe ground from ground that is not");

            ground.Paint = (px, py) => px is < 60_000 or > 62_000 || py is < 60_000 or > 62_000 ? EMapAttributes.BLOCK : default;
            var town = lands.OffAnotherPlot(map, player);
            town.Should().NotBeNull().And.Be(player.TownPointOn(map));
            map.InWall(town!.Value.X, town.Value.Y).Should().BeFalse();
        });
    }

    [Fact]
    public async Task ABuildingThatIsNoLongerInTheFileStopsNobodyFromEnteringAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: Buildings);
        await using var owner = await OwnerAsync(server, "Antigo", ct);
        var gone = await ArriveAsync(server, "Passante", ct);
        var (x, y) = Spot(60_100, 60_400);
        await server.OnTheTickAsync(() => gone.Player.Move(x, y));
        await gone.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("passante", ct);
        await AppearAsync(server, new GuildBuilding { PlotId = 1, Number = 999, X = 61_000, Y = 61_000 }, ct);

        await using var back = await ArriveAgainAsync(server, "Passante", ct);

        back.Player.PositionX.Should().Be(x, "a building nobody knows moves nobody");
    }

    [Fact]
    public async Task TheAltarRaisesTheMemberLimit_OneStepForEachLevelOfTheGuild_AndNobodyIsExpelledWithoutItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: Buildings);
        await using var owner = await OwnerAsync(server, "Altar", ct);
        var guild = owner.Player.Player.GuildId!.Value;
        Task WindowSaysAsync(int limit) => server.WaitOnTheTickAsync(() => owner.Player.Guild?.MaxMemberCount == limit, $"the window says {limit}", ct);
        async Task SetAsync(byte level)
        {
            using var scope = server.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.Where(x => x.Id == guild)
                .ExecuteUpdateAsync(x => x.SetProperty(g => g.Level, level), ct);
        }

        await AskAsync(owner, Line(AltarOne + 1), Texts.Lands.AltarOneByOne, ct);
        await AskAsync(owner, Line(AltarOne), Texts.Lands.Built, ct);
        await WindowSaysAsync(32 + 6);
        await AskAsync(owner, Line(AltarOne), Texts.Lands.AlreadyBuilt, ct);
        await AskAsync(owner, Line(AltarOne + 1), Texts.Lands.AltarNeedsLevel, ct);

        await SetAsync(2);
        await AskAsync(owner, Line(AltarOne + 1), Texts.Lands.Built, ct); // where the lower one stands, its walls in the way of nothing
        await WindowSaysAsync(34 + 12);
        (await BuiltAsync(server)).Should().Equal((AltarOne + 1, 0));
        await AskAsync(owner, Line(AltarOne + 2), Texts.Lands.AltarNeedsLevel, ct);

        // the limit is asked as a member is added: 45 members take one more, 46 take none
        (await JoinUpToAsync(server, guild, 46, ct)).Should().Be(46);
        uint altar = 0;
        await server.OnTheTickAsync(() => altar = owner.Player.NearbyEntities.Single(e => e is BuildingEntity).Vid);
        await Task.Delay(1100, ct);
        await PullAsync(owner, altar, ct);
        await WindowSaysAsync(34);
        using (var scope = server.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildMembers.CountAsync(x => x.GuildId == guild, ct)).Should().Be(46);
        }

        (await JoinUpToAsync(server, guild, 47, ct)).Should().Be(46, "nobody joins above the limit");

        // pulled down and built again, the step is still the guild's: not without a level, except at the highest one
        await AskAsync(owner, Line(AltarOne), Texts.Lands.AltarNeedsLevel, ct);
        await SetAsync(20);
        await AskAsync(owner, Line(AltarOne), Texts.Lands.Built, ct);
        await AskAsync(owner, Line(AltarOne + 1), Texts.Lands.Built, ct);
        await AskAsync(owner, Line(AltarOne + 2), Texts.Lands.Built, ct);
        await WindowSaysAsync(70 + 18);

        // the plot goes: the altar with it, and the limit
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            await db.GuildLands.Where(x => x.GuildId == guild).ExecuteDeleteAsync(ct);
            var after = await scope.ServiceProvider.GetRequiredService<IGuildManager>().GetGuildByIdAsync(guild, ct);
            (after!.MaxMemberCount, after.Members.Length).Should().Be(((ushort)70, 46));
        }
    }

    [Fact]
    public async Task AStepOfTheAltarTakenWhileThisOneIsWrittenRefusesItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        // an altar that costs yang and materials
        var costly = Buildings.Replace(Altar(1), Altar(1).Replace("\"yang\": 0", $"\"yang\": {Cost}, \"materials\": [{{ \"item\": {TestServer.RedPotion}, \"count\": 1 }}]", StringComparison.Ordinal),
            StringComparison.Ordinal);
        await using var server = await StartAsync(Lands, buildings: costly);
        await using var owner = await OwnerAsync(server, "Degrau", ct);
        await server.GiveItemAsync(owner.Player, TestServer.RedPotion);
        await TestServer.WaitUntilAsync(async () => (await SavedAsync(server, owner.Player.Player.Id)).Gold == Yang, "the starting yang is saved", ct);

        await using var holder = await HoldAsync(server, ct);
        await SayAsync(owner, Line(AltarOne), ct);
        await server.WaitOnTheTickAsync(() => owner.Player.GetPoint(EPoint.GOLD) == Yang - Cost, "the price is held", ct);
        await RunAsync(holder, "UPDATE Guilds SET AltarStepLevel = Level", ct); // the step of this level is taken meanwhile
        await RunAsync(holder, "COMMIT", ct);

        await HearsAsync(owner, Pt(Texts.Lands.BuildTryAgain), ct);
        (await BuiltAsync(server)).Should().BeEmpty();
        owner.Player.GetPoint(EPoint.GOLD).Should().Be(Yang);
        (await CarriesAsync(server, owner, TestServer.RedPotion)).Should().Be(1);
    }

    /// <summary>New characters join the guild until it has <paramref name="members"/> or takes no more; how many it has then</summary>
    private static async Task<int> JoinUpToAsync(TestServer server, uint guild, int members, CancellationToken ct)
    {
        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var manager = scope.ServiceProvider.GetRequiredService<IGuildManager>();
        var count = await db.GuildMembers.CountAsync(x => x.GuildId == guild, ct);
        while (count < members)
        {
            var one = await db.Players.AsNoTracking().OrderByDescending(x => x.Id).FirstAsync(ct);
            (one.Id, one.Name, one.GuildId, one.AccountId) = (one.Id + 1, $"Vaga{one.Id + 1}", null, Guid.NewGuid());
            db.Players.Add(one);
            await db.SaveChangesAsync(ct);
            if (!await manager.AddMemberAsync(guild, one.Id, GuildConstants.DEFAULT_JOIN_RANK, ct)) break;
            count++;
        }

        return count;
    }

    // what is sealed comes from the walls that stand now: the order they came in does not matter, it goes with them and stays on the plot
    [Fact]
    public async Task SealedSquaresFollowTheWallsThatStandAndStayOnThePlotAsync()
    {
        await using var server = await StartAsync(Lands, buildings: Buildings);
        await server.OnTheTickAsync(() =>
        {
            var map = (Map)server.Services.GetRequiredService<IWorld>().GetMapByName(TestServer.MapName)!;
            var (x, y) = Spot(60_400, 60_400);
            Footprint below = new(x - 150, y - 50, new Ground(150, 50, 150, 50), 0), beside = new(x + 50, y + 150, new Ground(50, 150, 50, 150), 0);
            string Blocked()
            {
                var squares = new System.Text.StringBuilder();
                for (var sx = -300; sx < 300; sx += 50)
                    for (var sy = -300; sy < 300; sy += 50)
                        squares.Append(map.InWall(x + sx + 25, y + sy + 25) ? '#' : '.');
                return squares.ToString();
            }

            map.Wall(1, [below]);
            var alone = Blocked();
            map.Wall(2, [beside]);
            var both = Blocked();
            map.InWall(x - 75, y + 25).Should().BeTrue("a square that neither wall touches is sealed");
            map.Unwall(2);
            Blocked().Should().Be(alone);
            map.Unwall(1);
            map.Wall(2, [beside]);
            map.Wall(1, [below]);
            Blocked().Should().Be(both);

            // a plot that ends half a metre above the corner: nothing is sealed past its edge
            map.Unwall(1);
            map.Unwall(2);
            map.Cover(9, (x - 300, y - 300, x + 300, y + 50), 1, below);
            map.Wall(1, [below], 9);
            map.Wall(2, [beside], 9);
            map.InWall(x - 75, y + 25).Should().BeTrue();
            map.InWall(x - 75, y + 75).Should().BeFalse();
        });
    }

    private static Task AppearAsync(TestServer server, GuildBuilding row, CancellationToken ct) => server.OnTheTickAsync(async () =>
    {
        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        db.GuildBuildings.Add(row);
        await db.SaveChangesAsync(ct);
        await server.Services.GetRequiredService<LandService>().RefreshAsync();
    });

    // a ring of walls 1 m thick, turned as one building or made of four that meet at its corners: nobody gets out by steps too short to be sampled
    [Theory]
    [InlineData(0, false)]
    [InlineData(4, false)]
    [InlineData(30, false)]
    [InlineData(45, false)]
    [InlineData(30, true)]
    [InlineData(45, true)]
    public async Task NoRowOfShortStepsLeavesARingOfThinWallsAsync(int turn, bool fourBuildings)
    {
        await using var server = await StartAsync(Lands, buildings: Buildings);
        var escaped = false;
        await server.OnTheTickAsync(() =>
        {
            var map = (Map)server.Services.GetRequiredService<IWorld>().GetMapByName(TestServer.MapName)!;
            var (x, y) = Spot(60_413, 60_437);
            var (sin, cos) = Math.SinCos(turn * Math.PI / 180);
            // south, north, west and east: the sides touch face to end, none laps over another
            Footprint Side(int across, int up, Ground ground) => new(x + (int)Math.Round(across * cos + up * sin), y + (int)Math.Round(up * cos - across * sin), ground, turn);
            Footprint[] sides =
            [
                Side(0, -200, new Ground(250, 50, 250, 50)), Side(0, 200, new Ground(250, 50, 250, 50)),
                Side(-200, 0, new Ground(50, 150, 50, 150)), Side(200, 0, new Ground(50, 150, 50, 150)),
            ];
            if (fourBuildings)
                for (var i = 0; i < sides.Length; i++) map.Wall(990 + (uint)i, [sides[i]]);
            else map.Wall(999, sides);

            var seen = new HashSet<(int, int)> { (x, y) };
            var next = new Queue<(int X, int Y)>(seen);
            while (next.TryDequeue(out var at) && !escaped)
            {
                for (var dx = -70; dx <= 70; dx += 14)
                {
                    for (var dy = -70; dy <= 70; dy += 14)
                    {
                        var to = (X: at.X + dx, Y: at.Y + dy);
                        if (dx * dx + dy * dy >= 75 * 75 || seen.Contains(to)) continue;
                        if (new MovementValidator(at.X, at.Y).Check(to.X, to.Y, 0, 10, map) != MovementVerdict.Accepted) continue;
                        seen.Add(to);
                        next.Enqueue(to);
                        escaped |= Math.Abs(to.X - x) > 500 || Math.Abs(to.Y - y) > 500;
                    }
                }
            }
        });

        escaped.Should().BeFalse();
    }

    [Fact]
    public async Task WhoIsPutOutOfAWallStaysOffSafeGroundAndOnHisSideOfClosedGroundAsync()
    {
        // a safe strip just west of the wall's edge, where the nearest way out would be; and the same strip as blocked ground
        foreach (var attribute in new[] { EMapAttributes.NON_PVP, EMapAttributes.BLOCK })
        {
            await using var server = await StartAsync(Lands, new Strip(attribute), buildings: Buildings);
            (int X, int Y)? free = null;
            await server.OnTheTickAsync(() =>
            {
                var map = (Map)server.Services.GetRequiredService<IWorld>().GetMapByName(TestServer.MapName)!;
                var (x, y) = Spot(60_400, 60_400);
                map.Wall(999, [new Footprint(x, y, new Ground(50, 300, 50, 300), 0)]);
                free = map.OutOfWalls(x - 20, y);
            });

            free.Should().NotBeNull();
            free!.Value.X.Should().BeGreaterThan(Spot(60_400, 0).X, "the other side of the strip is neither as near nor reached through nothing but walls");
        }
    }

    // the thinnest piece the file takes, 1 m by 6 m: the movement check looks every quarter of a metre and lets half a metre of wall pass
    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(30)]
    [InlineData(45)]
    public async Task NoStepCrossesTheThinnestWall_AlsoTurnedAsync(int turn)
    {
        await using var server = await StartAsync(Lands, buildings: Buildings);
        var crossed = new List<string>();
        await server.OnTheTickAsync(() =>
        {
            var map = (Map)server.Services.GetRequiredService<IWorld>().GetMapByName(TestServer.MapName)!;
            // its middle falls differently on the grid of the blocked squares each time
            foreach (var (shiftX, shiftY) in new[] { (0, 0), (13, 37), (25, 25), (41, 8) })
            {
            var (x, y) = Spot(60_400 + shiftX, 60_400 + shiftY);
            map.Unwall(999);
            map.Wall(999, [new Footprint(x, y, new Ground(50, 300, 50, 300), turn)]);
            var (sin, cos) = Math.SinCos(turn * Math.PI / 180);
            // from one side to the other, straight and aslant, all along the wall and with the samples falling everywhere
            for (var along = -140; along <= 140; along += 3) // never past the ends
            {
                for (var side = 51; side < 250; side += 2)
                {
                    foreach (var aslant in new[] { -150, 0, 150 })
                    {
                        (int X, int Y) At(int across, int up) => (x + (int)Math.Round(across * cos + up * sin), y + (int)Math.Round(up * cos - across * sin));
                        var (from, to) = (At(-side, along), At(side, along + aslant));
                        if (!((IMovementTerrain)map).IsWalkable(from.X, from.Y)) continue; // nobody stands there
                        var check = new MovementValidator(from.X, from.Y);
                        if (check.Check(to.X, to.Y, 0, 10, map) == MovementVerdict.Accepted) crossed.Add($"{shiftX} {along} {side} {aslant}");
                    }
                }
            }
            }
        });

        crossed.Should().BeEmpty();
    }

    private static async Task<Visitor> ArriveAgainAsync(TestServer server, string name, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        return new Visitor(bot, server.Player(name));
    }

    /// <summary>Rows another process wrote: this one has not read them</summary>
    private static async Task WriteBehindItsBackAsync(TestServer server, int count, uint number, int x, CancellationToken ct)
    {
        using var scope = server.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        for (var i = 0; i < count; i++) db.GuildBuildings.Add(new GuildBuilding { PlotId = 1, Number = number, X = x, Y = x });
        await db.SaveChangesAsync(ct);
    }

    [Theory]
    [InlineData(1, 60_400)] // one that covers the same ground
    [InlineData(60, 62_000)] // the most decorations a plot takes, far from the new one
    public async Task TheClaimAsksTheRows_NotWhatThisProcessRememberedAsync(int count, int x)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(Lands, buildings: Buildings);
        await using var owner = await OwnerAsync(server, "Memoria", ct);
        await WriteBehindItsBackAsync(server, count, Stone, x, ct);

        await AskAsync(owner, Line(Stone), Texts.Lands.BuildTryAgain, ct);
        await AskAsync(owner, Line(Stone), count == 1 ? Texts.Lands.NoRoom : Texts.Lands.TooMany, ct); // the refusal read the rows

        (await BuiltAsync(server)).Should().HaveCount(count);
        owner.Player.GetPoint(EPoint.GOLD).Should().Be(Yang);
    }

    private static async Task<bool> DogAppearsAsync(TestServer server)
    {
        var appeared = false;
        await server.OnTheTickAsync(() =>
        {
            var map = (Map)server.Services.GetRequiredService<IWorld>().GetMapByName(TestServer.MapName)!;
            appeared = map.TrySpawnMonster(TestServer.WildDog, new SpawnPoint { Type = ESpawnPointType.MONSTER, X = 610, Y = 610 }, out _);
        });
        return appeared;
    }
}

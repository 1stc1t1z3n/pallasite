using Coordinates = Pallasite.API.Coordinates;
using Text = Pallasite.API.Text;
using AwesomeAssertions;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.HeadlessClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;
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
            "materials": [{ "item": {{TestServer.NewcomerPotion}}, "count": 3 }, { "item": {{TestServer.RedPotion}}, "count": 1 }] },
          { "number": {{Smith}}, "group": "smith", "needsGroup": "house", "players": true, "yang": {{Cost}},
            "ground": { "left": 200, "back": 200, "right": 200, "front": 200 } },
          { "number": {{Big}}, "players": true, "yang": 0, "ground": { "left": 800, "back": 800, "right": 800, "front": 800 } },
          { "number": {{Stone}}, "players": true, "yang": {{Cost}}, "ground": { "left": 100, "back": 100, "right": 100, "front": 100 } },
          { "number": {{NotForPlayers}}, "yang": 0, "ground": { "left": 100, "back": 100, "right": 100, "front": 100 } }
        ] }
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
    private static async Task<Visitor> OwnerAsync(TestServer server, string name, CancellationToken ct)
    {
        var owner = await ArriveAsync(server, name, ct, guild: name);
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.GuildLands.Add(new GuildLand { PlotId = 1, GuildId = owner.Player.Player.GuildId!.Value, BoughtAt = DateTime.UtcNow, LastLoginAt = DateTime.UtcNow });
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

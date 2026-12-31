using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.Teleporters;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>A server where the test monster is a teleporter; its file is made up, like its numbers</summary>
public sealed class TeleporterServer : IAsyncLifetime
{
    /// <summary>The arrival, in the units of /goto from the corner of the map: the same map, 3000 east and 2000 north of the start</summary>
    public const int ArrivalX = (TestServer.StartX + 3000 - 409600) / 100, ArrivalY = (TestServer.StartY + 2000 - 896000) / 100;

    public TestServer Server { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        Server = new TestServer { GameSettings = o => o.Portals.WarpSeconds = 0 }; // the wait of 5 s in the world before a warp is tested in the portals
        await Server.InitializeAsync();
        Server.Services.GetRequiredService<TeleporterManager>().Set([Guide()]);
    }

    internal static TeleporterFile Guide() => TeleporterFile.Parse("guide.json", $$"""
            { "id": "guide", "npc": {{TestServer.WildDog}}, "destinations": [
              { "id": "near", "name": { "pt": "Perto", "en": "Near" }, "map": "{{TestServer.MapName}}", "x": {{ArrivalX}}, "y": {{ArrivalY}},
                "minLevel": 5, "priceByLevel": [ { "fromLevel": 5, "price": 100 } ] },
              { "id": "high", "name": { "pt": "Alto", "en": "High" }, "map": "{{TestServer.MapName}}", "x": {{ArrivalX}}, "y": {{ArrivalY}}, "minLevel": 50, "price": 1 },
              { "id": "dear", "name": { "pt": "Caro", "en": "Dear" }, "map": "{{TestServer.MapName}}", "x": {{ArrivalX}}, "y": {{ArrivalY}}, "price": 5000 }
            ] }
            """);

    public async ValueTask DisposeAsync() => await Server.DisposeAsync();
}

/// <summary>The NPC who takes a player to another map: the menu, the answer asked again on the server, and the yang and the warp as one</summary>
public sealed class TeleporterTests(TeleporterServer fixture) : IClassFixture<TeleporterServer>
{
    private TestServer Server => fixture.Server;

    private async Task<(HeadlessClient Bot, IPlayerEntity Player, uint Npc)> ArriveAsync(string name, CancellationToken ct, byte level = 10, uint gold = 1000)
    {
        var (bot, _) = await Server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        var player = Server.Player(name);
        await Server.OnTheTickAsync(() =>
        {
            player.Player.Level = level;
            player.SetPoint(EPoint.GOLD, gold);
        });
        var npc = Server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, HeadlessClient.DefaultTimeout, ct);
        return (bot, player, npc.Vid);
    }

    private static async Task<QuestScript> AskAsync(HeadlessClient bot, uint npc, CancellationToken ct)
    {
        await bot.SendAsync(new ClickNpc { Vid = npc }, ct);
        return await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("[QUESTION", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
    }

    private static Task<ChatOutcoming> TextAsync(HeadlessClient bot, string text, CancellationToken ct) =>
        bot.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.INFO && m.Message == text, HeadlessClient.DefaultTimeout, ct);

    private async Task<uint> DbGoldAsync(uint playerId)
    {
        using var scope = Server.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking()
            .Where(x => x.Id == playerId).Select(x => x.Gold).SingleAsync();
    }

    /// <summary>
    /// A player's number is his class. No click of a client talks to a player as to a person, so the talk is begun here as the server's code
    /// would: the way is still not taken from him
    /// </summary>
    [Fact]
    public async Task AWayAnswered_IsNotTakenFromAPlayerWithTheNumberOfTheKeeperAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        const uint keeper = (uint)EPlayerClassGendered.NINJA_FEMALE;
        Server.Services.GetRequiredService<TeleporterManager>().Set([TeleporterFile.Parse("g.json", $$"""
            { "id": "g", "npc": {{keeper}}, "destinations": [
              { "id": "home", "name": { "pt": "Casa", "en": "Home" }, "map": "{{TestServer.MapName}}", "x": {{TeleporterServer.ArrivalX}}, "y": {{TeleporterServer.ArrivalY}} } ] }
            """)]);
        try
        {
            var (other, _) = await Server.EnterGameAsync("numero1", "Numero1", ct, EPlayerClassGendered.NINJA_FEMALE);
            await using var _o = other;
            var (bot, player, _) = await ArriveAsync("NumeroTele", ct);
            await using var _b = bot;
            var events = Server.Services.GetRequiredService<GameEventManager>();
            await Server.OnTheTickAsync(() => GameEventManager.RunWithoutWaiting(events.OnNpcClickAsync(keeper, player, Server.Player("Numero1").Vid), NullLogger.Instance));
            await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("[QUESTION", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);

            await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);

            await TextAsync(bot, Texts.Teleporter.TooFar.Format(player.Language), ct);
        }
        finally
        {
            Server.Services.GetRequiredService<TeleporterManager>().Set([TeleporterServer.Guide()]);
        }
    }

    [Fact]
    public async Task TheMenuShowsWhatThePlayerIsOffered_WithThePriceAndTheLevelThatIsMissingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _, npc) = await ArriveAsync("MenuTele", ct);
        await using var _ = bot;

        var menu = await AskAsync(bot, npc, ct);

        menu.Source.Should().Contain("Perto (100 yang)").And.Contain("Alto (nível 50)").And.Contain("Caro (5.000 yang)").And.Contain(Texts.Teleporter.Close.Format(Language.Pt));
    }

    /// <summary>The way home is written as free, in the player's language</summary>
    [Fact]
    public async Task AFreeWay_IsWrittenAsFreeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        Server.Services.GetRequiredService<TeleporterManager>().Set([TeleporterFile.Parse("g.json", $$"""
            { "id": "g", "npc": {{TestServer.WildDog}}, "destinations": [
              { "id": "home", "name": { "pt": "Casa", "en": "Home" }, "map": "{{TestServer.MapName}}", "x": {{TeleporterServer.ArrivalX}}, "y": {{TeleporterServer.ArrivalY}} } ] }
            """)]);
        try
        {
            var (bot, _, npc) = await ArriveAsync("GratisTele", ct);
            await using var _ = bot;

            (await AskAsync(bot, npc, ct)).Source.Should().Contain("Casa (grátis)");
        }
        finally
        {
            Server.Services.GetRequiredService<TeleporterManager>().Set([TeleporterServer.Guide()]);
        }
    }

    [Fact]
    public async Task TheWayHome_IsFree_AndTakesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        Server.Services.GetRequiredService<TeleporterManager>().Set([TeleporterFile.Parse("g.json", $$"""
            { "id": "g", "npc": {{TestServer.WildDog}}, "destinations": [
              { "id": "home", "name": { "pt": "Casa", "en": "Home" }, "map": "{{TestServer.MapName}}", "x": {{TeleporterServer.ArrivalX}}, "y": {{TeleporterServer.ArrivalY}} } ] }
            """)]);
        try
        {
            var (bot, player, npc) = await ArriveAsync("CasaTele", ct, level: 1, gold: 0);
            await using var _ = bot;
            await AskAsync(bot, npc, ct);

            await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
            await bot.WaitForAsync<Warp>(_ => true, HeadlessClient.DefaultTimeout, ct);

            player.Player.Gold.Should().Be(0u);
        }
        finally
        {
            Server.Services.GetRequiredService<TeleporterManager>().Set([TeleporterServer.Guide()]);
        }
    }

    /// <summary>A level gained with the menu open: the price is no longer the one that was shown, so nothing is charged and the menu comes again</summary>
    [Fact]
    public async Task APriceThatChangesWithTheMenuOpen_ChargesNothing_AndTheMenuComesAgainWithTheNewOneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        Server.Services.GetRequiredService<TeleporterManager>().Set([TeleporterFile.Parse("g.json", $$"""
            { "id": "g", "npc": {{TestServer.WildDog}}, "destinations": [
              { "id": "d", "name": { "pt": "Sítio", "en": "Place" }, "map": "{{TestServer.MapName}}", "x": {{TeleporterServer.ArrivalX}}, "y": {{TeleporterServer.ArrivalY}},
                "minLevel": 5, "priceByLevel": [ { "fromLevel": 5, "price": 100 }, { "fromLevel": 11, "price": 300 } ] } ] }
            """)]);
        try
        {
            var (bot, player, npc) = await ArriveAsync("MudaTele", ct, level: 10);
            await using var _ = bot;
            (await AskAsync(bot, npc, ct)).Source.Should().Contain("Sítio (100 yang)");
            await Server.OnTheTickAsync(() => player.Player.Level = 11);

            await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
            var again = await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("(300 yang)", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);

            again.Source.Should().Contain(Texts.Teleporter.PriceChanged.Format(Language.Pt));
            player.Player.Gold.Should().Be(1000u, "nothing was charged for the price that was shown");
            await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct); // the new price, on purpose
            await bot.WaitForAsync<Warp>(_ => true, HeadlessClient.DefaultTimeout, ct);
            player.Player.Gold.Should().Be(700u);
        }
        finally
        {
            Server.Services.GetRequiredService<TeleporterManager>().Set([TeleporterServer.Guide()]);
        }
    }

    [Fact]
    public async Task ADestinationThatIsClosedAfterTheMenu_AnswersThatItIsNotAvailableAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var file = TeleporterServer.Guide();
        Server.Services.GetRequiredService<TeleporterManager>().Set([file]);
        try
        {
            var (bot, player, npc) = await ArriveAsync("FechaTele", ct);
            await using var _ = bot;
            await AskAsync(bot, npc, ct);
            await Server.OnTheTickAsync(() => file.Destinations[0].Closed = true);

            await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
            await TextAsync(bot, Texts.Teleporter.NotNow.Format(Language.Pt), ct);

            player.Player.Gold.Should().Be(1000u);
        }
        finally
        {
            Server.Services.GetRequiredService<TeleporterManager>().Set([TeleporterServer.Guide()]);
        }
    }

    /// <summary>More destinations than a page: "More" shows the next page and the answer is of the one shown</summary>
    [Fact]
    public async Task ALongList_IsShownInPages_AndTheChoiceIsOfTheShownPageAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var many = string.Join(",", Enumerable.Range(1, 12).Select(i => $$"""
            { "id": "d{{i}}", "name": { "pt": "Sítio{{i}}", "en": "Place{{i}}" }, "map": "{{TestServer.MapName}}", "x": {{TeleporterServer.ArrivalX}}, "y": {{TeleporterServer.ArrivalY}}, "price": {{i}} }
            """));
        Server.Services.GetRequiredService<TeleporterManager>().Set([TeleporterFile.Parse("g.json", $$"""{ "id": "g", "npc": {{TestServer.WildDog}}, "destinations": [ {{many}} ] }""")]);
        try
        {
            var (bot, player, npc) = await ArriveAsync("PaginasTele", ct);
            await using var _ = bot;

            var first = await AskAsync(bot, npc, ct);
            first.Source.Should().Contain("Sítio8").And.NotContain("Sítio9").And.Contain(Texts.Teleporter.More.Format(Language.Pt));

            await bot.SendAsync(new QuestAnswer { Answer = 8 }, ct); // "More"
            var second = await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("Sítio9", StringComparison.Ordinal), HeadlessClient.DefaultTimeout, ct);
            second.Source.Should().NotContain("Sítio1 ");
            await bot.SendAsync(new QuestAnswer { Answer = 1 }, ct); // the second of the second page: Sítio10, 10 yang
            await bot.WaitForAsync<Warp>(_ => true, HeadlessClient.DefaultTimeout, ct);

            player.Player.Gold.Should().Be(990u);
        }
        finally
        {
            Server.Services.GetRequiredService<TeleporterManager>().Set([TeleporterServer.Guide()]);
        }
    }

    [Fact]
    public async Task TheBotAsks_Pays_AndArrivesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, npc) = await ArriveAsync("PagaTele", ct);
        await using var _ = bot;
        await AskAsync(bot, npc, ct);

        await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        var warp = await bot.WaitForAsync<Warp>(_ => true, HeadlessClient.DefaultTimeout, ct);

        (warp.PositionX, warp.PositionY).Should().Be((TestServer.StartX + 3000, TestServer.StartY + 2000), "on the point of the file");
        player.Player.Gold.Should().Be(900u);
        (await DbGoldAsync(player.Player.Id)).Should().Be(900u, "the yang is in the database when the client is told");
    }

    [Fact]
    public async Task ALevelThatIsTooLow_IsRefusedWithTheReason_AndNothingIsTakenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, npc) = await ArriveAsync("NivelTele", ct, level: 10);
        await using var _ = bot;
        await AskAsync(bot, npc, ct);

        await bot.SendAsync(new QuestAnswer { Answer = 1 }, ct); // "Alto", level 50
        await TextAsync(bot, Texts.Teleporter.NoLevel.Format(Language.Pt, 50), ct);

        player.Player.Gold.Should().Be(1000u);
    }

    [Fact]
    public async Task AfterAHit_TheJourneyIsRefusedWithTheTime_AndNothingIsTakenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, npc) = await ArriveAsync("GolpeTele", ct);
        await using var _ = bot;
        await AskAsync(bot, npc, ct);
        await Server.OnTheTickAsync(() => ((PlayerEntity)player).NoteFight()); // a hit given or taken, of a monster as well

        await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.INFO && m.Message.StartsWith("Não podes viajar em combate", StringComparison.Ordinal),
            HeadlessClient.DefaultTimeout, ct);

        player.Player.Gold.Should().Be(1000u);
    }

    [Fact]
    public async Task TooLittleYang_IsRefusedWithTheReason_AndTheLevelStaysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, npc) = await ArriveAsync("PobreTele", ct, gold: 99);
        await using var _ = bot;
        await AskAsync(bot, npc, ct);

        await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await TextAsync(bot, Texts.Teleporter.NoYang.Format(Language.Pt, 100), ct);

        player.Player.Gold.Should().Be(99u);
    }

    [Fact]
    public async Task TwoAnswersInARow_TakeTheYangOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, npc) = await ArriveAsync("DuasTele", ct);
        await using var _ = bot;
        await AskAsync(bot, npc, ct);

        await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await bot.WaitForAsync<Warp>(_ => true, HeadlessClient.DefaultTimeout, ct);
        await Task.Delay(300, ct);

        player.Player.Gold.Should().Be(900u);
        (await DbGoldAsync(player.Player.Id)).Should().Be(900u);
    }

    [Fact]
    public async Task AnAnswerFromFarAway_IsRefused_AndNothingIsTakenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, npc) = await ArriveAsync("LongeTele", ct);
        await using var _ = bot;
        await AskAsync(bot, npc, ct);
        await Server.OnTheTickAsync(() => ((MonsterEntity)player.Map!.GetEntity(npc)!).PositionX += 20_000); // the NPC is far now

        await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await TextAsync(bot, Texts.Teleporter.TooFar.Format(Language.Pt), ct);

        player.Player.Gold.Should().Be(1000u);
    }
}

using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Packets.Storage;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.API.Packets.Market;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Teleporters;
using Microsoft.Extensions.Logging;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Quiz;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.Reflection;
using Pallasite.Game.Mining;

namespace E2E;

/// <summary>The quiz event (docs/design/events/quiz-event.md): the opening, who gets in, what the hall refuses and the end by force</summary>
public partial class QuizTests
{
    private const uint Keeper = 9104;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private static string Pt(Text text) => text.Format(Language.Pt);

    private static async Task<TestServer> StartAsync(int places = 200, TimeProvider? clock = null, Action<IServiceCollection>? services = null,
        string? persons = null)
    {
        var server = new TestServer
        {
            Npcs = [Keeper, Flower],
            DataFiles = persons is null ? [] : new Dictionary<string, string> { [$"maps/{TestServer.MapName}/npc.txt"] = persons },
            QuizQuestions = """{ "questions": [ { "pt": "Sim?", "en": "Yes?", "yes": true }, { "pt": "Sim?", "en": "Yes?", "yes": true } ] }""",
            ReplaceServices = s =>
            {
                if (clock is not null) s.AddSingleton(clock);
                services?.Invoke(s);
            },
            GameSettings = o =>
            {
                o.Portals.WarpSeconds = 0;
                o.Quiz.Enabled = true;
                o.Quiz.Map = TestServer.MapName;
                o.Quiz.EntryNpc = Keeper;
                o.Quiz.Places = places;
                o.Quiz.Entry = new MapSpot { X = 600, Y = 600 };
                o.Quiz.AreaO = new MapArea { X = 590, Y = 590, Width = 8, Height = 8 };
                o.Quiz.AreaX = new MapArea { X = 604, Y = 590, Width = 8, Height = 8 };
                o.Quiz.Stands.Add(new MapArea { X = 590, Y = 610, Width = 20, Height = 4 });
            }
        };
        await server.InitializeAsync();
        return server;
    }

    private const uint Flower = 9106;

    /// <summary>The hall has the persons of the map's own spawn file, and none of its monsters</summary>
    [Fact]
    public async Task TheHall_HasThePersonsOfTheMap_AndNoneOfItsMonstersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(persons: $"m\t620\t620\t0\t0\t0\t0\t5s\t100\t1\t{Flower}\nm\t750\t750\t0\t0\t0\t0\t5s\t100\t1\t101\n");
        await using var staff = await EnterAsync(server, "Arbitro", ct, staff: true);

        await staff.ChatAsync("/quiz open", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.Opened), ct);

        await server.WaitOnTheTickAsync(() => Service(server).Current!.Hall.Entities.Count > 0, "the person in the hall", ct);
        await server.OnTheTickAsync(() => Service(server).Current!.Hall.Entities.OfType<MonsterEntity>().Select(m => m.Proto.Id).Should().Equal([Flower]));
    }

    /// <summary>A person works by its number: a shop of a person of the map's spawn file does not open in the hall</summary>
    [Fact]
    public async Task AShopOfAPersonInTheHall_DoesNotOpenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(persons: PersonInTheHall);
        var shop = new Shop(server.Services.GetRequiredService<IItemManager>(), server.Services.GetRequiredService<ILogger<QuizTests>>());
        shop.AddItem(TestServer.Sword, 1, 100);
        server.Services.GetRequiredService<GameEventManager>().RegisterNpcClickEvent("shop", Flower, (p, vid) =>
        {
            shop.Open(p, vid);
            return Task.CompletedTask;
        });
        var (staff, bot, npc) = await BesideThePersonInTheHallAsync(server, "Sabio6", ct);
        await using var _s = staff;
        await using var _b = bot;

        await bot.SendAsync(new ClickNpc { Vid = npc }, ct);

        await SaidAsync(bot, Pt(Texts.Quiz.NotHere), ct);
        await server.OnTheTickAsync(() => Of(server, "Sabio6").Shop.Should().BeNull());
    }

    /// <summary>The same for a teleporter: nobody is taken out of the hall by it</summary>
    [Fact]
    public async Task ATeleporterPersonInTheHall_TakesNobodyAwayAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(persons: PersonInTheHall);
        server.Services.GetRequiredService<TeleporterManager>().Set([TeleporterFile.Parse("guide.json", $$"""
            { "id": "guide", "npc": {{Flower}}, "destinations": [
              { "id": "near", "name": { "pt": "Perto", "en": "Near" }, "map": "{{TestServer.MapName}}", "x": 700, "y": 700 } ] }
            """)]);
        var (staff, bot, npc) = await BesideThePersonInTheHallAsync(server, "Sabio7", ct);
        await using var _s = staff;
        await using var _b = bot;

        await bot.SendAsync(new ClickNpc { Vid = npc }, ct);

        await SaidAsync(bot, Pt(Texts.Quiz.NotHere), ct);
        await server.OnTheTickAsync(() => Of(server, "Sabio7").InQuiz.Should().BeTrue());
    }

    private static readonly string PersonInTheHall = $"m\t620\t620\t0\t0\t0\t0\t5s\t100\t1\t{Flower}\n";

    private static async Task<(HeadlessClient Staff, HeadlessClient Bot, uint Npc)> BesideThePersonInTheHallAsync(TestServer server, string name, CancellationToken ct)
    {
        var staff = await EnterAsync(server, "Arbitro", ct, staff: true);
        var bot = await EnterAsync(server, name, ct);
        var keeper = await KeeperAsync(server, name, ct);
        await staff.ChatAsync("/quiz open", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.Opened), ct);
        await GoInAsync(server, bot, name, keeper, Texts.Quiz.Hello, ct);
        await server.WaitOnTheTickAsync(() => Service(server).Current!.Hall.Entities.OfType<MonsterEntity>().Any(), "the person in the hall", ct);
        var npc = await server.ReadAsync(() => Service(server).Current!.Hall.Entities.OfType<MonsterEntity>().Single());
        await server.OnTheTickAsync(() => Of(server, name).Move(npc.PositionX, npc.PositionY));
        return (staff, bot, npc.Vid);
    }

    private static async Task<HeadlessClient> EnterAsync(TestServer server, string name, CancellationToken ct, bool staff = false)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        if (staff) await server.OnTheTickAsync(() => server.Player(name).Groups.Add(PermGroup.OperatorGroup));
        return bot;
    }

    private static Task<ChatOutcoming> SaidAsync(HeadlessClient bot, string line, CancellationToken ct) => bot.WaitForAsync<ChatOutcoming>(m => m.Message == line, Timeout, ct);

    private static async Task<uint> KeeperAsync(TestServer server, string seenBy, CancellationToken ct)
    {
        var npc = server.SpawnMonster(Keeper, TestServer.StartX + 300, TestServer.StartY);
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = server.Player(seenBy).Map?.GetEntity(npc.Vid) is not null);
            return seen;
        }, "the entry person on the map", ct);
        return npc.Vid;
    }

    private static async Task GoInAsync(TestServer server, HeadlessClient bot, string name, uint keeper, Text asked, CancellationToken ct)
    {
        await bot.SendAsync(new ClickNpc { Vid = keeper }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(asked), StringComparison.Ordinal), Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await server.FollowWarpAsync(name.ToLowerInvariant(), bot, name, ct);
    }

    private static void ShouldStandInTheStands(TestServer server, string name)
    {
        var player = Of(server, name);
        var (x, y) = DungeonManager.Corner((Map)player.SpawnedOn!, 0, 0);
        (player.PositionX - x).Should().BeInRange(590 * 100, 610 * 100, name);
        (player.PositionY - y).Should().BeInRange(610 * 100, 614 * 100, name);
    }

    private static PlayerEntity Of(TestServer server, string name) => (PlayerEntity)server.Player(name);

    private static QuizService Service(TestServer server) => server.Services.GetRequiredService<QuizService>();

    // S2-54: who plays the quiz does not turn invisible in its hall
    [Fact]
    public async Task APlayerOfTheQuiz_CannotBeginToWatchAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        await using var staff = await EnterAsync(server, "Arbitro", ct, staff: true);
        await using var bot = await EnterAsync(server, "Sabio9", ct);
        var keeper = await KeeperAsync(server, "Sabio9", ct);
        await staff.ChatAsync("/quiz open", ct);
        await SaidAsync(bot, Pt(Texts.Quiz.Opened), ct);
        await GoInAsync(server, bot, "Sabio9", keeper, Texts.Quiz.Hello, ct);

        await server.OnTheTickAsync(() =>
        {
            var player = Of(server, "Sabio9");
            player.Groups.Add(PermGroup.OperatorGroup);
            Service(server).Plays(player).Should().BeTrue();
            player.ToggleWatching().Should().BeNull();
            player.Invisible.Should().BeFalse();
        });
    }

    [Fact]
    public async Task StaffOpens_PlayersComeIn_LateOnesOnlyWatch_AndTheEndByForceSendsAllHomeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        await using var staff = await EnterAsync(server, "Arbitro", ct, staff: true);
        await using var first = await EnterAsync(server, "Sabio1", ct);
        await using var late = await EnterAsync(server, "Sabio2", ct);
        var keeper = await KeeperAsync(server, "Sabio1", ct);
        var town = Of(server, "Sabio1").Map;

        // a command that does not fit the state gets a line
        await staff.ChatAsync("/quiz close", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.NotOpen), ct);
        await staff.ChatAsync("/quiz open", ct);
        await staff.ChatAsync("/quiz open", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.AlreadyOpen), ct);
        await SaidAsync(first, Pt(Texts.Quiz.Opened), ct);

        await GoInAsync(server, first, "Sabio1", keeper, Texts.Quiz.Hello, ct);
        await server.OnTheTickAsync(() =>
        {
            Of(server, "Sabio1").InQuiz.Should().BeTrue();
            Service(server).Current!.Players.Should().ContainKey(Of(server, "Sabio1").Player.AccountId);
        });
        await first.ChatAsync("/pvp Sabio2", ct);
        await SaidAsync(first, Pt(Texts.Quiz.NotHere), ct);
        await first.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = Of(server, "Sabio1").Vid }, ct);
        await SaidAsync(first, Pt(Texts.Quiz.NotHere), ct);

        await staff.ChatAsync("/quiz close", ct);
        await staff.ChatAsync("/quiz close", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.EntryClosedAlready), ct);
        await GoInAsync(server, late, "Sabio2", keeper, Texts.Quiz.Watch, ct);
        await server.OnTheTickAsync(() => Service(server).Current!.Players.Should().ContainSingle("who comes late only watches"));
        await server.OnTheTickAsync(() => ShouldStandInTheStands(server, "Sabio2"));
        await staff.ChatAsync("/quiz status", ct);
        await SaidAsync(staff, Texts.Quiz.Status.Format(Language.Pt, Pt(Texts.Quiz.EntryIsClosed), 1, 1), ct);

        // who leaves and comes back after the close is out
        await server.OnTheTickAsync(() => Of(server, "Sabio1").LeaveCopy());
        await server.FollowWarpAsync("sabio1", first, "Sabio1", ct);
        await GoInAsync(server, first, "Sabio1", keeper, Texts.Quiz.Watch, ct);
        await server.OnTheTickAsync(() => Service(server).Current!.Players.Should().BeEmpty());
        await server.OnTheTickAsync(() => ShouldStandInTheStands(server, "Sabio1"));

        // two stops at once: one ends it, the other gets a line
        await staff.ChatAsync("/quiz stop", ct);
        await staff.ChatAsync("/quiz stop", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.NotOpen), ct);
        await server.FollowWarpAsync("sabio1", first, "Sabio1", ct);
        await server.FollowWarpAsync("sabio2", late, "Sabio2", ct);
        await server.OnTheTickAsync(() =>
        {
            Of(server, "Sabio1").Map.Should().BeSameAs(town);
            Of(server, "Sabio2").Map.Should().BeSameAs(town);
            Service(server).Current.Should().BeNull();
        });
    }

    [Fact]
    public async Task AFullHallAndStaff_AreNotPlayersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(places: 1);
        await using var staff = await EnterAsync(server, "Arbitro", ct, staff: true);
        await using var other = await EnterAsync(server, "Sabio3", ct);
        var keeper = await KeeperAsync(server, "Arbitro", ct);
        await staff.ChatAsync("/quiz open", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.Opened), ct);

        await GoInAsync(server, staff, "Arbitro", keeper, Texts.Quiz.Hello, ct);
        await server.OnTheTickAsync(() => Service(server).Current!.Players.Should().BeEmpty("staff never take part"));

        await other.SendAsync(new ClickNpc { Vid = keeper }, ct);
        await other.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Quiz.Hello), StringComparison.Ordinal), Timeout, ct);
        await other.AnswerQuestAsync(0, ct);
        await SaidAsync(other, Pt(Texts.Quiz.Full), ct);
    }

    [Fact]
    public async Task InTheHall_NothingLeavesTheBagOrMoves_AndNobodyFishesOrDigsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        await using var staff = await EnterAsync(server, "Arbitro", ct, staff: true);
        await using var bot = await EnterAsync(server, "Sabio4", ct);
        await using var other = await EnterAsync(server, "Sabio5", ct);
        var keeper = await KeeperAsync(server, "Sabio4", ct);
        var sword = await server.GiveItemAsync(Of(server, "Sabio4"), TestServer.Sword);
        await staff.ChatAsync("/quiz open", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.Opened), ct);
        await GoInAsync(server, bot, "Sabio4", keeper, Texts.Quiz.Hello, ct);
        await GoInAsync(server, other, "Sabio5", keeper, Texts.Quiz.Hello, ct);
        var before = await BagAsync(server, "Sabio4");
        var (window, cell) = await server.ReadAsync(() => (sword.Window, (ushort)sword.Position));
        uint target = 0;
        await server.OnTheTickAsync(() => target = Of(server, "Sabio5").Vid);
        var vein = server.SpawnMonster(Keeper, TestServer.StartX, TestServer.StartY);

        var tried = new (string Name, Func<Task> Try)[]
        {
            ("drop", () => bot.SendAsync(new ItemDrop { Window = window, Position = cell, Count = 1 }, ct)),
            ("give", () => bot.SendAsync(new ItemGive { TargetVid = target, Window = window, Position = cell, Count = 1 }, ct)),
            ("destroy", () => bot.SendAsync(new ItemDestroy { Window = window, Position = cell }, ct)),
            ("move", () => bot.SendAsync(new ItemMove { FromWindow = window, FromPosition = cell, ToWindow = window, ToPosition = 30, Count = 1 }, ct)),
            ("sort", () => bot.ChatAsync("/sort_bag", ct)),
            ("use", () => bot.SendAsync(new ItemUse { Window = window, Position = cell }, ct)),
            ("use on an item", () => bot.SendAsync(new ItemUseToItem { SourceWindow = window, SourcePosition = cell, TargetWindow = window, TargetPosition = 30 }, ct)),
            ("skill", () => bot.SendAsync(new PlayerUseSkill { SkillId = 1, TargetVid = (int)target }, ct)),
            ("duel", () => bot.ChatAsync("/pvp Sabio5", ct)),
            ("trade", () => bot.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = target }, ct)),
            ("storage", () => server.OnTheTickAsync(() => Of(server, "Sabio4").Storage.Open(Of(server, "Sabio4"), Of(server, "Sabio4")))),
            ("private shop", () => bot.SendAsync(new MyShopBuild
            {
                Sign = "Loja", Items = [new MyShopItem { ItemId = sword.ItemId, Count = 1, Window = window, Position = cell, Price = 300 }]
            }, ct)),
            ("market sell", () => bot.ChatAsync($"/market_sell {cell} 100000 1", ct)),
            ("market sales", () => bot.ChatAsync("/market_sales", ct)),
            ("market withdraw", () => bot.ChatAsync("/market_withdraw 1", ct)),
            ("fishing", () => bot.SendAsync(new FishingAction(), ct)),
            ("mining", () => server.OnTheTickAsync(() => server.Services.GetRequiredService<MiningService>()
                .Click(Of(server, "Sabio4"), vein))),
        };
        foreach (var (name, attempt) in tried)
        {
            await attempt();
            var told = await SaidAsync(bot, Pt(Texts.Quiz.NotHere), ct);
            told.Should().NotBeNull(name);
        }

        // the storage was never opened, so nothing goes into it; the market's window is told that it failed
        await bot.SendAsync(new SafeboxCheckin { StoragePosition = 1, Window = window, Position = cell }, ct);
        var listed = await bot.MarketActAsync(new MarketAct { Kind = (byte)MarketActKind.Sell, Cell = cell, Price = 100_000, Days = 1 }, ct);
        listed.Ok.Should().Be(0);

        // a push gets no line: the other one stays where he was
        (int, int) stood = default;
        await server.OnTheTickAsync(() => stood = (Of(server, "Sabio5").PositionX, Of(server, "Sabio5").PositionY));
        await bot.SendAsync(new SyncPosition { Data = [.. BitConverter.GetBytes(target), .. BitConverter.GetBytes(stood.Item1 + 200), .. BitConverter.GetBytes(stood.Item2)] }, ct);
        await bot.ChatAsync("/sort_bag", ct); // answered after the push was read
        await SaidAsync(bot, Pt(Texts.Quiz.NotHere), ct);
        await server.OnTheTickAsync(() => (Of(server, "Sabio5").PositionX, Of(server, "Sabio5").PositionY).Should().Be(stood));

        (await BagAsync(server, "Sabio4")).Should().Equal(before);
    }

    [Fact]
    public async Task AWayHomeThatFails_LeadsToTheStartOfTheKingdomAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync();
        await using var staff = await EnterAsync(server, "Arbitro", ct, staff: true);
        await using var bot = await EnterAsync(server, "Sabio6", ct);
        var keeper = await KeeperAsync(server, "Sabio6", ct);
        await staff.ChatAsync("/quiz open", ct);
        await SaidAsync(staff, Pt(Texts.Quiz.Opened), ct);
        await GoInAsync(server, bot, "Sabio6", keeper, Texts.Quiz.Hello, ct);
        // the way back leads to where no map is, so the warp there is refused
        await server.OnTheTickAsync(() =>
        {
            var place = Of(server, "Sabio6").CopyPlace!;
            place.GetType().GetField("<Exit>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(place, (1, 1));
        });

        await staff.ChatAsync("/quiz stop", ct);

        await server.FollowWarpAsync("sabio6", bot, "Sabio6", ct);
        await server.OnTheTickAsync(() =>
        {
            var player = Of(server, "Sabio6");
            var home = server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Empire[player.Empire];
            (player.PositionX, player.PositionY).Should().Be(((int)home.X, (int)home.Y));
        });
    }

    private static async Task<List<(uint, byte, long, WindowType)>> BagAsync(TestServer server, string name)
    {
        List<(uint, byte, long, WindowType)> bag = [];
        await server.OnTheTickAsync(() => bag = Of(server, name).Inventory.Items.Select(i => (i.ItemId, i.Count, (long)i.Position, i.Window)).Order().ToList());
        return bag;
    }
}

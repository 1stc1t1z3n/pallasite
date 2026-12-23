using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Core.Models;
using Pallasite.API.Packets.Quest;
using Pallasite.API.Game.World;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Horse piece 8: the first horse. The test of the Stable Boy, his own kills only, the price at the order, the seal a day later</summary>
public sealed class HorseFirstTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private const uint Boy = 20349;

    private sealed class Scene(TestServer server, HeadlessClient bot, PlayerEntity p, MonsterEntity boy, CancellationToken ct) : IAsyncDisposable
    {
        public PlayerEntity P => p;

        public ValueTask DisposeAsync() => bot.DisposeAsync();

        public async Task ClickAsync(byte answer)
        {
            await bot.SendAsync(new ClickNpc { Vid = boy.Vid }, ct);
            await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("[QUESTION", StringComparison.Ordinal), Timeout, ct);
            await bot.SendAsync(new QuestAnswer { Answer = answer }, ct);
        }

        public Task<ChatOutcoming> SaidAsync(Text text, params object[] args) =>
            bot.WaitForAsync<ChatOutcoming>(m => m.Message == text.Format(Language.Pt, args), Timeout, ct);

        public async Task KillOneAsync()
        {
            var dog = server.SpawnMonster(TestServer.WildDog, p.PositionX, p.PositionY + 80);
            await server.OnTheTickAsync(() =>
            {
                dog.Health = 1;
                p.Health = p.GetPoint(EPoint.MAX_HP);
            });
            await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);
            await TestServer.KillAsync(bot, p, dog, ct, (int)dog.Proto.Hp - 1);
        }

        public Task SetFlagAsync(string flag, int value) => server.OnTheTickAsync(() =>
            p.Quests.Values.OfType<Pallasite.Game.Quest.Quest>().Single(q => q.State.QuestId == "horse").State.SetFlag(flag, value));
    }

    private static async Task<(TestServer Server, Scene Scene)> StartAsync(string account, CancellationToken ct)
    {
        var server = new TestServer
        {
            Npcs = [Boy],
            GameSettings = o => (o.Horse.FirstTestMonster, o.Horse.FirstTestKills, o.Horse.FirstPrice) = (TestServer.WildDog, 3, 1_000),
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync(account, account, ct);
        var p = (PlayerEntity)server.Player(account);
        await server.OnTheTickAsync(() =>
        {
            p.Player.Level = 30;
            p.SetPoint(EPoint.GOLD, 5_000);
        });
        var boy = server.SpawnGuard(TestServer.WildDog, p.PositionX + 100, p.PositionY, Boy);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == boy.Vid, Timeout, ct);
        return (server, new Scene(server, bot, p, boy, ct));
    }

    [Fact]
    public async Task TheFirstHorse_TestOwnKillsOnly_ThePriceAtTheOrder_TheSealADayLaterAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("First1", ct);
        await using var _s = server;
        await using var _b = s;
        var p = s.P;

        var started = s.SaidAsync(Texts.Horse.TestStarted, 3, 30);
        await s.ClickAsync(1);
        await started;

        // a friend's kill (a party's) is not his own: it does not count
        await server.OnTheTickAsync(() => p.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.Kill, TestServer.WildDog, Own: false)));
        var one = s.SaidAsync(Texts.Horse.TestProgress, 1, 3);
        await s.KillOneAsync();
        await one; // the friend's kill left it at 1, not 2
        await s.KillOneAsync();
        var passed = s.SaidAsync(Texts.Horse.TestPassed);
        await s.KillOneAsync();
        await passed;

        // the order takes the price once and starts the day
        var paid = s.SaidAsync(Texts.Horse.TestPaid, 24);
        await s.ClickAsync(1);
        await paid;
        p.Player.Gold.Should().Be(4_000u);
        var wait = s.SaidAsync(Texts.Horse.SealWait, 24);
        await s.ClickAsync(1);
        await wait;
        p.Inventory.Items.Should().NotContain(i => i.ItemId == HorseRules.SealOf(1));

        // a day later: the seal and the horse
        await s.SetFlagAsync("ready", 1);
        var given = s.SaidAsync(Texts.Horse.SealGiven);
        await s.ClickAsync(1);
        await given;
        p.Inventory.Items.Should().Contain(i => i.ItemId == HorseRules.SealOf(1));
        p.Player.HorseLevel.Should().Be(1);
        p.Player.Gold.Should().Be(4_000u, "no second charge");
    }

    [Fact]
    public async Task ATestPassedInTime_StaysPassed_WhoeverSpeaksAfterTheClockAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("First5", ct);
        await using var _s = server;
        await using var _b = s;
        var started = s.SaidAsync(Texts.Horse.TestStarted, 3, 30);
        await s.ClickAsync(1);
        await started;
        for (var i = 0; i < 3; i++) await s.KillOneAsync();

        await s.SetFlagAsync("until", 1); // the 30 minutes ended after the last kill
        var paid = s.SaidAsync(Texts.Horse.TestPaid, 24);
        await s.ClickAsync(1);
        await paid;
        s.P.Player.Gold.Should().Be(4_000u);
    }

    [Fact]
    public async Task AHorseGotAnotherWayInTheDay_KeepsItsLevel_AndTheSealTheYangGoBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("First6", ct);
        await using var _s = server;
        await using var _b = s;
        var p = s.P;
        var started = s.SaidAsync(Texts.Horse.TestStarted, 3, 30);
        await s.ClickAsync(1);
        await started;
        for (var i = 0; i < 3; i++) await s.KillOneAsync();
        var paid = s.SaidAsync(Texts.Horse.TestPaid, 24);
        await s.ClickAsync(1);
        await paid;
        await s.SetFlagAsync("ready", 1);
        await s.SetFlagAsync("paid", 700); // what was paid, not what the option says now
        await server.OnTheTickAsync(() => p.GiveHorse(25));

        var told = s.SaidAsync(Texts.Horse.SealHasHorse, 700);
        await s.ClickAsync(0); // with a horse there is no hire: the seal is the first answer
        await told;

        p.Player.HorseLevel.Should().Be(25, "the better horse is not reset to 1");
        p.Player.Gold.Should().Be(4_700u, "the amount paid is back");
        p.Inventory.Items.Should().NotContain(i => i.ItemId == HorseRules.SealOf(1));
    }

    [Fact]
    public async Task AKillAfterTheTimeWasPassed_TakesNothingBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("First7", ct);
        await using var _s = server;
        await using var _b = s;
        var started = s.SaidAsync(Texts.Horse.TestStarted, 3, 30);
        await s.ClickAsync(1);
        await started;
        for (var i = 0; i < 3; i++) await s.KillOneAsync();

        await s.SetFlagAsync("until", 1);
        await s.KillOneAsync(); // one more, after the clock: the test is still passed
        var paid = s.SaidAsync(Texts.Horse.TestPaid, 24);
        await s.ClickAsync(1);
        await paid;
    }

    [Fact]
    public async Task AtTheYangLimit_TheRefundWaits_NothingIsLostAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("First8", ct);
        await using var _s = server;
        await using var _b = s;
        var p = s.P;
        var started = s.SaidAsync(Texts.Horse.TestStarted, 3, 30);
        await s.ClickAsync(1);
        await started;
        for (var i = 0; i < 3; i++) await s.KillOneAsync();
        var paid = s.SaidAsync(Texts.Horse.TestPaid, 24);
        await s.ClickAsync(1);
        await paid;
        await s.SetFlagAsync("ready", 1);
        await server.OnTheTickAsync(() =>
        {
            p.GiveHorse(25);
            p.SetPoint(EPoint.GOLD, 1_999_999_500);
        });

        var full = s.SaidAsync(Texts.Horse.SealYangFull, 1_000);
        await s.ClickAsync(0);
        await full;

        p.Player.Gold.Should().Be(1_999_999_500u, "nothing was added over the limit");
        await server.OnTheTickAsync(() => p.SetPoint(EPoint.GOLD, 4_000));
        var back = s.SaidAsync(Texts.Horse.SealHasHorse, 1_000);
        await s.ClickAsync(0);
        await back;
        p.Player.Gold.Should().Be(5_000u, "and it comes when he holds less");
    }

    [Fact]
    public async Task OneKillShort_TheOrderTakesNothing_Async()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("First2", ct);
        await using var _s = server;
        await using var _b = s;
        var started = s.SaidAsync(Texts.Horse.TestStarted, 3, 30);
        await s.ClickAsync(1);
        await started;
        await s.KillOneAsync();
        await s.KillOneAsync();
        var progress = s.SaidAsync(Texts.Horse.TestProgress, 2, 3);
        await s.ClickAsync(1); // asking the order with 2 of 3: only the count
        await progress;
        s.P.Player.Gold.Should().Be(5_000u);
        s.P.Player.HorseLevel.Should().Be(0);
    }

    [Fact]
    public async Task ATestThatRanOut_ResetsWithAWord_AndStartsAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("First3", ct);
        await using var _s = server;
        await using var _b = s;
        var started = s.SaidAsync(Texts.Horse.TestStarted, 3, 30);
        await s.ClickAsync(1);
        await started;
        await s.KillOneAsync();

        await s.SetFlagAsync("until", 1); // the time ran out long ago
        var failed = s.SaidAsync(Texts.Horse.TestFailed);
        await s.KillOneAsync();
        await failed;

        var again = s.SaidAsync(Texts.Horse.TestStarted, 3, 30);
        await s.ClickAsync(1); // offered again, from zero
        await again;
        var one = s.SaidAsync(Texts.Horse.TestProgress, 1, 3);
        await s.KillOneAsync();
        await one;
    }

    [Fact]
    public async Task AFullBag_LosesNoSeal_ItWaitsAtTheStableBoyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("First4", ct);
        await using var _s = server;
        await using var _b = s;
        var p = s.P;
        var started = s.SaidAsync(Texts.Horse.TestStarted, 3, 30);
        await s.ClickAsync(1);
        await started;
        for (var i = 0; i < 3; i++) await s.KillOneAsync();
        var paid = s.SaidAsync(Texts.Horse.TestPaid, 24);
        await s.ClickAsync(1);
        await paid;
        await s.SetFlagAsync("ready", 1);

        await server.OnTheTickAsync(async () =>
        {
            using var move = MoveScope.Begin(MoveReason.GmCommand);
            for (var n = 0; n < 1_000; n++)
            {
                if (!await p.Inventory.PlaceItemAsync(new ItemInstance { ItemId = TestServer.RedPotion, Count = 1, PlayerId = p.Player.Id })) break;
            }
        });

        var noRoom = s.SaidAsync(Texts.Horse.SealNoRoom);
        await s.ClickAsync(1);
        await noRoom;
        p.Inventory.Items.Should().NotContain(i => i.ItemId == HorseRules.SealOf(1));
        p.Player.HorseLevel.Should().Be(0);

        await server.OnTheTickAsync(() => p.Inventory.Items.Where(i => i.ItemId == TestServer.RedPotion).ToList().ForEach(i => p.Inventory.RemoveItem(i)));
        var given = s.SaidAsync(Texts.Horse.SealGiven);
        await s.ClickAsync(1);
        await given;
        p.Inventory.Items.Should().ContainSingle(i => i.ItemId == HorseRules.SealOf(1));
    }
}

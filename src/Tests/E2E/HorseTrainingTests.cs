using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Horse;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The horse's levels: a ride and a hunt of the normal steps, the 50 % roll, a failed test, and the big test of the level 11</summary>
public sealed class HorseTrainingTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private const uint Boy = 20349;

    private sealed class Scene(TestServer server, HeadlessClient bot, PlayerEntity p, MonsterEntity boy, CancellationToken ct) : IAsyncDisposable
    {
        public PlayerEntity P => p;

        /// <summary>After a warp: the character is a new entity</summary>
        public void Rebind(PlayerEntity next) => p = next;
        public TestServer Server => server;
        public ValueTask DisposeAsync() => bot.DisposeAsync();

        public async Task ClickAsync(byte answer)
        {
            if (Math.Abs(p.PositionX - boy.PositionX) > 500 || Math.Abs(p.PositionY - boy.PositionY) > 500)
                await server.OnTheTickAsync(() => p.Move(boy.PositionX - 100, boy.PositionY)); // back from the ride: the server puts him by the Stable Boy
            await bot.SendAsync(new ClickNpc { Vid = boy.Vid }, ct);
            await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("[QUESTION", StringComparison.Ordinal), Timeout, ct);
            await bot.SendAsync(new QuestAnswer { Answer = answer }, ct);
        }

        public Task<ChatOutcoming> SaidAsync(Text text, params object[] args) => SaidWithinAsync(Timeout, text, args);

        public Task<ChatOutcoming> SaidWithinAsync(TimeSpan within, Text text, params object[] args) =>
            bot.WaitForAsync<ChatOutcoming>(m => m.Message == text.Format(Language.Pt, args), within, ct);

        public Pallasite.Game.Quest.Quest Quest => p.Quests.Values.OfType<Pallasite.Game.Quest.Quest>().Single(q => q.State.QuestId == "horse_training");

        public Task SetFlagAsync(string flag, int value) => server.OnTheTickAsync(() => Quest.State.SetFlag(flag, value));

        public Task<T> WaitForAsync<T>(Func<T, bool> match) where T : class => bot.WaitForAsync(match, Timeout, ct);

        public bool Has(uint item) => p.Inventory.Items.ToArray().Any(i => i.ItemId == item);

        public int Flag(string flag) => Quest.State.GetFlag(flag);

        public async Task<bool> UntilAsync(Func<bool> condition)
        {
            for (var i = 0; i < 100; i++)
            {
                if (await server.ReadAsync(condition)) return true;
                await Task.Delay(100, ct);
            }

            return false;
        }

        public async Task MountAsync()
        {
            await Task.Delay(2200, ct); // two seconds between getting on and off
            await server.OnTheTickAsync(() => p.GetOnHorse(anywhere: true));
        }

        public async Task GoToAsync(int x, int y)
        {
            // the server puts him a step short of the place (a walk of thousands of units is not what is tested), then the client's own step goes in:
            // only the validated step of a client counts as arriving
            await server.OnTheTickAsync(() => p.PlaceAt(x - 150, y, notify: false));
            await bot.MoveToAsync(x, y, ct);
            await bot.SyncAsync(ct);
        }

        /// <summary>The roll of the quest and the hours of its waits: the draw always gives <paramref name="roll"/> to a d100 and the lowest to the rest</summary>
        public Task RollAsync(int roll) => server.OnTheTickAsync(() => p.RollInclusive = (min, max) => max == 100 && min == 1 ? roll : min);

        public HeadlessClient Bot => bot;

        public async Task KillOneAsync(uint monster = TestServer.WildDog)
        {
            var dog = server.SpawnMonster(monster, p.PositionX, p.PositionY + 80);
            await server.OnTheTickAsync(() =>
            {
                dog.Health = 1;
                p.Health = p.GetPoint(EPoint.MAX_HP);
            });
            await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);
            await TestServer.KillAsync(bot, p, dog, ct, (int)dog.Proto.Hp - 1);
        }
    }

#pragma warning disable CA2000 // the caller owns the server it gets back
    private static async Task<(TestServer Server, Scene Scene)> StartAsync(string account, Func<(int X, int Y), HorseTestsFile> makeFile, byte horse, Action<GameOptions>? settings = null, CancellationToken ct = default)
    {
        var server = new TestServer
        {
            Npcs = [Boy],
            MoreMaps = ["metin2_map_base 0 0 4 4"], // somewhere to warp to
            GameSettings = o =>
            {
                o.Quests.Off = ["stable"]; // the ticket and the revival are not under test: one quest at the Stable Boy, no menu
                o.Horse.MedalItem = TestServer.HorseMedal;
                settings?.Invoke(o);
            },
        };
        await server.InitializeAsync();
        var (probe, _) = await server.EnterGameAsync(account + "p", account + "p", ct); // where a new character stands: the places of the file are put around it
        await using var _probe = probe;
        var here = server.Player(account + "p");
        server.Services.GetRequiredService<HorseTestsService>().Set(makeFile((here.PositionX, here.PositionY))); // before he enters: his quest asks the file when it starts
        var (bot, _) = await server.EnterGameAsync(account, account, ct);
        var p = (PlayerEntity)server.Player(account);
        await server.OnTheTickAsync(() =>
        {
            p.Player.Level = 60;
            p.SetPoint(EPoint.GOLD, 5_000_000);
            p.GiveHorse(horse);
        });
        var boy = server.SpawnGuard(TestServer.WildDog, p.PositionX + 100, p.PositionY, Boy);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == boy.Vid, Timeout, ct);
        return (server, new Scene(server, bot, p, boy, ct));
    }
#pragma warning restore CA2000

    [Fact]
    public async Task ARide_MedalLookedAtNotTaken_DismountFails_OutOfOrderDoesNotCount_TheRollPaysOrClearsTheWaitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train1", at => new HorseTestsFile
        {
            Rides = [new() { Levels = [2], Map = TestServer.MapName, Ordered = true, Radius = 300, Points = [new() { X = at.X + 2000, Y = at.Y }, new() { X = at.X + 2600, Y = at.Y }] }],
        }, 1, ct: ct);
        await using var _s = server;
        await using var _b = s;
        var (x0, y0) = (s.P.PositionX, s.P.PositionY);

        // no medal, then not riding: refused, nothing starts
        var noRide = s.SaidAsync(Texts.Horse.TrainNeedRide);
        await s.ClickAsync(0);
        await noRide;
        await s.MountAsync();
        var noMedal = s.SaidAsync(Texts.Horse.TrainNeedMedal);
        await s.ClickAsync(0);
        await noMedal;
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        var started = s.SaidAsync(Texts.Horse.TrainRideStarted, 2);
        await s.ClickAsync(0);
        await started;
        s.Quest.State.Name.Should().Be("ride");
        s.P.Inventory.Items.Should().Contain(i => i.ItemId == TestServer.HorseMedal, "the medal is looked at, not taken");
        var wait = s.Flag("wait");
        wait.Should().BeGreaterThan(0, "the next wait starts at once");

        // getting off fails the test: the medal and the wait stay
        await server.OnTheTickAsync(() => s.P.GetOffHorse());
        (await s.UntilAsync(() => string.IsNullOrEmpty(s.Quest.State.Name))).Should().BeTrue();
        s.Flag("wait").Should().Be(wait);
        s.P.Inventory.Items.Should().Contain(i => i.ItemId == TestServer.HorseMedal);
        await s.MountAsync();
        var waits = s.SaidAsync(Texts.Horse.TrainWait, (wait - (int)(s.P.UtcNow - new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)).TotalSeconds + 3599) / 3600);
        await s.ClickAsync(0);
        await waits;

        // the wait is over: again; the second point first does not count, then in order
        await s.SetFlagAsync("wait", 0);
        await s.RollAsync(100); // a lost roll later
        await s.ClickAsync(0);
        (await s.UntilAsync(() => s.Quest.State.Name == "ride")).Should().BeTrue();
        await s.GoToAsync(x0 + 2600, y0);
        s.Flag("got").Should().Be(0);
        await s.GoToAsync(x0 + 2000, y0);
        (await s.UntilAsync(() => s.Flag("got") == 1)).Should().BeTrue();
        await s.GoToAsync(x0 + 2600, y0);
        (await s.UntilAsync(() => s.Quest.State.Name == "back")).Should().BeTrue();

        // a lost roll: nothing is taken, the wait is cleared, the level stays
        await s.ClickAsync(0);
        (await s.UntilAsync(() => string.IsNullOrEmpty(s.Quest.State.Name))).Should().BeTrue();
        s.Flag("wait").Should().Be(0);
        s.P.Player.HorseLevel.Should().Be(1);
        s.P.Inventory.Items.Should().Contain(i => i.ItemId == TestServer.HorseMedal);

        // a won roll: the medal is taken and the horse has level 2; the new wait stays
        await s.RollAsync(1);
        await s.MountAsync();
        await s.ClickAsync(0);
        (await s.UntilAsync(() => s.Quest.State.Name == "ride")).Should().BeTrue();
        await s.GoToAsync(x0 + 2000, y0);
        await s.GoToAsync(x0 + 2600, y0);
        (await s.UntilAsync(() => s.Quest.State.Name == "back")).Should().BeTrue();
        await s.ClickAsync(0);
        (await s.UntilAsync(() => s.P.Player.HorseLevel == 2 && !s.Has(TestServer.HorseMedal))).Should().BeTrue(); // the level is in the unit, the medal goes after its commit
        s.P.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.HorseMedal);
        s.Flag("wait").Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task ARide_EndsWhenTheServerPlacesHim_AndALogoutInARideKeepsTheWaitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train5", at => new HorseTestsFile
        {
            Rides = [new() { Levels = [2], Map = TestServer.MapName, Ordered = false, Radius = 300, Points = [new() { X = at.X + 2000, Y = at.Y }] }],
        }, 1, ct: ct);
        await using var _s = server;
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        await s.MountAsync();
        var started = s.SaidAsync(Texts.Horse.TrainRideStarted, 1);
        await s.ClickAsync(0);
        await started;
        var wait = s.Flag("wait");

        // a place counts only when ridden to: a move of the server's ends the test like getting off, and the wait stays
        var moved = s.SaidAsync(Texts.Horse.TrainMoved);
        await server.OnTheTickAsync(() => s.P.Move(s.P.PositionX + 40, s.P.PositionY));
        await moved;
        s.Quest.State.Name.Should().BeEmpty();
        s.Flag("wait").Should().Be(wait);

        // a logout in a ride: the wait is still there at the next login
        await s.SetFlagAsync("wait", 0);
        started = s.SaidAsync(Texts.Horse.TrainRideStarted, 1);
        await s.ClickAsync(0);
        await started;
        wait = s.Flag("wait");
        wait.Should().BeGreaterThan(0);
        await s.DisposeAsync();
        (await s.UntilAsync(() => s.P.LeftTheGame)).Should().BeTrue();
        var (again, _) = await server.EnterGameAsync("Train5", "Train5", ct);
        await using var _again = again;
        var back = (PlayerEntity)server.Player("Train5");
        var quest = back.Quests.Values.OfType<Pallasite.Game.Quest.Quest>().Single(q => q.State.QuestId == "horse_training");
        quest.State.Name.Should().BeEmpty();
        quest.State.GetFlag("wait").Should().Be(wait, "a new ride cannot start at once");
    }

    [Fact]
    public async Task ARide_APlaceReachedByAPushDoesNotCount_ButRidingIntoItDoesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train6", at => new HorseTestsFile
        {
            Rides = [new() { Levels = [2], Map = TestServer.MapName, Ordered = false, Radius = 300, Points = [new() { X = at.X + 2000, Y = at.Y }] }],
        }, 1, ct: ct);
        await using var _s = server;
        await using var _b = s;
        var (x0, y0) = (s.P.PositionX, s.P.PositionY);
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        await s.MountAsync();
        var started = s.SaidAsync(Texts.Horse.TrainRideStarted, 1);
        var arrow = s.WaitForAsync<TargetUpdate>(t => t.X == x0 + 2000 && t.Y == y0); // an arrow to the place, with the packets the quests already use
        await s.ClickAsync(0);
        await started;
        await arrow;

        await server.OnTheTickAsync(() => s.P.PushTo(x0 + 2000, y0)); // a monster's blow, a sync: into the circle
        await s.GoToAsync(x0 + 2010, y0); // his own step inside it
        s.Flag("got").Should().Be(0);
        s.Quest.State.Name.Should().Be("ride");

        await s.GoToAsync(x0 + 2700, y0); // out of it
        await s.GoToAsync(x0 + 2000, y0); // and into it again
        (await s.UntilAsync(() => s.Quest.State.Name == "back")).Should().BeTrue();
    }

    [Fact]
    public async Task ARide_IsDrawnOnlyAmongTheRidesOfTheMapHeStandsOn_AndWithNoneThereHeIsToldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train7", at => new HorseTestsFile
        {
            Rides =
            [
                new() { Levels = [2, 3], Map = "metin2_map_elsewhere", Radius = 300, Points = [new() { X = 1000, Y = 1000 }] },
                new() { Levels = [2], Map = TestServer.MapName, Radius = 300, Points = [new() { X = at.X + 2000, Y = at.Y }, new() { X = at.X + 2600, Y = at.Y }] },
            ],
        }, 1, ct: ct);
        await using var _s = server;
        await using var _b = s;
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        await s.RollAsync(1); // the draw takes the first of those it has
        await s.MountAsync();
        var started = s.SaidAsync(Texts.Horse.TrainRideStarted, 2);
        await s.ClickAsync(0);
        await started;
        s.Flag("route").Should().Be(2, "the ride of this map, not the one of another");

        // level 3 has a ride only on another map: he is told, and nothing starts or is taken
        await server.OnTheTickAsync(() =>
        {
            s.Quest.State.SetName("");
            s.Quest.State.SetFlag("wait", 0);
            s.P.SetHorseData(2);
        });
        var none = s.SaidAsync(Texts.Horse.TrainNoRideHere);
        await s.ClickAsync(0);
        await none;
        s.Quest.State.Name.Should().BeEmpty();
        s.Flag("wait").Should().Be(0);
        (await s.Server.ReadAsync(() => s.Has(TestServer.HorseMedal))).Should().BeTrue();
    }

    [Fact]
    public async Task AHunt_GoesOnOverAMapChange_HeArrivesInTheSaddle_AndALogoutStillFailsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train8", _ => new HorseTestsFile { Hunts = [new() { Level = 12, Monster = TestServer.WildDog, Count = 3 }] }, 11, ct: ct);
        await using var _s = server;
        await using var _b = s;
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        await s.MountAsync();
        await s.ClickAsync(0);
        (await s.UntilAsync(() => s.Quest.State.Name == "hunt")).Should().BeTrue();
        await s.KillOneAsync();
        (await s.UntilAsync(() => s.Flag("kills") == 1)).Should().BeTrue();

        await server.OnTheTickAsync(() => s.P.Teleport(50_000, 60_000));
        await server.FollowWarpAsync("Train8", s.Bot, "Train8", ct);
        s.Rebind((PlayerEntity)server.Player("Train8"));

        (await s.UntilAsync(() => s.P.MountVnum != 0)).Should().BeTrue("a map change does not take the rider off");
        s.Quest.State.Name.Should().Be("hunt");
        s.Flag("kills").Should().Be(1);
        await s.KillOneAsync();
        (await s.UntilAsync(() => s.Flag("kills") == 2)).Should().BeTrue();

        // on foot a kill never counts, whatever left the hunt open
        await server.OnTheTickAsync(() =>
        {
            var quest = s.Quest;
            var (kills, need, monster) = (quest.State.GetFlag("kills"), quest.State.GetFlag("need"), quest.State.GetFlag("monster"));
            s.P.GetOffHorse();
            (quest.State.GetFlag("kills"), quest.State.GetFlag("need")).Should().Be((0, 0), "getting off still fails it");
            quest.State.SetFlag("monster", monster);
            quest.State.SetFlag("need", need);
            quest.State.SetFlag("kills", kills);
            quest.State.SetName("hunt");
        });
        await s.KillOneAsync();
        s.Flag("kills").Should().Be(2);

        // a logout in the saddle is no map change: it fails as before, and he arrives on foot
        await s.MountAsync();
        await s.DisposeAsync();
        (await s.UntilAsync(() => s.P.LeftTheGame)).Should().BeTrue();
        var (again, _) = await server.EnterGameAsync("Train8", "Train8", ct);
        await using var _again = again;
        var back = (PlayerEntity)server.Player("Train8");
        back.MountVnum.Should().Be(0u);
        back.Quests.Values.OfType<Pallasite.Game.Quest.Quest>().Single(q => q.State.QuestId == "horse_training").State.Name.Should().BeEmpty();
    }

    [Fact]
    public async Task AWarpThatNeverCompletes_IsNoArrival_TheNextLoginIsOnFootAndTheHuntIsOverAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train9", _ => new HorseTestsFile { Hunts = [new() { Level = 12, Monster = TestServer.WildDog, Count = 3 }] }, 11, ct: ct);
        await using var _s = server;
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        await s.MountAsync();
        await s.ClickAsync(0);
        (await s.UntilAsync(() => s.Quest.State.Name == "hunt")).Should().BeTrue();

        // the Warp reaches the client, which goes away instead of following it
        var warp = s.WaitForAsync<Warp>(_ => true);
        await server.OnTheTickAsync(() => s.P.Teleport(50_000, 60_000));
        await warp;
        var account = s.P.Connection.AccountId!.Value;
        await s.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("Train9", ct);
        // the account stays taken for the core the Warp named until its time is out; that time passes here
        await server.Services.GetRequiredService<Pallasite.API.ICacheManager>().Shared.DelAsync($"account:token:{account}");

        var (again, _) = await server.EnterGameAsync("Train9", "Train9", ct);
        await using var _again = again;
        var back = (PlayerEntity)server.Player("Train9");
        await server.OnTheTickAsync(() =>
        {
            back.MountVnum.Should().Be(0u, "a login is on foot");
            back.Quests.Values.OfType<Pallasite.Game.Quest.Quest>().Single(q => q.State.QuestId == "horse_training").State.Name.Should().BeEmpty("the hunt is over, as at a logout");
        });
    }

    [Fact]
    public async Task AHunt_CountsHisOwnKillsInTheSaddle_AndLevel20ClearsTheWaitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train2", _ => new HorseTestsFile { Hunts = [new() { Level = 20, Monster = TestServer.WildDog, Count = 2 }] }, 19, ct: ct);
        await using var _s = server;
        await using var _b = s;
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        await s.RollAsync(1);
        await s.MountAsync();
        await s.ClickAsync(0);
        (await s.UntilAsync(() => s.Quest.State.Name == "hunt")).Should().BeTrue();
        await server.OnTheTickAsync(() => s.P.RaiseQuestEvent(new Pallasite.Game.Quest.QuestEventArgs(Pallasite.Game.Quest.QuestEventKind.Kill, TestServer.WildDog, Own: false)));
        s.Flag("kills").Should().Be(0, "a friend's kill is not his own");
        await s.KillOneAsync();
        await s.KillOneAsync();
        (await s.UntilAsync(() => s.Quest.State.Name == "back")).Should().BeTrue();
        await s.ClickAsync(0);
        (await s.UntilAsync(() => s.P.Player.HorseLevel == 20)).Should().BeTrue();
        s.Flag("wait").Should().Be(0, "at the levels 10 and 20 the wait is cleared");
    }

    [Fact]
    public async Task TheBigTest_TakesTheMedalAtTheStart_CountsKills_ReportsWaitsThenPaysAndGivesTheBookAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train3", _ => new HorseTestsFile { Tests = [new() { Level = 11, Monsters = [TestServer.WildDog], Count = 2, Minutes = 30, Price = 1_000, RiderLevel = 35 }] }, 10, ct: ct);
        await using var _s = server;
        await using var _b = s;
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        var noPicture = s.SaidAsync(Texts.Horse.TrainNeedItem, TestServer.HorseSeal);
        await s.ClickAsync(0);
        await noPicture;
        await server.GiveItemAsync(s.P, TestServer.HorseSeal); // the Picture
        await s.RollAsync(1);
        await s.ClickAsync(0);
        // the state is set inside the write unit; the medal, held meanwhile, leaves the bag after its commit
        (await s.UntilAsync(() => s.Quest.State.Name == "big" && !s.Has(TestServer.HorseMedal))).Should().BeTrue();
        s.P.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.HorseMedal, "the big test takes the medal at its start");
        await s.KillOneAsync();
        await s.KillOneAsync();
        (await s.UntilAsync(() => s.Quest.State.Name == "bigdone")).Should().BeTrue();
        await s.ClickAsync(0);
        (await s.UntilAsync(() => s.Quest.State.Name == "bigwait")).Should().BeTrue();
        s.Flag("ready").Should().BeGreaterThan(s.Flag("until") - 31 * 60 + 7 * 3600, "8 to 16 hours");

        var early = s.SaidAsync(Texts.Horse.TrainBigWaiting, 8);
        await s.ClickAsync(0);
        await early; // the roll above gave the lowest: 8 hours
        await s.SetFlagAsync("ready", 1);
        var before = s.P.Player.Gold;
        await s.ClickAsync(0);
        (await s.UntilAsync(() => s.P.Player.HorseLevel == 11 && s.Has(TestServer.HorseBook) && !s.Has(TestServer.HorseSeal))).Should().BeTrue();
        s.P.Player.Gold.Should().Be(before - 1_000);
        s.P.Inventory.Items.Should().Contain(i => i.ItemId == TestServer.HorseBook).And.NotContain(i => i.ItemId == TestServer.HorseSeal);
        s.Quest.State.Name.Should().BeEmpty();
    }

    [Fact]
    public async Task TheBigTest_EndsByItself_ByTheServersClock_AndTheMedalIsLostAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train4", _ => new HorseTestsFile { Tests = [new() { Level = 11, Monsters = [TestServer.WildDog], Count = 5, Minutes = 1, Price = 0, RiderLevel = 35 }] }, 10, ct: ct);
        await using var _s = server;
        await using var _b = s;
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        await server.GiveItemAsync(s.P, TestServer.HorseSeal);
        await s.ClickAsync(0);
        (await s.UntilAsync(() => s.Quest.State.Name == "big")).Should().BeTrue();
        var late = s.SaidWithinAsync(TimeSpan.FromSeconds(100), Texts.Horse.TrainBigLate);
        await late; // no kill, no talk: the clock alone ends it
        s.Quest.State.Name.Should().BeEmpty();
        s.P.Inventory.Items.Should().NotContain(i => i.ItemId == TestServer.HorseMedal);
        s.P.Inventory.Items.Should().Contain(i => i.ItemId == TestServer.HorseSeal, "nothing else is lost");
    }
}

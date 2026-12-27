using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Quest;
using Pallasite.Game.Quest.Scripts;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using QuestPage = Pallasite.HeadlessClient.QuestPage;
using Xunit;

namespace E2E;

/// <summary>The horse's levels: a ride and a hunt of the guide's script, the 50 % roll, a failed test, and the big tests of the script that is shipped</summary>
public sealed class HorseTrainingTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private const uint Boy = 20349, Wolf = 102;
    private const int Gate = TestServer.StartX + 2000, Mill = TestServer.StartX + 2600, Bridge = TestServer.StartX + 3200;

    private const string NeedRide = "Tens de estar montado.", NeedMedal = "Precisas de uma Medalha de Cavalo.", Offered = "Queres treinar o teu cavalo?",
        Won = "O teu cavalo subiu para o nível", Lost = "Não foi desta.", Failed = "O teste falhou.",
        Moved = "Foste levado para outro sítio: o teste terminou.", Late = "O tempo acabou. A medalha perdeu-se.";

    private sealed class Scene(TestServer server, HeadlessClient bot, PlayerEntity p, MonsterEntity boy, CancellationToken ct) : IAsyncDisposable
    {
        public PlayerEntity P => p;

        /// <summary>After a warp: the character is a new entity</summary>
        public void Rebind(PlayerEntity next) => p = next;
        public ValueTask DisposeAsync() => bot.DisposeAsync();

        /// <summary>A click on the Stable Boy: the page that says <paramref name="expected"/></summary>
        public async Task<QuestPage> TalkAsync(string expected)
        {
            await TestServer.WaitUntilAsync(() => Task.FromResult(!p.RewardPending), "the payment before is written", ct);
            if (Math.Abs(p.PositionX - boy.PositionX) > 500 || Math.Abs(p.PositionY - boy.PositionY) > 500)
                await server.OnTheTickAsync(() => p.PlaceAt(boy.PositionX - 100, boy.PositionY, notify: false)); // back from the ride
            await bot.SendAsync(new ClickNpc { Vid = boy.Vid }, ct);
            return await SaysAsync(expected);
        }

        public async Task<QuestPage> SaysAsync(string expected)
        {
            var read = new List<string>();
            try
            {
                while (true)
                {
                    var page = await bot.ReadQuestAsync(Timeout, ct);
                    if (page.Text.ReplaceLineEndings(" ").Contains(expected, StringComparison.Ordinal)) return page;
                    read.Add($"{page.Text} [{string.Join(", ", page.Choices)}]");
                }
            }
            catch (TimeoutException e)
            {
                throw new TimeoutException($"'{expected}' was not said; read: {string.Join(" // ", read)}", e);
            }
        }

        /// <summary>The offer, a yes, and the step it goes to</summary>
        public async Task AcceptAsync(string offer, string step)
        {
            await TalkAsync(offer);
            await bot.AnswerQuestAsync(0, ct);
            await WaitAsync(step);
        }

        public Task AnswerAsync(byte answer) => bot.AnswerQuestAsync(answer, ct);

        public Task WaitAsync(string step) => TestServer.WaitUntilAsync(() => Task.FromResult(Quest.State.Name == step), $"the quest is in '{step}', it is in '{Quest.State.Name}'", ct);

        public Task<ChatOutcoming> SaidAsync(string text, TimeSpan? within = null) => bot.WaitForAsync<ChatOutcoming>(m => m.Message.StartsWith(text, StringComparison.Ordinal), within ?? Timeout, ct);

        public ScriptQuest Quest => (ScriptQuest)p.QuestOf("horse_training");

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
            await server.OnTheTickAsync(() => p.PlaceAt(x, y - 350, notify: false));
            await bot.MoveToAsync(x, y - 320, ct); // a step outside it: he is not inside any more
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

    /// <summary>The whole script of the guide (docs/docs/Guides/horse-training.md), with short numbers</summary>
    private static string Guide()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "content", "quests"))) dir = dir.Parent;
        var script = File.ReadAllText(Path.Combine(dir!.FullName, "docs", "docs", "Guides", "horse-training.md")).ReplaceLineEndings("\n").Split("```quest\n")[1].Split("```")[0];
        return Changed(script, ("kill 5 wild_dog", "kill 3 wild_dog"), ("kill 20 wolf", "kill 2 wolf"), ("wild_dog = 101", $"wild_dog = {TestServer.WildDog}"), ("archer = 2105, 2107", $"archer = {Wolf}"), ("kill 100 archer", "kill 4 archer"), ("demon = 1002", $"demon = {TestServer.WildDog}"), ("kill 300 demon", "kill 4 demon"));
    }

    /// <summary>The script that is shipped, with 2 kills of a monster the test has, and 1,000 yang</summary>
    private static string Shipped() => Changed(Newcomer.Shipped("horse_training.quest").ReplaceLineEndings("\n"),
        ("archer = 2105, 2107", $"archer = {TestServer.WildDog}, {Wolf}"), ("demon = 1002", $"demon = {TestServer.WildDog}"), ("kill 100 archer", "kill 2 archer"), ("kill 300 demon", "kill 2 demon"),
        ("500000", "1000"), ("500.000", "1.000"), ("500,000", "1,000"));

    private static string Changed(string script, params (string From, string To)[] changes)
    {
        foreach (var (from, to) in changes)
        {
            script.Should().Contain(from);
            script = script.Replace(from, to, StringComparison.Ordinal);
        }

        return script;
    }

#pragma warning disable CA2000 // the caller owns the server it gets back
    private static async Task<(TestServer Server, Scene Scene)> StartAsync(string account, byte horse, string script, string file = "horse_training.quest", string shinsoo = TestServer.MapName, CancellationToken ct = default)
    {
        var server = new TestServer
        {
            Npcs = [Boy],
            Copies = [Wolf],
            MoreMaps = ["metin2_map_base 0 0 4 4"], // somewhere to warp to
            QuestTexts = new Dictionary<string, string> { [file] = script },
            GameSettings = o =>
            {
                o.Quests.Off = ["stable"]; // the ticket and the revival are not under test: one quest at the Stable Boy, no menu
                o.Quests.RefuseBadTexts = true;
                foreach (var (name, x) in ((string, int)[])[("gate", Gate), ("mill", Mill), ("bridge", Bridge)])
                    foreach (var kingdom in (string[])["shinsoo", "chunjo", "jinno"])
                        o.Quests.Places[$"training_{name}_{kingdom}"] = new() { Map = kingdom == "shinsoo" ? shinsoo : "metin2_map_base", X = x, Y = TestServer.StartY, Radius = 300 };
            },
        };
        await server.InitializeAsync();
        return (server, await EnterAsync(server, account, horse, ct));
    }
#pragma warning restore CA2000

    private static async Task<Scene> EnterAsync(TestServer server, string account, byte horse, CancellationToken ct)
    {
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
        return new Scene(server, bot, p, boy, ct);
    }

    [Fact]
    public async Task ARide_MedalLookedAtNotTaken_DismountFails_OutOfOrderDoesNotCount_TheRollPaysOrClearsTheWaitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train1", 5, Guide(), ct: ct);
        await using var _s = server;
        await using var _b = s;
        const int Y = TestServer.StartY;

        // no medal, then not riding: refused, nothing starts
        await s.TalkAsync(NeedRide);
        await s.MountAsync();
        await s.TalkAsync(NeedMedal);
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        await s.AcceptAsync(Offered, "ride_6");
        await server.OnTheTickAsync(() => s.Has(TestServer.HorseMedal).Should().BeTrue("the medal is looked at, not taken"));
        var wait = await server.ReadAsync(() => s.Flag("wait"));
        wait.Should().BeGreaterThan(s.Quest.Now + 11 * 3600, "the next wait starts at once");

        // getting off fails the test: the medal and the wait stay
        var failed = s.SaidAsync(Failed);
        await server.OnTheTickAsync(() => s.P.GetOffHorse());
        await failed;
        await s.WaitAsync("");
        await server.OnTheTickAsync(() => s.Flag("wait").Should().Be(wait));
        await server.OnTheTickAsync(() => s.Has(TestServer.HorseMedal).Should().BeTrue());
        await s.MountAsync();
        await s.TalkAsync("Ainda não podes fazer outro teste. Tempo que falta: ");

        // the wait is over: again; the second place first does not count, then in order
        await s.SetFlagAsync("wait", 0);
        await s.RollAsync(100); // a lost roll later
        await s.AcceptAsync(Offered, "ride_6");
        await s.GoToAsync(Bridge, Y);
        await server.OnTheTickAsync(() => s.Flag("course").Should().Be(0));
        await s.GoToAsync(Gate, Y);
        (await s.UntilAsync(() => s.Flag("course") == 1)).Should().BeTrue();
        await s.GoToAsync(Bridge, Y);
        await s.GoToAsync(Mill, Y);
        await s.WaitAsync("back");

        // a lost roll: nothing is taken, the wait is cleared, the level stays
        await s.TalkAsync(Lost);
        await s.WaitAsync("");
        await server.OnTheTickAsync(() => s.Flag("wait").Should().Be(0));
        s.P.Player.HorseLevel.Should().Be(5);
        await server.OnTheTickAsync(() => s.Has(TestServer.HorseMedal).Should().BeTrue());

        // a won roll: the medal is taken and the horse has level 6; the new wait stays
        await s.RollAsync(1);
        await s.AcceptAsync(Offered, "ride_6");
        await s.GoToAsync(Gate, Y);
        await s.GoToAsync(Bridge, Y);
        await s.GoToAsync(Mill, Y);
        await s.WaitAsync("back");
        await s.TalkAsync($"{Won} 6.");
        await s.WaitAsync("");
        (await s.UntilAsync(() => s.P.Player.HorseLevel == 6 && !s.Has(TestServer.HorseMedal))).Should().BeTrue();
        await server.OnTheTickAsync(() => s.Flag("wait").Should().BeGreaterThan(0));
    }

    [Fact]
    public async Task ARide_EndsWhenTheServerPlacesHim_AndALogoutInARideKeepsTheWaitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train5", 1, Guide(), ct: ct);
        await using var _s = server;
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        await s.MountAsync();
        await s.AcceptAsync(Offered, "ride_2");
        var wait = await server.ReadAsync(() => s.Flag("wait"));

        // a place counts only when ridden to: a move of the server's ends the test like getting off, and the wait stays
        var moved = s.SaidAsync(Moved);
        await server.OnTheTickAsync(() => s.P.Move(s.P.PositionX + 40, s.P.PositionY));
        await moved;
        await s.WaitAsync("");
        await server.OnTheTickAsync(() => s.Flag("wait").Should().Be(wait));

        // a logout in a ride: the wait is still there at the next login
        await s.SetFlagAsync("wait", 0);
        await s.AcceptAsync(Offered, "ride_2");
        await server.OnTheTickAsync(() => wait = s.Flag("wait"));
        wait.Should().BeGreaterThan(0);
        await s.DisposeAsync();
        (await s.UntilAsync(() => s.P.LeftTheGame)).Should().BeTrue();
        await using var again = await EnterAsync(server, "Train5", 1, ct);
        await again.WaitAsync("");
        await server.OnTheTickAsync(() => again.Flag("wait").Should().Be(wait, "a new ride cannot start at once"));
        await server.OnTheTickAsync(() => again.Has(TestServer.HorseMedal).Should().BeTrue());
    }

    /// <summary>He gets off and, in the same moment, somebody of the staff puts him elsewhere: the test failed when he got off, and the call takes nothing more</summary>
    [Fact]
    public async Task ACallJustAfterGettingOff_TakesNothingMoreAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train10", 1, Guide(), ct: ct);
        await using var _s = server;
        await using var _b = s;
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        await s.MountAsync();
        await s.AcceptAsync(Offered, "ride_2");
        await s.GoToAsync(Mill, TestServer.StartY);
        (await s.UntilAsync(() => s.Flag("places") == 2)).Should().BeTrue();
        var wait = await server.ReadAsync(() => s.Flag("wait"));
        var failed = s.SaidAsync(Failed);

        await server.OnTheTickAsync(() =>
        {
            s.P.GetOffHorse();
            s.P.MountVnum.Should().Be(0u);
            s.Quest.State.Name.Should().BeEmpty("nobody is on foot in a ride: getting off ended it at once");
            var saved = s.Quest.State.Flags.ToArray();
            s.P.Move(s.P.PositionX - 500, s.P.PositionY);
            s.Quest.State.Name.Should().BeEmpty();
            s.Quest.State.Flags.Should().BeEquivalentTo(saved, "the call finds no ride to end");
        });

        await failed;
        await server.OnTheTickAsync(() => s.Flag("wait").Should().Be(wait));
        await server.OnTheTickAsync(() => s.Has(TestServer.HorseMedal).Should().BeTrue());
        s.P.Player.HorseLevel.Should().Be(1);

        // and the next ride begins as any other
        await s.SetFlagAsync("wait", 0);
        await s.MountAsync();
        await s.AcceptAsync(Offered, "ride_2");
        await server.OnTheTickAsync(() => s.Flag("places").Should().Be(0));
    }

    [Fact]
    public async Task ARide_APlaceReachedByAPushDoesNotCount_ButRidingIntoItDoesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train6", 1, Guide(), ct: ct);
        await using var _s = server;
        await using var _b = s;
        const int Y = TestServer.StartY;
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        await s.MountAsync();
        var arrow = s.WaitForAsync<TargetUpdate>(t => t.X == Gate && t.Y == Y); // an arrow to the place, with the packets the quests already use
        await s.AcceptAsync(Offered, "ride_2");
        await arrow;

        await server.OnTheTickAsync(() =>
        {
            s.P.PlaceAt(Gate - 400, Y, notify: false);
            s.P.PushTo(Gate, Y); // a monster's blow, a sync: into the circle
        });
        await s.Bot.MoveToAsync(Gate + 10, Y, ct); // his own step inside it
        await s.Bot.SyncAsync(ct);
        await server.OnTheTickAsync(() => s.Flag("places").Should().Be(0));
        s.Quest.State.Name.Should().Be("ride_2");

        await s.GoToAsync(Mill, Y); // out of it
        await s.GoToAsync(Gate, Y); // and into it again
        await s.WaitAsync("back");
    }

    [Fact]
    public async Task ARide_BeginsOnlyOnTheMapOfItsPlaces_AndElsewhereHeIsToldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train7", 2, Guide(), shinsoo: "metin2_map_base", ct: ct); // the places of his kingdom are on another map
        await using var _s = server;
        await using var _b = s;
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        await s.MountAsync();

        await s.TalkAsync("O percurso para este nível não é neste mapa.");

        s.Quest.State.Name.Should().BeEmpty();
        await server.OnTheTickAsync(() => s.Flag("wait").Should().Be(0));
        (await server.ReadAsync(() => s.Has(TestServer.HorseMedal))).Should().BeTrue();
    }

    [Fact]
    public async Task AHunt_GoesOnOverAMapChange_HeArrivesInTheSaddle_AndALogoutStillFailsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train8", 11, Guide(), ct: ct);
        await using var _s = server;
        await using var _b = s;
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        await s.MountAsync();
        await s.AcceptAsync(Offered, "hunt_12");
        var one = s.SaidAsync("Feito: 1 de 3.");
        await s.KillOneAsync();
        await one;

        await server.OnTheTickAsync(() => s.P.Teleport(50_000, 60_000));
        await server.FollowWarpAsync("Train8", s.Bot, "Train8", ct);
        s.Rebind((PlayerEntity)server.Player("Train8"));

        (await s.UntilAsync(() => s.P.MountVnum != 0)).Should().BeTrue("a map change does not take the rider off");
        s.Quest.State.Name.Should().Be("hunt_12");
        await server.OnTheTickAsync(() => s.Flag("dogs").Should().Be(1));
        await s.KillOneAsync();
        (await s.UntilAsync(() => s.Flag("dogs") == 2)).Should().BeTrue();

        // on foot a kill never counts, whatever left the hunt open
        await server.OnTheTickAsync(() =>
        {
            s.P.GetOffHorse();
            s.Quest.State.Name.Should().BeEmpty("getting off still fails it");
            s.Quest.State.SetFlag("dogs", 2);
            s.Quest.State.SetName("hunt_12");
        });
        await s.KillOneAsync();
        await server.OnTheTickAsync(() => s.Flag("dogs").Should().Be(2));

        // a logout in the saddle is no map change: it fails as before, and he arrives on foot
        await s.MountAsync();
        await s.DisposeAsync();
        (await s.UntilAsync(() => s.P.LeftTheGame)).Should().BeTrue();
        await using var again = await EnterAsync(server, "Train8", 11, ct);
        again.P.MountVnum.Should().Be(0u);
        await again.WaitAsync("");
    }

    [Fact]
    public async Task AWarpThatNeverCompletes_IsNoArrival_TheNextLoginIsOnFootAndTheHuntIsOverAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train9", 11, Guide(), ct: ct);
        await using var _s = server;
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        await s.MountAsync();
        await s.AcceptAsync(Offered, "hunt_12");

        // the Warp reaches the client, which goes away instead of following it
        var warp = s.WaitForAsync<Warp>(_ => true);
        await server.OnTheTickAsync(() => s.P.Teleport(50_000, 60_000));
        await warp;
        var account = s.P.Connection.AccountId!.Value;
        await s.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("Train9", ct);
        // the account stays taken for the core the Warp named until its time is out; that time passes here
        await server.Services.GetRequiredService<Pallasite.API.ICacheManager>().Shared.DelAsync($"account:token:{account}");

        var (bot, _) = await server.EnterGameAsync("Train9", "Train9", ct);
        await using var _again = bot;
        var back = (PlayerEntity)server.Player("Train9");
        back.MountVnum.Should().Be(0u, "a login is on foot");
        await TestServer.WaitUntilAsync(() => Task.FromResult(((Quest)back.QuestOf("horse_training")).State.Name.Length == 0), "the hunt is over, as at a logout", ct);
    }

    [Fact]
    public async Task AHunt_CountsHisOwnKillsInTheSaddle_AndLevel20ClearsTheWaitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train2", 19, Guide(), ct: ct);
        await using var _s = server;
        await using var _b = s;
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        await s.RollAsync(1);
        await s.MountAsync();
        await s.AcceptAsync(Offered, "hunt_20");
        await server.OnTheTickAsync(() => s.Flag("wait").Should().BeGreaterThan(s.Quest.Now + 15 * 3600, "16 to 32 hours"));
        await server.OnTheTickAsync(() => s.P.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.Kill, Wolf, Own: false)));
        await server.OnTheTickAsync(() => s.Flag("wolves").Should().Be(0, "a friend's kill is not his own"));
        await s.KillOneAsync(Wolf);
        await s.KillOneAsync(Wolf);
        await s.WaitAsync("back");
        await s.TalkAsync($"{Won} 20.");
        await s.WaitAsync("");
        s.P.Player.HorseLevel.Should().Be(20);
        await server.OnTheTickAsync(() => s.Flag("wait").Should().Be(0, "at the levels 10 and 20 the wait is cleared"));
    }

    [Fact]
    public async Task TheBigTest_TakesTheMedalAtTheStart_CountsKills_ReportsWaitsThenPaysAndGivesTheBookAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train3", 10, Shipped(), "shipped/horse_training.quest", ct: ct);
        await using var _s = server;
        await using var _b = s;
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        await s.TalkAsync("Falta-te a Miniatura do Cavalo.");
        await server.GiveItemAsync(s.P, TestServer.HorseSeal); // the Picture
        await s.RollAsync(1);
        await s.AcceptAsync("O grande teste: abate 2", "big_11");
        // the state is set inside the write unit; the medal, held meanwhile, leaves the bag after its commit
        (await s.UntilAsync(() => !s.Has(TestServer.HorseMedal))).Should().BeTrue("the big test takes the medal at its start");
        await s.KillOneAsync();
        await server.OnTheTickAsync(() => s.P.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.Kill, Wolf, Own: false))); // another of its monsters, by the party: both count
        await s.WaitAsync("bigdone");
        await s.TalkAsync("O teu cavalo ainda precisa de "); // the roll above gave the lowest: 8 hours
        await s.WaitAsync("bigwait");
        await server.OnTheTickAsync(() => s.Flag("ready").Should().BeInRange(s.Quest.Now + 8 * 3600 - 60, s.Quest.Now + 8 * 3600, "8 to 16 hours"));

        await s.SetFlagAsync("ready", 1);
        var before = s.P.Player.Gold;
        await s.TalkAsync($"{Won} 11.");
        (await s.UntilAsync(() => s.P.Player.HorseLevel == 11 && s.Has(TestServer.HorseBook) && !s.Has(TestServer.HorseSeal))).Should().BeTrue();
        s.P.Player.Gold.Should().Be(before - 1_000);
        await s.WaitAsync("");
    }

    [Fact]
    public async Task TheBigTest_EndsByItself_ByTheServersClock_AndTheMedalIsLostAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train4", 10, Changed(Shipped(), ("30 minutes {", "1 minute {")), "shipped/horse_training.quest", ct: ct);
        await using var _s = server;
        await using var _b = s;
        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        await server.GiveItemAsync(s.P, TestServer.HorseSeal);
        await s.AcceptAsync("O grande teste: abate 2", "big_11");
        await s.SaidAsync(Late, TimeSpan.FromSeconds(100)); // no kill, no talk: the clock alone ends it
        await s.WaitAsync("");
        await server.OnTheTickAsync(() => s.Has(TestServer.HorseMedal).Should().BeFalse());
        await server.OnTheTickAsync(() => s.Has(TestServer.HorseSeal).Should().BeTrue("nothing else is lost"));
    }

    /// <summary>What was asked for one level pays that level: a horse that changed since is not raised for the old price, and a dead one is not brought back by it</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheLevel_IsGivenOnlyToTheHorseThatBegan_AndOnlyAliveAsync(bool shipped)
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train12", 10, shipped ? Shipped() : Guide(), shipped ? "shipped/horse_training.quest" : "horse_training.quest", ct: ct);
        await using var _s = server;
        await using var _b = s;
        await s.RollAsync(1);
        foreach (var item in (uint[])[TestServer.HorseMedal, TestServer.HorseSeal, TestServer.HorseBook]) await server.GiveItemAsync(s.P, item);

        async Task RefusedAsync(string step, int target, byte horse, string said, string then, bool dead = false)
        {
            await server.OnTheTickAsync(() =>
            {
                s.P.GiveHorse(horse);
                s.P.Player.HorseLevel = horse; // GiveHorse keeps the better one
                if (dead) s.P.Player.HorseHealth = 0;
                s.Quest.State.SetFlag("target", target);
                s.Quest.State.SetName(step);
            });
            await s.TalkAsync(said);
            await s.WaitAsync(then);
            (await server.ReadAsync(() => (s.P.Player.HorseLevel, s.P.Player.HorseHealth > 0, s.P.Player.Gold))).Should().Be((horse, !dead, 5_000_000u));
            (await server.ReadAsync(() => s.Has(TestServer.HorseMedal) && s.Has(TestServer.HorseSeal) && s.Has(TestServer.HorseBook))).Should().BeTrue("nothing is taken");
        }

        const string Changed = "O nível do teu cavalo mudou entretanto", Dead = "O teu cavalo tem de estar vivo.";
        await RefusedAsync("bigwait", 11, 10, Dead, "bigwait", dead: true);
        await RefusedAsync("bigwait", 21, 20, Dead, "bigwait", dead: true);
        await RefusedAsync("bigwait", 11, 20, Changed, "");
        await RefusedAsync("bigwait", 21, 10, Changed, "");
        if (shipped) return;
        await RefusedAsync("back", 0, 5, Dead, "back", dead: true);
        foreach (var level in (byte[])[10, 20]) await RefusedAsync("back", 0, level, Changed, "");
    }

    /// <summary>What the quest saved before it was a script is read as it is: each player goes on where he was. A ride and a hunt end at any login, as they did</summary>
    [Fact]
    public async Task EverySavedState_OfTheQuestBeforeItWasAScript_PlaysOnAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Train11", 5, Guide(), ct: ct);
        await using var _s = server;
        var now = s.Quest.Now;

        async Task SavedAsync(string state, byte horse, params (string, int)[] flags)
        {
            await server.OnTheTickAsync(() =>
            {
                foreach (var flag in s.Quest.State.Flags.Keys.ToArray()) s.Quest.State.SetFlag(flag, 0);
                foreach (var (flag, value) in flags) s.Quest.State.SetFlag(flag, value);
                s.Quest.State.SetName(state);
            });
            await s.DisposeAsync();
            await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Train11") is null), "he left", ct);
            s = await EnterAsync(server, "Train11", horse, ct);
        }

        await server.GiveItemAsync(s.P, TestServer.HorseMedal);
        foreach (var open in (string[])["ride", "hunt"])
        {
            await SavedAsync(open, 5, ("route", 2), ("got", 1), ("monster", 101), ("need", 5), ("kills", 1), ("target", 6), ("wait", now + 40_000));
            await s.WaitAsync("");
            await server.OnTheTickAsync(() => s.Flag("wait").Should().Be(now + 40_000));
            await server.OnTheTickAsync(() => s.Has(TestServer.HorseMedal).Should().BeTrue());
        }

        await SavedAsync("", 5, ("wait", now + 40_000));
        await s.MountAsync();
        await s.TalkAsync("Ainda não podes fazer outro teste.");

        await SavedAsync("big", 10, ("target", 11), ("need", 4), ("kills", 3), ("until", now + 1_500), ("wait", now + 40_000));
        await s.WaitAsync("big_11");
        await s.TalkAsync("3 de 4. Tempo que resta: 2"); // 24 min
        await s.AnswerAsync(1);
        await s.KillOneAsync(Wolf);
        await s.WaitAsync("bigdone");

        await SavedAsync("big", 20, ("target", 21), ("need", 4), ("kills", 2), ("until", now + 1_500));
        await s.WaitAsync("big_21");
        await server.OnTheTickAsync(() => s.Flag("demons").Should().Be(2));

        await SavedAsync("big", 10, ("target", 11), ("need", 4), ("kills", 3), ("until", now - 60)); // the time ended while he was away
        await s.WaitAsync("");

        await SavedAsync("bigdone", 10, ("target", 11), ("need", 4), ("kills", 4), ("until", now - 60));
        await s.TalkAsync("O teu cavalo ainda precisa de ");
        await s.WaitAsync("bigwait");

        await SavedAsync("bigwait", 20, ("target", 21), ("ready", now + 7_300));
        await s.TalkAsync("O teu cavalo ainda precisa de 2 h");

        await SavedAsync("bigwait", 20, ("target", 21), ("ready", now - 1), ("wait", now + 40_000));
        await server.GiveItemAsync(s.P, TestServer.HorseBook);
        await s.TalkAsync($"{Won} 21.");
        (await s.UntilAsync(() => s.P.Player.HorseLevel == 21 && s.Has(TestServer.MilitaryBook) && s.Has(TestServer.RidingManual) && !s.Has(TestServer.HorseBook))).Should().BeTrue();
        s.P.Player.Gold.Should().Be(4_000_000u);
        await server.OnTheTickAsync(() => s.Flag("wait").Should().Be(0));

        await SavedAsync("back", 5, ("target", 6), ("wait", now + 40_000));
        await s.RollAsync(1);
        await s.TalkAsync($"{Won} 6.");
        await s.WaitAsync("");
        s.P.Player.HorseLevel.Should().Be(6);
        await server.OnTheTickAsync(() => s.Flag("wait").Should().Be(now + 40_000));
        (await s.UntilAsync(() => !s.Has(TestServer.HorseMedal))).Should().BeTrue();
        await s.DisposeAsync();
    }
}

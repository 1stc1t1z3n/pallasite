using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Marriages;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>CG-10, part M8: the wedding, with bots, on a copy of a map of the test set (docs/design/social/marriage.md, section 2)</summary>
public sealed class MarriageWeddingTests
{
    private const uint OldLady = 9101, Planner = 9102, Guardian = 9103, Ring = TestServer.StrengthFood, Wedding = TestServer.UselessItem;
    private const uint Money = 5_000, Fee = 1_000;
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private sealed class Clock : TimeProvider
    {
        private long _ahead;
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + TimeSpan.FromTicks(Interlocked.Read(ref _ahead));
        public void Advance(TimeSpan by) => Interlocked.Add(ref _ahead, by.Ticks);
    }

    private static string Pt(Text text, params object[] args) => text.Format(Language.Pt, args);

    private static async Task<TestServer> StartAsync(Clock clock, int halls = 5, Action<GameOptions>? more = null, string? persons = null)
    {
        var server = new TestServer
        {
            Npcs = [OldLady, Planner, Guardian, HallGuard],
            DataFiles = persons is null ? [] : new Dictionary<string, string> { [$"maps/{TestServer.MapName}/npc.txt"] = persons },
            ReplaceServices = s => s.AddSingleton<TimeProvider>(clock),
            GameSettings = o =>
            {
                o.Marriage.Enabled = true;
                o.Marriage.EngagementRing = Ring;
                o.Marriage.WeddingRing = Wedding;
                o.Marriage.OldLadyNpcs = [OldLady];
                o.Marriage.MinLevel = 1;
                o.Marriage.EngageYang = Fee;
                o.Marriage.AskPauseSeconds = 0;
                o.Marriage.WeddingMap = TestServer.MapName;
                o.Marriage.WeddingEntryFirst = new MapSpot { X = 600, Y = 600 };
                o.Marriage.WeddingEntrySecond = new MapSpot { X = 602, Y = 600 };
                o.Marriage.PlannerSpot = new MapSpot { X = 601, Y = 602 };
                o.Marriage.PlannerNpc = Planner;
                o.Marriage.MaxWeddings = halls;
                more?.Invoke(o);
            }
        };
        await server.InitializeAsync();
        return server;
    }

    private sealed class Couple(TestServer server, HeadlessClient a, HeadlessClient b, string nameA, string nameB, MonsterEntity npc) : IAsyncDisposable
    {
        public HeadlessClient A { get; } = a;
        public HeadlessClient B { get; } = b;
        public string NameA { get; } = nameA;
        public string NameB { get; } = nameB;
        public MonsterEntity Npc { get; } = npc;
        public PlayerEntity PA => (PlayerEntity)server.Player(NameA);
        public PlayerEntity PB => (PlayerEntity)server.Player(NameB);

        public async ValueTask DisposeAsync()
        {
            await A.DisposeAsync();
            await B.DisposeAsync();
        }

        public async Task EngageAsync(CancellationToken ct)
        {
            await A.SendAsync(new ClickNpc { Vid = Npc.Vid }, ct);
            await A.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.Hello), StringComparison.Ordinal), Timeout, ct);
            await A.AnswerQuestAsync(0, ct);
            await A.WaitForAsync<QuestScript>(s => s.Source.EndsWith("[INPUT]", StringComparison.Ordinal), Timeout, ct);
            await A.SendAsync(new QuestInputString { Message = NameB }, ct);
            await B.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.Question, NameA), StringComparison.Ordinal), Timeout, ct);
            await B.AnswerQuestAsync(0, ct);
            await A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.Engaged, NameB), Timeout, ct);
        }

        /// <summary>Both go through the warp into the hall</summary>
        public async Task ArriveAsync(CancellationToken ct)
        {
            await Task.WhenAll(FollowReadAsync(server, NameA.ToLowerInvariant(), A, NameA, ct), FollowReadAsync(server, NameB.ToLowerInvariant(), B, NameB, ct));
        }
    }

    private static async Task<Couple> CoupleAsync(TestServer server, string a, string b, CancellationToken ct)
    {
        var (ca, _) = await server.EnterGameAsync(a.ToLowerInvariant(), a, ct);
        await ReadAsync(server, a, ct);
        var (cb, _) = await server.EnterGameAsync(b.ToLowerInvariant(), b, ct);
        await ReadAsync(server, b, ct);
        var npc = server.SpawnMonster(OldLady, TestServer.StartX + 300, TestServer.StartY);
        await TestServer.WaitUntilAsync(async () =>
        {
            var seen = false;
            await server.OnTheTickAsync(() => seen = server.Player(a).Map?.GetEntity(npc.Vid) is not null);
            return seen;
        }, "the Old Lady on the map", ct);
        var couple = new Couple(server, ca, cb, a, b, npc);
        await server.OnTheTickAsync(() =>
        {
            foreach (var p in new[] { couple.PA, couple.PB })
            {
                p.Player.Level = 30;
                p.Player.Gold = Money;
            }
        });
        await server.GiveItemAsync(couple.PA, Ring);
        await server.GiveItemAsync(couple.PB, Ring);
        return couple;
    }

    private static async Task<(int Rings, int Weddings, uint Gold)> StateOfAsync(TestServer server, PlayerEntity p)
    {
        (int, int, uint) state = default;
        await server.OnTheTickAsync(() => state = (p.Inventory.Items.Count(i => i.ItemId == Ring), p.Inventory.Items.Count(i => i.ItemId == Wedding), p.Player.Gold));
        return state;
    }

    private static async Task<List<Marriage>> RowsAsync(TestServer server)
    {
        await using var scope = server.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().Marriages.AsNoTracking().ToListAsync();
    }

    private static async Task<int> OwedAsync(TestServer server)
    {
        await using var scope = server.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().MarriageRefunds.CountAsync();
    }

    /// <summary>The pair of who enters is read off the tick: until then the Old Lady and the rest say so</summary>
    private static Task ReadAsync(TestServer server, string name, CancellationToken ct) =>
        UntilAsync(server, () => ((PlayerEntity)server.Player(name)).MarriageRead, "the pair of who entered is read", ct);

    private static async Task FollowReadAsync(TestServer server, string account, HeadlessClient bot, string name, CancellationToken ct)
    {
        await server.FollowWarpAsync(account, bot, name, ct);
        await ReadAsync(server, name, ct);
    }

    private static Task UntilAsync(TestServer server, Func<bool> read, string what, CancellationToken ct) => TestServer.WaitUntilAsync(async () =>
    {
        var done = false;
        await server.OnTheTickAsync(() => done = read());
        return done;
    }, what, ct);

    private static async Task<uint> PlannerOfAsync(TestServer server, PlayerEntity player)
    {
        uint vid = 0;
        await UntilAsync(server, () =>
        {
            // the pair of who enters is read off the tick: it is there a moment after the entry
            vid = player.Marriage is { } pair ? server.Services.GetRequiredService<MarriageService>().WeddingOf(pair.RowId)?.Planner?.Vid ?? 0 : 0;
            return vid != 0 && player.Map?.GetEntity(vid) is not null;
        }, "the Planner beside the couple", ct: TestContext.Current.CancellationToken);
        return vid;
    }

    private const uint HallGuard = 9105;

    /// <summary>The hall has the persons of the map's own spawn file beside the planner, and none of its monsters</summary>
    [Fact]
    public async Task TheHall_HasThePersonsOfTheMap_AndNoneOfItsMonstersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(new Clock(), persons: $"m\t620\t620\t0\t0\t0\t0\t5s\t100\t1\t{HallGuard}\nm\t750\t750\t0\t0\t0\t0\t5s\t100\t1\t101\n");
        await using var c = await CoupleAsync(server, "Boda1", "Boda2", ct);

        await c.EngageAsync(ct);
        await c.ArriveAsync(ct);

        await PlannerOfAsync(server, c.PA);
        await server.OnTheTickAsync(() => ((Map)c.PA.SpawnedOn!).Entities.OfType<MonsterEntity>().Select(m => m.Proto.Id).Should().BeEquivalentTo([HallGuard, Planner]));
    }

    [Fact]
    public async Task TheyEngage_GoToTheirOwnHall_MarryAtThePlanner_AndEitherOfTheTwoEndsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(new Clock());
        await using var c = await CoupleAsync(server, "Boda1", "Boda2", ct);
        var town = server.World.GetMapByName(TestServer.MapName);

        await c.EngageAsync(ct);
        await c.ArriveAsync(ct);
        ((Map)c.PA.SpawnedOn!).IsCopy.Should().BeTrue();
        c.PB.SpawnedOn.Should().BeSameAs(c.PA.SpawnedOn);

        var planner = await PlannerOfAsync(server, c.PA);
        await c.A.SendAsync(new ClickNpc { Vid = planner }, ct);
        await c.A.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.PlannerHello), StringComparison.Ordinal), Timeout, ct);
        await c.A.AnswerQuestAsync(0, ct);
        await c.A.WaitForAsync<QuestScript>(s => s.Source.EndsWith("[INPUT]", StringComparison.Ordinal), Timeout, ct);
        await c.A.SendAsync(new QuestInputString { Message = "boda2" }, ct);
        await c.B.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.MarryQuestion, "Boda1"), StringComparison.Ordinal), Timeout, ct);
        await c.B.AnswerQuestAsync(0, ct);
        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.Married, "Boda2"), Timeout, ct);
        await c.B.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.Married, "Boda1"), Timeout, ct);
        var row = (await RowsAsync(server)).Should().ContainSingle().Subject;
        (row.State, row.MarriedAt is null, row.CeremonyUntil).Should().Be((MarriageState.Married, false, null));

        // the heart: the partner's name and points once, then that the partner is near
        await c.A.WaitForAsync<LoverInfo>(x => x.Name == "Boda2" && x.Points == 50, Timeout, ct);
        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == "lover_login", Timeout, ct);
        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == "lover_near", Timeout, ct);

        // the other one ends it, with no question
        await c.B.SendAsync(new ClickNpc { Vid = planner }, ct);
        await c.B.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.ChoiceEndWedding), StringComparison.Ordinal), Timeout, ct);
        await c.B.AnswerQuestAsync(0, ct);
        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.WeddingEnds), Timeout, ct);
        await c.ArriveAsync(ct);
        c.PA.SpawnedOn.Should().BeSameAs(town);
        c.PB.SpawnedOn.Should().BeSameAs(town);
        (await StateOfAsync(server, c.PA)).Should().Be((0, 1, Money - Fee));
        (await OwedAsync(server)).Should().Be(0);
    }

    /// <summary>Back to the Old Lady and into the hall that is still open</summary>
    private static async Task GoBackAsync(TestServer server, HeadlessClient bot, string name, MonsterEntity oldLady, CancellationToken ct)
    {
        await bot.SendAsync(new ClickNpc { Vid = oldLady.Vid }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.EngagedHello), StringComparison.Ordinal), Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await FollowReadAsync(server, name.ToLowerInvariant(), bot, name, ct);
    }

    private static async Task MarryAsync(Couple c, uint planner, CancellationToken ct)
    {
        await c.A.SendAsync(new ClickNpc { Vid = planner }, ct);
        await c.A.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.PlannerHello), StringComparison.Ordinal), Timeout, ct);
        await c.A.AnswerQuestAsync(0, ct);
        await c.A.WaitForAsync<QuestScript>(s => s.Source.EndsWith("[INPUT]", StringComparison.Ordinal), Timeout, ct);
        await c.A.SendAsync(new QuestInputString { Message = c.NameB }, ct);
        await c.B.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.MarryQuestion, c.NameA), StringComparison.Ordinal), Timeout, ct);
        await c.B.AnswerQuestAsync(0, ct);
        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.Married, c.NameB), Timeout, ct);
    }

    [Fact]
    public async Task GuestsComeFromTheList_TheYoungOneOnlyWatches_AndWhoSawTheVowsGetsThePotionsOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(new Clock());
        await using var c = await CoupleAsync(server, "Festa1", "Festa2", ct);
        var town = server.World.GetMapByName(TestServer.MapName);
        var (grown, _) = await server.EnterGameAsync("conviva1", "Conviva1", ct);
        await ReadAsync(server, "Conviva1", ct);
        await using var _grown = grown;
        var (young, _) = await server.EnterGameAsync("conviva2", "Conviva2", ct);
        await ReadAsync(server, "Conviva2", ct);
        await using var _young = young;
        await server.OnTheTickAsync(() =>
        {
            ((PlayerEntity)server.Player("Conviva1")).Player.Level = 30;
            ((PlayerEntity)server.Player("Conviva2")).Player.Level = 5;
        });
        await c.EngageAsync(ct);
        await c.ArriveAsync(ct);
        var planner = await PlannerOfAsync(server, c.PA);

        foreach (var (bot, name) in new[] { (grown, "Conviva1"), (young, "Conviva2") })
        {
            await bot.SendAsync(new ClickNpc { Vid = c.Npc.Vid }, ct);
            await bot.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.ChoiceAttend), StringComparison.Ordinal), Timeout, ct);
            await bot.AnswerQuestAsync(2, ct);
            await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("Festa1 & Festa2", StringComparison.Ordinal), Timeout, ct);
            await bot.AnswerQuestAsync(0, ct);
            await FollowReadAsync(server, name.ToLowerInvariant(), bot, name, ct);
            server.Player(name).Map.Should().BeSameAs(c.PA.Map);
        }

        await young.ChatAsync("/clap", ct);
        await young.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.OnlyWatching), Timeout, ct);

        await MarryAsync(c, planner, ct);
        await c.B.SendAsync(new ClickNpc { Vid = planner }, ct);
        await c.B.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.ChoiceEndWedding), StringComparison.Ordinal), Timeout, ct);
        await c.B.AnswerQuestAsync(0, ct);
        await Task.WhenAll(c.ArriveAsync(ct), FollowReadAsync(server, "conviva1", grown, "Conviva1", ct), FollowReadAsync(server, "conviva2", young, "Conviva2", ct));
        server.Player("Conviva1").Map.Should().BeSameAs(town);

        int Potions(string name) => ((PlayerEntity)server.Player(name)).Inventory.Items.Where(i => i.ItemId == 27002).Sum(i => i.Count);
        await UntilAsync(server, () => Potions("Conviva1") == 5, "the gift kept through the warp", ct);
        await server.OnTheTickAsync(() => (Potions("Conviva2"), Potions("Festa1")).Should().Be((0, 0)));
    }

    private static async Task<HeadlessClient> AttendingAsync(TestServer server, Couple c, string name, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct);
        await ReadAsync(server, name, ct);
        await server.OnTheTickAsync(() => ((PlayerEntity)server.Player(name)).Player.Level = 30);
        await PickTheWeddingAsync(bot, c, ct);
        await FollowReadAsync(server, name.ToLowerInvariant(), bot, name, ct);
        return bot;
    }

    private static async Task PickTheWeddingAsync(HeadlessClient bot, Couple c, CancellationToken ct)
    {
        await bot.SendAsync(new ClickNpc { Vid = c.Npc.Vid }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.ChoiceAttend), StringComparison.Ordinal), Timeout, ct);
        await bot.AnswerQuestAsync(2, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains(c.NameA + " & " + c.NameB, StringComparison.Ordinal), Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
    }

    [Fact]
    public async Task AFullHallRefuses_AndSoDoesTheListForAnEngagedPersonAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(new Clock(), more: o => o.Marriage.MaxGuests = 1);
        await using var c = await CoupleAsync(server, "Cheio1", "Cheio2", ct);
        await using var other = await CoupleAsync(server, "Noivo1", "Noivo2", ct);
        await c.EngageAsync(ct);
        await c.ArriveAsync(ct);
        await using var first = await AttendingAsync(server, c, "Conviva1", ct);

        await server.OnTheTickAsync(() =>
        {
            var service = server.Services.GetRequiredService<MarriageService>();
            var hidden = (PlayerEntity)server.Player("Cheio1");
            var asker = (PlayerEntity)server.Player("Noivo1");
            service.OpenWeddings(asker).Should().ContainSingle();
            hidden.AddAffect((uint)ESkill.STEALTH, EApplyType.NONE, 0, (uint)EAffectFlags.EUNHYUNG, 60, 0, evenIfZero: true);
            service.OpenWeddings(asker).Should().BeEmpty("one of the two is hidden from who asks");
            hidden.EndStealth();
        });

        var (late, _) = await server.EnterGameAsync("conviva2", "Conviva2", ct);
        await ReadAsync(server, "Conviva2", ct);
        await using var _late = late;
        await PickTheWeddingAsync(late, c, ct);
        await late.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.HallFull), Timeout, ct);

        await other.EngageAsync(ct);
        await server.OnTheTickAsync(() =>
        {
            var service = server.Services.GetRequiredService<MarriageService>();
            var wedding = service.WeddingOf(((PlayerEntity)server.Player("Cheio1")).Marriage!.RowId)!;
            var engaged = (PlayerEntity)server.Player("Noivo1");
            service.Attend(engaged, wedding);
            wedding.Leaving.Should().NotContainKey(engaged.Player.Id);
        });
    }

    [Fact]
    public async Task NoPotionsForWhoLeft_CameLate_HasNoRoomOrIsGone_WhoIsBusyGetsThemLater_AndOneGiftAnAccountAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock);
        await using var c = await CoupleAsync(server, "Fim1", "Fim2", ct);
        await c.EngageAsync(ct);
        await c.ArriveAsync(ct);
        var planner = await PlannerOfAsync(server, c.PA);
        var guests = new Dictionary<string, HeadlessClient>();
        foreach (var name in (string[])["Sai", "Cheia", "Ocupada", "Demora", "Caiu", "Igual1", "Igual2"]) guests[name] = await AttendingAsync(server, c, name, ct);
        PlayerEntity Guest(string name) => (PlayerEntity)server.Player(name);
        await server.OnTheTickAsync(() => Guest("Igual2").Player.AccountId = Guest("Igual1").Player.AccountId);
        await MarryAsync(c, planner, ct);
        guests["Tarde"] = await AttendingAsync(server, c, "Tarde", ct);

        await server.OnTheTickAsync(() => Guest("Sai").LeaveCopy());
        await FollowReadAsync(server, "sai", guests["Sai"], "Sai", ct);
        for (var i = 0; i < 200; i++)
        {
            try
            {
                await server.GiveItemAsync(Guest("Cheia"), TestServer.Sword34);
            }
            catch (InvalidOperationException)
            {
                break;
            }
        }

        await server.OnTheTickAsync(() => (Guest("Ocupada").RewardPending, Guest("Demora").RewardPending) = (true, true));
        await guests["Caiu"].DisposeAsync();

        await c.B.SendAsync(new ClickNpc { Vid = planner }, ct);
        await c.B.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.ChoiceEndWedding), StringComparison.Ordinal), Timeout, ct);
        await c.B.AnswerQuestAsync(0, ct);
        await guests["Cheia"].WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.NoRoomForGift), Timeout, ct);
        await guests["Ocupada"].WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.BusyForGift), Timeout, ct);
        await server.OnTheTickAsync(() => { }); // the gift is tried again at each tick, without another line
        guests["Ocupada"].TryTake<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.BusyForGift), out _).Should().BeFalse();
        string[] stayed = ["Cheia", "Ocupada", "Igual1", "Igual2", "Tarde"];
        await Task.WhenAll(stayed.Select(name => FollowReadAsync(server, name.ToLowerInvariant(), guests[name], name, ct))
            .Append(c.ArriveAsync(ct)));

        int Potions(string name) => Guest(name).Inventory.Items.Where(i => i.ItemId == 27002).Sum(i => i.Count);
        await UntilAsync(server, () => Potions("Igual1") + Potions("Igual2") == 5, "one gift for the account", ct);
        await UntilAsync(server, () => Potions("Ocupada") == 5, "busy when the hall closed, and free within the minute", ct);
        await server.OnTheTickAsync(() => new[] { Potions("Sai"), Potions("Cheia"), Potions("Tarde") }.Should().AllBeEquivalentTo(0));

        // one who is not back within the minute gets nothing
        clock.Advance(TimeSpan.FromSeconds(61));
        await server.OnTheTickAsync(() => { });
        await FollowReadAsync(server, "demora", guests["Demora"], "Demora", ct);
        await server.OnTheTickAsync(() => Potions("Demora").Should().Be(0));
        foreach (var bot in guests.Values) await bot.DisposeAsync();
    }

    [Fact]
    public async Task TheCoupleSetsMusicNightAndSnow_ForWhoIsThereAndWhoComesLater_AndLeavingPutsThemBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(new Clock(), more: o => o.Marriage.WeddingMusic = "wedding.mp3");
        await using var c = await CoupleAsync(server, "Neve1", "Neve2", ct);
        var (guest, _) = await server.EnterGameAsync("conviva3", "Conviva3", ct);
        await ReadAsync(server, "Conviva3", ct);
        await using var _guest = guest;
        await c.EngageAsync(ct);
        await c.ArriveAsync(ct);
        var planner = await PlannerOfAsync(server, c.PA);
        static Task SaidAsync(HeadlessClient bot, string line, CancellationToken ct) => bot.WaitForAsync<ChatOutcoming>(m => m.Message == line, Timeout, ct);

        foreach (var (choice, label, line) in new[]
                 {
                     (1, Texts.Marriage.ChoiceMusic, "PlayMusic 1 wedding.mp3"), (2, Texts.Marriage.ChoiceNight, "DayMode dark"), (3, Texts.Marriage.ChoiceSnow, "xmas_snow 1"),
                     (3, Texts.Marriage.ChoiceStopSnow, "xmas_snow 0"), (3, Texts.Marriage.ChoiceSnow, "xmas_snow 1"),
                 })
        {
            await c.A.SendAsync(new ClickNpc { Vid = planner }, ct);
            await c.A.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(label), StringComparison.Ordinal), Timeout, ct);
            await c.A.AnswerQuestAsync((byte)choice, ct);
            await SaidAsync(c.A, line, ct);
            await SaidAsync(c.B, line, ct);
        }

        // both open the dialog on "bring back the day" and both pick it: the day comes and stays
        foreach (var bot in new[] { c.A, c.B })
        {
            await bot.SendAsync(new ClickNpc { Vid = planner }, ct);
            await bot.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.ChoiceDay), StringComparison.Ordinal), Timeout, ct);
        }

        await c.A.AnswerQuestAsync(2, ct);
        await SaidAsync(c.A, "DayMode light", ct);
        await SaidAsync(c.B, "DayMode light", ct); // each is told within his own second
        await c.B.AnswerQuestAsync(2, ct);
        // his next dialog offers the night: the day stayed, his answer did not turn it round
        await c.B.SendAsync(new ClickNpc { Vid = planner }, ct);
        await c.B.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.ChoiceNight), StringComparison.Ordinal), Timeout, ct);
        await c.B.AnswerQuestAsync(2, ct);
        await SaidAsync(c.B, "DayMode dark", ct);

        await guest.SendAsync(new ClickNpc { Vid = c.Npc.Vid }, ct);
        await guest.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.ChoiceAttend), StringComparison.Ordinal), Timeout, ct);
        await guest.AnswerQuestAsync(2, ct);
        await guest.WaitForAsync<QuestScript>(s => s.Source.Contains("Neve1 & Neve2", StringComparison.Ordinal), Timeout, ct);
        await guest.AnswerQuestAsync(0, ct);
        await FollowReadAsync(server, "conviva3", guest, "Conviva3", ct);
        foreach (var line in new[] { "PlayMusic 1 wedding.mp3", "DayMode dark", "xmas_snow 1" }) await SaidAsync(guest, line, ct);

        // the staff's day over the whole world does not reach into the hall: the next thing the guest reads is what is said after it
        await server.OnTheTickAsync(() => server.Player("Neve1").Groups.Add(PermGroup.OperatorGroup));
        await c.A.ChatAsync("/eclipse 0", ct);
        await SaidAsync(c.A, Pt(Texts.Gm.FlagValue, "night", 0L), ct);
        await server.OnTheTickAsync(() => server.Player("Conviva3").SendChatCommand("marker"));
        var heard = await guest.WaitForAsync<ChatOutcoming>(m => m.Message is "marker" or "DayMode light", Timeout, ct);
        heard.Message.Should().Be("marker");

        // he leaves while it is night over the world: the hall's music and snow stop, the night is the world's
        await c.A.ChatAsync("/eclipse 1", ct);
        await SaidAsync(c.A, Pt(Texts.Gm.FlagValue, "night", 1L), ct);
        await server.OnTheTickAsync(() =>
        {
            var leaving = (PlayerEntity)server.Player("Conviva3");
            leaving.LeaveCopy();
        });
        await SaidAsync(guest, "PlayMusic 0 wedding.mp3", ct);
        (await guest.WaitForAsync<ChatOutcoming>(m => m.Message is "xmas_snow 0" or "DayMode light", Timeout, ct)).Message.Should().Be("xmas_snow 0");
        await FollowReadAsync(server, "conviva3", guest, "Conviva3", ct);
        await SaidAsync(guest, "DayMode dark", ct); // the world's, told on the way in
    }

    [Fact]
    public async Task WhoDiesInTheHall_AndRestartsInTown_LeavesIt_AndMayGoBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(new Clock(), more: o => o.Restart.TownSeconds = 0);
        await using var c = await CoupleAsync(server, "Morre1", "Morre2", ct);
        await c.EngageAsync(ct);
        await c.ArriveAsync(ct);
        var hall = c.PA.SpawnedOn;

        // nobody is hurt at a wedding, not even one of another kingdom
        var pvp = server.Services.GetRequiredService<PvpManager>();
        await server.OnTheTickAsync(() =>
        {
            c.PB.Empire = EEmpire.JINNO;
            pvp.CanAttack(c.PA, c.PB).Should().BeFalse();
            c.PB.Empire = c.PA.Empire;
        });

        await server.OnTheTickAsync(() => c.PA.Die());
        await c.A.ChatAsync("/restart_town", ct);
        await FollowReadAsync(server, "morre1", c.A, "Morre1", ct);
        c.PA.SpawnedOn.Should().BeSameAs(server.World.GetMapByName(TestServer.MapName), "the town of a hall is where he came from");
        c.PA.Dead.Should().BeFalse();
        c.PB.SpawnedOn.Should().BeSameAs(hall, "the wedding goes on");
        await server.OnTheTickAsync(() =>
        {
            var empire = c.PB.Empire;
            c.PB.Empire = EEmpire.JINNO;
            pvp.CanAttack(c.PA, c.PB).Should().BeTrue("outside the hall the kingdoms fight as always");
            c.PB.Empire = empire;
        });

        await GoBackAsync(server, c.A, "Morre1", c.Npc, ct);
        c.PA.SpawnedOn.Should().BeSameAs(hall);
    }

    [Fact]
    public async Task WhoLeavesInTheFiveSeconds_GoingInOrGoingOut_IsNotTrappedNorLeftBehindAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(new Clock());
        await using var c = await CoupleAsync(server, "Sai1", "Sai2", ct);
        var town = server.World.GetMapByName(TestServer.MapName);
        await c.EngageAsync(ct);
        await c.B.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.ToWedding), Timeout, ct);
        await c.B.DisposeAsync(); // before he is taken in
        await server.WaitForTheSessionToEndAsync("sai2", ct);
        await FollowReadAsync(server, "sai1", c.A, "Sai1", ct);
        ((Map)c.PA.SpawnedOn!).IsCopy.Should().BeTrue("the other one goes in all the same");

        var (b2, _) = await server.EnterGameAsync("sai2", "Sai2", ct);
        await ReadAsync(server, "Sai2", ct);
        await using var _b2 = b2;
        c.PB.SpawnedOn.Should().BeSameAs(town);
        await GoBackAsync(server, b2, "Sai2", c.Npc, ct);
        c.PB.SpawnedOn.Should().BeSameAs(c.PA.SpawnedOn);

        // married, ended, and one leaves before he is sent out
        var back = new Couple(server, c.A, b2, "Sai1", "Sai2", c.Npc);
        var planner = await PlannerOfAsync(server, c.PA);
        await MarryAsync(back, planner, ct);
        await c.A.SendAsync(new ClickNpc { Vid = planner }, ct);
        await c.A.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.ChoiceEndWedding), StringComparison.Ordinal), Timeout, ct);
        await c.A.AnswerQuestAsync(0, ct);
        await b2.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.WeddingEnds), Timeout, ct);
        await b2.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("sai2", ct);
        await FollowReadAsync(server, "sai1", c.A, "Sai1", ct);
        c.PA.SpawnedOn.Should().BeSameAs(town);
        var (b3, _) = await server.EnterGameAsync("sai2", "Sai2", ct);
        await ReadAsync(server, "Sai2", ct);
        await using var _b3 = b3;
        c.PB.SpawnedOn.Should().BeSameAs(town, "nobody is saved inside a hall");
        (await RowsAsync(server)).Should().ContainSingle().Which.State.Should().Be(MarriageState.Married);
    }

    [Fact]
    public async Task AHallNobodyComesTo_Closes_ThePairStaysEngaged_AndWaitsBeforeTheNextAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock, halls: 1);
        await using var c = await CoupleAsync(server, "Vazio1", "Vazio2", ct);
        await c.EngageAsync(ct);
        await c.ArriveAsync(ct);
        await server.OnTheTickAsync(() =>
        {
            c.PA.LeaveCopy();
            c.PB.LeaveCopy();
        });
        await c.ArriveAsync(ct); // out again
        var service = server.Services.GetRequiredService<MarriageService>();
        await UntilAsync(server, () => service.WeddingOf(c.PA.Marriage!.RowId) is { EmptySince: not null }, "the empty hall noticed", ct);
        clock.Advance(TimeSpan.FromSeconds(121));
        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.HallEmpty), Timeout, ct);
        await UntilAsync(server, () => c.PA.Marriage is { CeremonyUntil: null }, "the row's time taken away", ct);
        var row = (await RowsAsync(server)).Should().ContainSingle().Subject;
        (row.State, row.CeremonyUntil).Should().Be((MarriageState.Engaged, null));
        (await OwedAsync(server)).Should().Be(0, "nothing is refunded");

        async Task AskForTheHallAsync()
        {
            await c.A.SendAsync(new ClickNpc { Vid = c.Npc.Vid }, ct);
            await c.A.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.EngagedHello), StringComparison.Ordinal), Timeout, ct);
            await c.A.AnswerQuestAsync(0, ct);
        }

        await AskForTheHallAsync();
        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.HallPause), Timeout, ct);
        clock.Advance(TimeSpan.FromSeconds(301));
        await AskForTheHallAsync();
        await c.ArriveAsync(ct);
        ((Map)c.PA.SpawnedOn!).IsCopy.Should().BeTrue();
    }

    [Fact]
    public async Task ADivorceWhileTheHallIsOpen_ClosesIt_AndOwesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(new Clock(), more: o =>
        {
            o.Marriage.GuardianNpcs = [Guardian];
            o.Marriage.DivorceAfterHours = 0;
            o.Marriage.DivorceAloneYang = 100;
        });
        await using var c = await CoupleAsync(server, "Fim1", "Fim2", ct);
        await c.EngageAsync(ct);
        await c.B.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.ToWedding), Timeout, ct);
        await c.B.DisposeAsync(); // he stays outside, the other goes in
        await server.WaitForTheSessionToEndAsync("fim2", ct);
        await FollowReadAsync(server, "fim1", c.A, "Fim1", ct);

        var (b2, _) = await server.EnterGameAsync("fim2", "Fim2", ct);
        await ReadAsync(server, "Fim2", ct);
        await using var _b2 = b2;
        var guardian = server.SpawnMonster(Guardian, TestServer.StartX + 300, TestServer.StartY);
        await UntilAsync(server, () => c.PB.Map?.GetEntity(guardian.Vid) is not null, "the guardian on the map", ct);
        await b2.SendAsync(new ClickNpc { Vid = guardian.Vid }, ct);
        await b2.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.GuardianHello, 0), StringComparison.Ordinal), Timeout, ct);
        await b2.AnswerQuestAsync(1, ct);
        await b2.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.ConfirmAlone, 100), StringComparison.Ordinal), Timeout, ct);
        await b2.AnswerQuestAsync(0, ct);

        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.DivorcedYou, "Fim2"), Timeout, ct);
        await FollowReadAsync(server, "fim1", c.A, "Fim1", ct);
        c.PA.SpawnedOn.Should().BeSameAs(server.World.GetMapByName(TestServer.MapName), "the hall closed");
        (await RowsAsync(server)).Should().BeEmpty();
        (await OwedAsync(server)).Should().Be(0, "a divorce is not a lost wedding");
    }

    [Fact]
    public async Task TheHourEndsWithoutAWedding_WithOneGone_BothGetBackWhatTheyPaid_OnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock);
        await using var c = await CoupleAsync(server, "Hora1", "Hora2", ct);
        var town = server.World.GetMapByName(TestServer.MapName);
        await c.EngageAsync(ct);
        await c.ArriveAsync(ct);

        await c.B.DisposeAsync(); // one loses the connection in the hall
        await server.WaitForTheSessionToEndAsync("hora2", ct);
        clock.Advance(TimeSpan.FromSeconds(3601));

        await c.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.WeddingLost), Timeout, ct);
        await FollowReadAsync(server, "hora1", c.A, "Hora1", ct);
        c.PA.SpawnedOn.Should().BeSameAs(town, "nobody is left in the hall");
        await UntilAsync(server, () => c.PA.Inventory.Items.Any(i => i.ItemId == Ring) && c.PA.Inventory.Items.All(i => i.ItemId != Wedding) && c.PA.Player.Gold == Money, "the ring and the yang back", ct);
        (await RowsAsync(server)).Should().BeEmpty();

        var (b2, _) = await server.EnterGameAsync("hora2", "Hora2", ct);
        await ReadAsync(server, "Hora2", ct);
        await using var _b2 = b2;
        await UntilAsync(server, () => c.PB.Inventory.Items.Any(i => i.ItemId == Ring) && c.PB.Inventory.Items.All(i => i.ItemId != Wedding), "his ring back at login", ct);
        c.PB.SpawnedOn.Should().BeSameAs(town);
        (await StateOfAsync(server, c.PA)).Should().Be((1, 0, Money));
        (await StateOfAsync(server, c.PB)).Should().Be((1, 0, Money), "he paid no yang");
        (await OwedAsync(server)).Should().Be(0);
    }

    [Fact]
    public async Task AfterARestart_ACeremonyWithNoHallIsAnnulled_AndWhatCannotBePaidYetWaitsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = await StartAsync(new Clock());
        var (a, _) = await server.EnterGameAsync("volta1", "Volta1", ct);
        await ReadAsync(server, "Volta1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("volta2", "Volta2", ct);
        await ReadAsync(server, "Volta2", ct);
        await using var _b = b;
        var (pa, pb) = ((PlayerEntity)server.Player("Volta1"), (PlayerEntity)server.Player("Volta2"));
        await server.OnTheTickAsync(() => pa.Player.Gold = 0);
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            var seeded = Marriage.Engage(pa.Player.Id, pb.Player.Id, DateTime.UtcNow);
            (seeded.CeremonyUntil, seeded.AskerId, seeded.PaidYang) = (DateTime.UtcNow.AddMinutes(-1), pa.Player.Id, Fee); // its hour is over
            db.Marriages.Add(seeded);
            await db.SaveChangesAsync(ct);
        }

        // as at a login after a restart: no hall is open for the row
        var service = server.Services.GetRequiredService<MarriageService>();
        await server.OnTheTickAsync(() => service.EnterAsync(pa));
        await UntilAsync(server, () => pa.Player.Gold == Fee, "the yang back", ct);
        (await RowsAsync(server)).Should().BeEmpty();
        (await OwedAsync(server)).Should().Be(2, "neither holds a Wedding Ring to swap: each ring waits");

        await server.GiveItemAsync(pa, Wedding);
        await server.OnTheTickAsync(() => service.SettleAsync(pa));
        await UntilAsync(server, () => pa.Inventory.Items.Any(i => i.ItemId == Ring), "the ring back", ct);
        (await StateOfAsync(server, pa)).Should().Be((1, 0, Fee));
        (await OwedAsync(server)).Should().Be(1);
    }

    [Fact]
    public async Task WithEveryHallTaken_TheSecondPairStaysEngaged_AndGoesWhenOneIsFreeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = await StartAsync(clock, halls: 1);
        await using var first = await CoupleAsync(server, "Sala1", "Sala2", ct);
        await first.EngageAsync(ct);
        await first.ArriveAsync(ct);

        await using var second = await CoupleAsync(server, "Sala3", "Sala4", ct);
        await second.EngageAsync(ct);
        await second.A.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.NoHall), Timeout, ct);
        await second.B.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.Marriage.NoHall), Timeout, ct);
        (await RowsAsync(server)).Single(x => x.LowPlayerId == second.PA.Player.Id || x.HighPlayerId == second.PA.Player.Id).CeremonyUntil.Should().BeNull("no hall, no hour running");

        clock.Advance(TimeSpan.FromSeconds(3601));
        await first.ArriveAsync(ct); // out

        await second.A.SendAsync(new ClickNpc { Vid = second.Npc.Vid }, ct);
        await second.A.WaitForAsync<QuestScript>(s => s.Source.Contains(Pt(Texts.Marriage.EngagedHello), StringComparison.Ordinal), Timeout, ct);
        await second.A.AnswerQuestAsync(0, ct);
        await second.ArriveAsync(ct);
        ((Map)second.PA.SpawnedOn!).IsCopy.Should().BeTrue();
    }
}

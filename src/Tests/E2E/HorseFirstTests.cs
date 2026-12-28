using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Core.Models;
using Pallasite.API.Packets.Quest;
using Pallasite.API.Game.World;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quest;
using Pallasite.Game.Quest.Scripts;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using QuestPage = Pallasite.HeadlessClient.QuestPage;
using Xunit;

namespace E2E;

/// <summary>Horse piece 8: the first horse. The test of the Stable Boy, his own kills only, the price at the order, the seal a day later</summary>
public sealed class HorseFirstTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private const uint Boy = 20349;

    private const string TheTest = "O Teste do Cavalo";

    private sealed class Scene(TestServer server, HeadlessClient bot, PlayerEntity p, MonsterEntity boy, CancellationToken ct) : IAsyncDisposable
    {
        public PlayerEntity P => p;

        public HeadlessClient Bot => bot;

        public ScriptQuest Quest => (ScriptQuest)p.QuestOf("horse");

        public ValueTask DisposeAsync() => bot.DisposeAsync();

        /// <summary>A click on the Stable Boy and, in the menu of what he does, the test: the page that says <paramref name="expected"/></summary>
        public async Task<QuestPage> TalkAsync(string expected)
        {
            await bot.SendAsync(new ClickNpc { Vid = boy.Vid }, ct);
            var menu = await UntilAsync(m => m.Choices.Contains(TheTest));
            await bot.AnswerQuestAsync((byte)menu.Choices.ToList().IndexOf(TheTest), ct);
            return await SaysAsync(expected);
        }

        public Task<QuestPage> SaysAsync(string expected) => UntilAsync(m => m.Text.ReplaceLineEndings(" ").Contains(expected, StringComparison.Ordinal));

        private async Task<QuestPage> UntilAsync(Func<QuestPage, bool> found)
        {
            var read = new List<string>();
            try
            {
                while (true)
                {
                    var page = await bot.ReadQuestAsync(Timeout, ct);
                    if (found(page)) return page;
                    read.Add($"{page.Text} [{string.Join(", ", page.Choices)}]");
                }
            }
            catch (TimeoutException e)
            {
                throw new TimeoutException($"the page did not come; read: {string.Join(" // ", read)}", e);
            }
        }

        /// <summary>Takes the test: the offer and a yes</summary>
        public async Task StartAsync()
        {
            await TalkAsync("em 30 minutos");
            await bot.AnswerQuestAsync(0, ct);
            await SaysAsync("O teste começou: 3 abates em 30 minutos.");
            await WaitAsync("testing");
        }

        /// <summary>The test is passed: the price is paid and the day begins</summary>
        public async Task OrderAsync()
        {
            (await TalkAsync("Passaste no teste.")).Choices.Should().Equal("Pagar 1.000 Yang", "Agora não");
            await bot.AnswerQuestAsync(0, ct);
            await SaysAsync("Já recebi o pagamento");
            await WaitAsync("making");
        }

        public Task AnswerAsync(byte answer) => bot.AnswerQuestAsync(answer, ct);

        public Task WaitAsync(string state) => TestServer.WaitUntilAsync(() => Task.FromResult(Quest.State.Name == state), $"the quest is in '{state}', it is in '{Quest.State.Name}'", ct);

        public Task<ChatOutcoming> SaidAsync(string text) => bot.WaitForAsync<ChatOutcoming>(m => m.Message == text, Timeout, ct);

        public async Task KillOneAsync()
        {
            var dog = server.SpawnMonster(TestServer.WildDog, p.PositionX, p.PositionY + 80);
            await server.OnTheTickAsync(() =>
            {
                dog.Health = 1;
                p.Health = p.GetPoint(EPoint.MAX_HP);
            });
            await bot.WaitForAsync<SpawnCharacter>(m => m.Vid == dog.Vid, Timeout, ct);
            await TestServer.KillAsync(bot, p, dog, ct, (int)dog.Proto.Hp - 1);
        }

        public Task SetFlagAsync(string flag, int value) => server.OnTheTickAsync(() => Quest.State.SetFlag(flag, value));
    }

    /// <summary>The quest that is shipped, with the numbers of the test: another monster, 3 kills, 1,000 yang</summary>
    private static string Script()
    {
        var script = Newcomer.Shipped("horse.quest").ReplaceLineEndings("\n");
        foreach (var (from, to) in new[] { ("savage_archer = 503", $"savage_archer = {TestServer.WildDog}"), ("kill 20 savage_archer", "kill 3 savage_archer"), ("100000", "1000"), ("100.000", "1.000"), ("100,000", "1,000") })
        {
            script.Should().Contain(from);
            script = script.Replace(from, to, StringComparison.Ordinal);
        }

        return script;
    }

    private static async Task<(TestServer Server, Scene Scene)> StartAsync(string account, CancellationToken ct)
    {
        var server = new TestServer { Npcs = [Boy], QuestTexts = new Dictionary<string, string> { ["shipped/horse.quest"] = Script() }, GameSettings = o => o.Quests.RefuseBadTexts = true };
        await server.InitializeAsync();
        return (server, await EnterAsync(server, account, ct));
    }

    private static async Task<Scene> EnterAsync(TestServer server, string account, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(account, account, ct);
        var p = (PlayerEntity)server.Player(account);
        await server.OnTheTickAsync(() =>
        {
            p.Player.Level = 30;
            p.SetPoint(EPoint.GOLD, 5_000);
        });
        var boy = server.SpawnGuard(TestServer.WildDog, p.PositionX + 100, p.PositionY, Boy);
        await bot.WaitForAsync<SpawnCharacter>(m => m.Vid == boy.Vid, Timeout, ct);
        return new Scene(server, bot, p, boy, ct);
    }

    [Fact]
    public async Task TheFirstHorse_TestOwnKillsOnly_ThePriceAtTheOrder_TheSealADayLaterAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("First1", ct);
        await using var _s = server;
        await using var _b = s;
        var p = s.P;

        await s.StartAsync();

        // a friend's kill (a party's) is not his own: it does not count
        await server.OnTheTickAsync(() => p.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.Kill, TestServer.WildDog, Own: false)));
        var one = s.SaidAsync("O teste: 1 de 3 abates.");
        await s.KillOneAsync();
        await one; // the friend's kill left it at 1, not 2
        await s.KillOneAsync();
        var passed = s.SaidAsync("Fizeste o teste! Fala com o Rapaz do Estábulo.");
        await s.KillOneAsync();
        await passed;

        // the order takes the price once and starts the day
        await s.OrderAsync();
        p.Player.Gold.Should().Be(4_000u);
        await s.TalkAsync("Tempo que falta: 2"); // 24 h, or 23 h 59 min
        await server.OnTheTickAsync(() => p.Inventory.Items.Should().NotContain(i => i.ItemId == HorseRules.SealOf(1)));

        // a day later: the seal and the horse
        await s.SetFlagAsync("ready", 1);
        await s.TalkAsync("A Miniatura do teu Cavalo está pronta!");
        await server.OnTheTickAsync(() => p.Inventory.Items.Should().Contain(i => i.ItemId == HorseRules.SealOf(1)));
        p.Player.HorseLevel.Should().Be(1);
        p.Player.Gold.Should().Be(4_000u, "no second charge");
    }

    /// <summary>The archers count for who did most of the damage: a last blow on another's monster gives nothing, and another's last blow on his takes nothing</summary>
    [Fact]
    public async Task TheTest_CountsForWhoDidMostOfTheDamage_WhoeverStrikesLastAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("Most1", ct);
        await using var _s = server;
        await using var _b = s;
        await s.StartAsync();
        var (other, _) = await server.EnterGameAsync("Most2", "Most2", ct);
        await using var _o = other;
        var stranger = (PlayerEntity)server.Player("Most2");
        await server.OnTheTickAsync(() => stranger.Move(s.P.PositionX, s.P.PositionY));

        // the first did all but the last blow, which the second strikes over the connection
        async Task SharedAsync(PlayerEntity most, HeadlessClient lastBot, PlayerEntity last)
        {
            var dog = server.SpawnMonster(TestServer.WildDog, s.P.PositionX, s.P.PositionY + 80);
            await lastBot.WaitForAsync<SpawnCharacter>(m => m.Vid == dog.Vid, Timeout, ct);
            await server.OnTheTickAsync(() =>
            {
                last.Health = last.GetPoint(EPoint.MAX_HP);
                dog.Damage(most, EDamageType.NORMAL, (int)dog.Proto.Hp - 1);
                dog.Dead.Should().BeFalse();
            });
            await TestServer.KillAsync(lastBot, last, dog, ct, (int)dog.Proto.Hp - 1);
            await TestServer.WaitUntilAsync(() => Task.FromResult(dog.Dead), "the dog falls", ct);
        }

        await SharedAsync(stranger, s.Bot, s.P);
        await server.OnTheTickAsync(() => s.Quest.State.GetFlag("kills").Should().Be(0, "he only struck last"));
        var one = s.SaidAsync("O teste: 1 de 3 abates.");
        await SharedAsync(s.P, other, stranger);
        await one;
    }

    [Fact]
    public async Task ATestPassedInTime_StaysPassed_WhoeverSpeaksAfterTheClockAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("First5", ct);
        await using var _s = server;
        await using var _b = s;
        await s.StartAsync();
        for (var i = 0; i < 3; i++) await s.KillOneAsync();

        await s.SetFlagAsync("until", 1); // the 30 minutes ended after the last kill
        await s.OrderAsync();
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
        await s.StartAsync();
        for (var i = 0; i < 3; i++) await s.KillOneAsync();
        await s.OrderAsync();
        await s.SetFlagAsync("ready", 1);
        await s.SetFlagAsync("paid", 700); // what was paid, not what the option says now
        await server.OnTheTickAsync(() => p.GiveHorse(25));

        await s.TalkAsync("Devolvi-te os 700 yang.");

        p.Player.HorseLevel.Should().Be(25, "the better horse is not reset to 1");
        p.Player.Gold.Should().Be(4_700u, "the amount paid is back");
        await server.OnTheTickAsync(() => p.Inventory.Items.Should().NotContain(i => i.ItemId == HorseRules.SealOf(1)));
    }

    [Fact]
    public async Task AKillAfterTheTimeWasPassed_TakesNothingBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("First7", ct);
        await using var _s = server;
        await using var _b = s;
        await s.StartAsync();
        for (var i = 0; i < 3; i++) await s.KillOneAsync();

        await s.SetFlagAsync("until", 1);
        await s.KillOneAsync(); // one more, after the clock: the test is still passed
        await s.OrderAsync();
    }

    [Fact]
    public async Task AtTheYangLimit_TheRefundWaits_NothingIsLostAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("First8", ct);
        await using var _s = server;
        await using var _b = s;
        var p = s.P;
        await s.StartAsync();
        for (var i = 0; i < 3; i++) await s.KillOneAsync();
        await s.OrderAsync();
        await s.SetFlagAsync("ready", 1);
        await server.OnTheTickAsync(() =>
        {
            p.GiveHorse(25);
            p.SetPoint(EPoint.GOLD, 1_999_999_500);
        });

        await s.TalkAsync("Tens yang a mais para receber de volta os 1.000 yang.");

        p.Player.Gold.Should().Be(1_999_999_500u, "nothing was added over the limit");
        await server.OnTheTickAsync(() => p.SetPoint(EPoint.GOLD, 4_000));
        await s.TalkAsync("Devolvi-te os 1.000 yang.");
        p.Player.Gold.Should().Be(5_000u, "and it comes when he holds less");
    }

    [Fact]
    public async Task OneKillShort_TheOrderTakesNothing_Async()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("First2", ct);
        await using var _s = server;
        await using var _b = s;
        await s.StartAsync();
        await s.KillOneAsync();
        await s.KillOneAsync();
        await s.TalkAsync("O teste: 2 de 3 abates."); // asking the order with 2 of 3: only the count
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
        await s.StartAsync();
        await s.KillOneAsync();

        await s.SetFlagAsync("until", 1); // the time ran out long ago
        var failed = s.SaidAsync("O tempo do teste acabou. Podes tentar outra vez.");
        await s.KillOneAsync();
        await failed;

        await s.TalkAsync("outra vez, do zero?"); // offered again, from zero
        await s.AnswerAsync(0);
        await s.SaysAsync("O teste começou: 3 abates em 30 minutos.");
        await s.WaitAsync("testing");
        var one = s.SaidAsync("O teste: 1 de 3 abates.");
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
        await s.StartAsync();
        for (var i = 0; i < 3; i++) await s.KillOneAsync();
        await s.OrderAsync();
        await s.SetFlagAsync("ready", 1);

        await server.OnTheTickAsync(async () =>
        {
            using var move = MoveScope.Begin(MoveReason.GmCommand);
            for (var n = 0; n < 1_000; n++)
            {
                if (!await p.Inventory.PlaceItemAsync(new ItemInstance { ItemId = TestServer.RedPotion, Count = 1, PlayerId = p.Player.Id })) break;
            }
        });

        await s.TalkAsync("Faz espaço na mochila");
        await server.OnTheTickAsync(() => p.Inventory.Items.Should().NotContain(i => i.ItemId == HorseRules.SealOf(1)));
        p.Player.HorseLevel.Should().Be(0);

        await server.OnTheTickAsync(() => p.Inventory.Items.Where(i => i.ItemId == TestServer.RedPotion).ToList().ForEach(i => p.Inventory.RemoveItem(i)));
        await s.TalkAsync("A Miniatura do teu Cavalo está pronta!");
        await server.OnTheTickAsync(() => p.Inventory.Items.Should().ContainSingle(i => i.ItemId == HorseRules.SealOf(1)));
    }

    /// <summary>What the quest saved before it was a script is read as it is: each player goes on where he was</summary>
    [Fact]
    public async Task EverySavedState_OfTheQuestBeforeItWasAScript_PlaysOnAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, s) = await StartAsync("First9", ct);
        await using var _s = server;
        var now = s.Quest.Now;
        async Task SavedAsync(string state, byte horse, params (string, int)[] flags)
        {
            await server.OnTheTickAsync(() =>
            {
                s.P.GiveHorse(horse);
                s.Quest.State.SetName(state);
                foreach (var flag in (string[])["kills", "until", "ready", "paid"]) s.Quest.State.SetFlag(flag, 0);
                foreach (var (flag, value) in flags) s.Quest.State.SetFlag(flag, value);
            });
            await s.DisposeAsync();
            await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("First9") is null), "he left", ct);
            s = await EnterAsync(server, "First9", ct);
        }

        await SavedAsync("", 0, ("kills", 0), ("until", 0)); // he failed once
        await s.TalkAsync("em 30 minutos");
        await s.AnswerAsync(1);
        s.Quest.State.Name.Should().BeEmpty();

        await SavedAsync("testing", 0, ("kills", 2), ("until", now + 1_500));
        await s.TalkAsync("O teste: 2 de 3 abates.");
        var passed = s.SaidAsync("Fizeste o teste! Fala com o Rapaz do Estábulo.");
        await s.KillOneAsync();
        await passed;

        await SavedAsync("testing", 0, ("kills", 2), ("until", now - 60)); // the time ended while he was away
        await s.WaitAsync("failed");

        await SavedAsync("testing", 0, ("kills", 3), ("until", now - 60)); // passed in time
        await s.OrderAsync();
        s.P.Player.Gold.Should().Be(4_000u);

        await SavedAsync("making", 0, ("ready", now + 7_100), ("paid", 700));
        await s.TalkAsync("Tempo que falta: 1 h");

        await SavedAsync("making", 25, ("ready", now - 1), ("paid", 700));
        await s.TalkAsync("Devolvi-te os 700 yang.");
        s.P.Player.Gold.Should().Be(5_700u);
        s.P.Player.HorseLevel.Should().Be(25);
        await server.OnTheTickAsync(() => (s.Quest.State.Name, s.Quest.State.GetFlag("paid")).Should().Be(("done", 0)));

        await SavedAsync("making", 0, ("ready", now - 1), ("paid", 700));
        await s.TalkAsync("A Miniatura do teu Cavalo está pronta!");
        s.P.Player.Gold.Should().Be(5_000u);
        s.P.Player.HorseLevel.Should().Be(1);

        await SavedAsync("done", 1, ("paid", 700)); // it was never taken away before
        s.Quest.State.Name.Should().Be("done");
        await s.DisposeAsync();
    }
}

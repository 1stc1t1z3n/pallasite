using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// QC-08, D1 "The Dusk Patrol" (sino_d1) with the real files (the definition and the texts): the round is accepted, thirty wolves of the level, the reward, "done today", and open
/// again after the daily reset (the clock of the server is moved a day).
/// </summary>
public sealed class DailyPatrolQuestTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private sealed class Clock : TimeProvider
    {
        public TimeSpan Ahead { get; set; }
        public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2030, 3, 1, 12, 0, 0, TimeSpan.Zero) + Ahead;
    }

#pragma warning disable CA1849, VSTHRD103 // a test seed read, before the server starts
    private static TestServer NewServer(Clock clock)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "content", "quests", "sino_d1.quest"))) dir = dir.Parent;
        var root = Path.Combine(dir?.FullName ?? throw new FileNotFoundException("content/quests/sino_d1.quest"), "content", "quests");
        return new TestServer
        {
            ExtraExperience = string.Concat(Enumerable.Range(6, 14).Select(i => $"{i * 1000}\n")),
            Npcs = [DailyPatrol.Captain, BellRings.Smith],
            Copies = [DailyPatrol.GreyAlpha, 105, 106, 109],
            QuestTexts = new Dictionary<string, string>
            {
                ["shipped/sino_d1.quest"] = File.ReadAllText(Path.Combine(root, "sino_d1.quest")),
                ["shipped/sino_07.json"] = """{ "back": { "pt": "Volta.", "en": "Back." }, "w.step": { "pt": "Lobos", "en": "Wolves" } }""", // M7 must be on to be done: a quest of its own id, the smallest that is valid
                ["shipped/sino_07.quest.json"] = """{ "format": 1, "id": "sino_07", "npcs": { "captain": 20355 }, "start": { "npc": "captain", "ask": false }, "steps": [{ "id": "run", "kind": "all", "turnIn": { "npc": "captain", "text": "back" }, "steps": [{ "id": "wolves", "kind": "kill", "monsters": [107], "count": 1, "shows": { "text": "w.step", "kind": "monster" } }] }] }""",
                ["shipped/sino_06.json"] = "{}",
                ["shipped/sino_05.json"] = "{}",
            },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            ReplaceServices = s => s.AddSingleton<TimeProvider>(clock),
        };
    }
#pragma warning restore CA1849, VSTHRD103

    [Fact]
    public async Task AcceptThirty_ThePay_DoneToday_AndOpenAgainAfterTheResetAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = new Clock();
        await using var server = NewServer(clock);
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("alfa", "Alfa", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Alfa");
        var captain = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, DailyPatrol.Captain);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == captain.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 16);
            player.QuestOf(BellRings.Id).State.SetName("done");
        });
        var quest = player.QuestOf(DailyPatrol.Id);

        async Task<QuestPage> ClickAsync(string expected)
        {
            await bot.SendAsync(new ClickNpc { Vid = captain.Vid }, ct);
            while (true)
            {
                var page = await bot.ReadQuestAsync(Timeout, ct); // a page left over from the dialog before is skipped
                if (page.Text.Contains(expected, StringComparison.Ordinal)) return page;
            }
        }

        (await ClickAsync("30 Lobos Alfa Cinza")).Text.Should().Contain("30 Lobos Alfa Cinza");
        await bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(quest.State.Name == "run"), "the quest is accepted", ct);
        await server.OnTheTickAsync(() => quest.State.GetFlag("kind").Should().Be(107, "the state and its flags moved in one step"));

        await server.OnTheTickAsync(() => quest.State.SetFlag("kills", 29));
        var wolf = server.SpawnMonster(DailyPatrol.GreyAlpha, player.PositionX, player.PositionY + 80);
        await bot.WaitForAsync<SpawnCharacter>(c => c.Vid == wolf.Vid, Timeout, ct);
        await server.OnTheTickAsync(() => wolf.Damage(player, EDamageType.NORMAL, int.MaxValue));
        await server.WaitOnTheTickAsync(() => quest.State.GetFlag("kills") == 30, "thirty kills", ct);

        (await ClickAsync("Ronda feita")).Text.Should().Contain("Ronda feita");
        await bot.ContinueQuestAsync(ct);
        quest.State.Name.Should().Be("rest");
        await server.OnTheTickAsync(() => player.Inventory.Items.Where(i => i.ItemId == DailyPatrol.RedPotion).Sum(i => (int)i.Count).Should().Be(5));

        (await ClickAsync("Já fizeste a ronda de hoje")).Text.Should().Contain("Já fizeste a ronda de hoje");
        await bot.ContinueQuestAsync(ct);
        quest.State.Name.Should().Be("rest");

        clock.Ahead = TimeSpan.FromDays(1);
        (await ClickAsync("30")).Text.Should().Contain("30");
        await bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(quest.State.Name == "run"), "the quest is accepted", ct);
        await server.OnTheTickAsync(() => quest.State.GetFlag("kills").Should().Be(0, "a new round counts from nothing"));
    }

    [Theory]
    [InlineData(10, 105, "Lobos Alfa Azuis")]
    [InlineData(13, 106, "Lobos Cinza")]
    [InlineData(16, 107, "Lobos Alfa Cinza")]
    public async Task TheMonsterOfTheRound_FollowsTheLevelAsync(int level, int kind, string called)
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, captain) = await EnterAsync(new Clock(), level, ct);
        await using var _ = server;
        await using var __ = bot;
        await bot.SendAsync(new ClickNpc { Vid = captain.Vid }, ct);
        (await bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain(called);
        await bot.AnswerQuestAsync(0, ct);
        await server.WaitOnTheTickAsync(() => player.QuestOf(DailyPatrol.Id).State.GetFlag("kind") == kind, "the monster of the round is chosen", ct);

        await server.OnTheTickAsync(() => player.SetPoint(EPoint.LEVEL, 20)); // the names stay the ones of the round
        await bot.SendAsync(new ClickNpc { Vid = captain.Vid }, ct);
        var page = await bot.ReadQuestAsync(Timeout, ct);
        while (page.Text.Length == 0) page = await bot.ReadQuestAsync(Timeout, ct); // the end of the dialog before
        page.Text.Should().Contain(called).And.Contain("faltam: 30");
    }

    /// <summary>Every state the class saved (a name and its flags) is read by the file and played on from</summary>
    [Theory]
    [InlineData("run", 0, 0, "que faltam: 30")]
    [InlineData("run", 29, 0, "que faltam: 1")]
    [InlineData("rest", 0, 0, "30 Lobos")] // never done: open
    [InlineData("rest", 0, -1, "Já fizeste a ronda de hoje")] // done today (-1: the day of the server's today)
    [InlineData("done", 0, 0, "Já fizeste a ronda de hoje")] // saved as done before it was daily: his day is today
    public async Task ASavedPatrol_PlaysOnFromItsStateAsync(string name, int kills, int day, string expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, captain) = await EnterAsync(new Clock(), 16, ct);
        await using var _ = server;
        await using var __ = bot;
        var quest = player.QuestOf(DailyPatrol.Id);
        await server.OnTheTickAsync(() => quest.State.TryTransition("", name, ("kills", kills), ("kind", 107), ("day", day < 0 ? player.QuestDay : day)));
        await bot.SendAsync(new ClickNpc { Vid = captain.Vid }, ct);
        (await bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain(expected);
        if (name == "done") quest.State.Name.Should().Be("rest");
    }

    private static async Task<(TestServer, HeadlessClient, PlayerEntity, MonsterEntity)> EnterAsync(Clock clock, int level, CancellationToken ct)
    {
        var server = NewServer(clock);
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("alfa", "Alfa", ct);
        var player = (PlayerEntity)server.Player("Alfa");
        var captain = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, DailyPatrol.Captain);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == captain.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, (uint)level);
            player.QuestOf(BellRings.Id).State.SetName("done");
        });
        return (server, bot, player, captain);
    }

    [Fact]
    public async Task ARunSavedWithTheKindOfTheLevel_CountsAnotherMonsterOfThatEntryAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (server, bot, player, _) = await EnterAsync(new Clock(), 10, ct);
        await using var _s = server;
        await using var __ = bot;
        var quest = player.QuestOf(DailyPatrol.Id);
        await server.OnTheTickAsync(() => quest.State.TryTransition("", "run", ("kills", 0), ("kind", 105), ("day", 0)));
        var wolf = server.SpawnMonster(109, player.PositionX, player.PositionY + 80);
        await bot.WaitForAsync<SpawnCharacter>(c => c.Vid == wolf.Vid, Timeout, ct);

        await server.OnTheTickAsync(() => wolf.Damage(player, EDamageType.NORMAL, int.MaxValue));

        await server.WaitOnTheTickAsync(() => quest.State.GetFlag("kills") == 1, "a 109 counts for the kind 105", ct);
    }
}

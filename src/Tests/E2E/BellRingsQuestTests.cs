using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// QC-07, M7 "The Bell Rings Again" (sino_07) with the real text files: the Smith gives the clapper, fifteen Alpha Grey Wolves, the Captain rings the bell,
/// the players of the map read it once, the flag of the kingdom goes up and the reward is paid (QM-09).
/// </summary>
public sealed class BellRingsQuestTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private const uint SecondKind = 177;

#pragma warning disable CA1849, VSTHRD103 // a test seed read, before the server starts
    private static TestServer NewServer()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "content", "quests", "sino_07.quest"))) dir = dir.Parent;
        var root = Path.Combine(dir?.FullName ?? throw new FileNotFoundException("content/quests/sino_07.quest"), "content", "quests");
        return new TestServer
        {
            ExtraExperience = "6000\n8000\n9000\n10000\n11000\n12000\n13000\n14000\n15000\n16000\n17000\n18000\n19000\n20000\n",
            Npcs = [BellRings.Smith, BellRings.Captain],
            Copies = [BellRings.AlphaGreyWolf, SecondKind],
            QuestTexts = new Dictionary<string, string>
            {
                ["shipped/sino_07.quest"] = File.ReadAllText(Path.Combine(root, "sino_07.quest")),
                ["shipped/sino_06.json"] = """{ "back": { "pt": "Volta.", "en": "Back." }, "w.step": { "pt": "Lobos", "en": "Wolves" } }""", // M6 must be on to be done: a quest of its own id, the smallest that is valid
                ["shipped/sino_06.quest.json"] = $$"""{ "format": 1, "id": "sino_06", "npcs": { "captain": 20355 }, "start": { "npc": "captain", "ask": false }, "steps": [{ "id": "run", "kind": "all", "turnIn": { "npc": "captain", "text": "back" }, "steps": [{ "id": "wolves", "kind": "kill", "monsters": [{{BellRings.AlphaGreyWolf}}], "count": 1, "shows": { "text": "w.step", "kind": "monster" } }] }] }""",
                ["shipped/sino_05.json"] = "{}",
            },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
        };
    }
#pragma warning restore CA1849, VSTHRD103

    private sealed record Scene(HeadlessClient Bot, PlayerEntity Player, MonsterEntity Smith, MonsterEntity Captain, Quest Quest);

    private static async Task<Scene> EnterAsync(TestServer server, string login, string name, uint level, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(login, name, ct);
        var player = (PlayerEntity)server.Player(name);
        var smith = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, BellRings.Smith);
        var captain = server.SpawnGuard(TestServer.WildDog, player.PositionX, player.PositionY + 100, BellRings.Captain);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == captain.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, level);
            player.QuestOf(CaptainsTrial.Id).State.SetName("done");
        });
        return new Scene(bot, player, smith, captain, player.QuestOf(BellRings.Id));
    }

    private static async Task<QuestPage> TalkAsync(Scene s, MonsterEntity npc, string expected, CancellationToken ct)
    {
        await s.Bot.SendAsync(new ClickNpc { Vid = npc.Vid }, ct);
        var seen = new List<string>();
        while (true)
        {
            QuestPage page;
            try { page = await s.Bot.ReadQuestAsync(Timeout, ct); }
            catch (TimeoutException) { throw new TimeoutException("pages seen: " + string.Join(" || ", seen)); }
            if (page.Text.Contains(expected, StringComparison.Ordinal)) return page;
            seen.Add(page.Text + " / " + string.Join(",", page.Choices));
        }
    }

    private static async Task KillAsync(TestServer server, Scene s, uint kind, CancellationToken ct)
    {
        var wolf = server.SpawnMonster(kind, s.Player.PositionX, s.Player.PositionY + 80);
        await s.Bot.WaitForAsync<SpawnCharacter>(c => c.Vid == wolf.Vid, Timeout, ct);
        await server.OnTheTickAsync(() => wolf.Damage(s.Player, EDamageType.NORMAL, int.MaxValue));
    }

    [Fact]
    public async Task TheClapper_FifteenWolves_TheBellAndTheNoticeOfTheMap_PayAndCountAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, "alfa", "Alfa", BellRings.MinimumLevel, ct);
        await using var a = s.Bot;
        var (watcher, _) = await server.EnterGameAsync("beta", "Beta", ct);
        await using var b = watcher;
        var flags = server.Services.GetRequiredService<ServerFlags>();
        var flag = BellRings.BellFlag(s.Player.Empire);

        (await TalkAsync(s, s.Smith, "Aqui está", ct)).Should().NotBeNull();
        await s.Bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "hunt"), "the quest is accepted", ct);
        await server.OnTheTickAsync(() => s.Quest.State.GetFlag("new_clapper").Should().Be(1));

        await server.OnTheTickAsync(() => s.Quest.State.SetFlag("wolves", 12));
        await KillAsync(server, s, BellRings.AlphaGreyWolf, ct);
        await KillAsync(server, s, SecondKind, ct);
        await server.WaitOnTheTickAsync(() => s.Quest.State.GetFlag("wolves") == 14, "fourteen wolves", ct);
        (await TalkAsync(s, s.Captain, "que faltam: 1", ct)).Should().NotBeNull();
        await s.Bot.ContinueQuestAsync(ct);
        s.Quest.State.Name.Should().Be("hunt");

        await KillAsync(server, s, BellRings.AlphaGreyWolf, ct);
        await server.WaitOnTheTickAsync(() => s.Quest.State.GetFlag("wolves") == 15, "fifteen wolves", ct);
        var heard = watcher.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.NOTICE && m.Message.Contains("voltou a tocar", StringComparison.Ordinal), Timeout, ct);
        (await TalkAsync(s, s.Captain, "É este", ct)).HasNext.Should().BeTrue();
        await s.Bot.ContinueQuestAsync(ct);
        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Ouviste");
        await s.Bot.ContinueQuestAsync(ct);
        await heard;

        s.Quest.State.Name.Should().Be("done");
        await server.OnTheTickAsync(() => flags.Get(flag).Should().Be(1));
        await server.OnTheTickAsync(() => s.Player.Inventory.Items.Where(i => i.ItemId == BellRings.RedPotion).Sum(i => (int)i.Count).Should().Be(20));
        await server.OnTheTickAsync(() => s.Player.Inventory.Items.Where(i => i.ItemId == BellRings.BluePotion).Sum(i => (int)i.Count).Should().Be(10));

        await s.Bot.SendAsync(new ClickNpc { Vid = s.Smith.Vid }, ct); // done: neither the Smith nor the Captain has more to say to him
        await s.Bot.SendAsync(new ClickNpc { Vid = s.Captain.Vid }, ct);
        await Task.Delay(300, ct);
        s.Bot.TryTake<QuestPage>(_ => true, out var _).Should().BeFalse();
    }

    [Fact]
    public async Task UnderTheLevel_TheSmithSaysSo_AndNothingStartsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, "alfa", "Alfa", BellRings.MinimumLevel - 1, ct);
        await using var a = s.Bot;

        (await TalkAsync(s, s.Smith, "nível 16", ct)).Should().NotBeNull();
        await s.Bot.ContinueQuestAsync(ct);
        s.Quest.State.Name.Should().BeEmpty();

        await server.OnTheTickAsync(() => s.Player.SetPoint(EPoint.LEVEL, BellRings.MinimumLevel));
        (await TalkAsync(s, s.Smith, "Aqui está", ct)).Should().NotBeNull();
        await s.Bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "hunt"), "the quest is accepted", ct);
    }

    [Fact]
    public async Task TwoBellsInTheSameMinute_AreOneNoticeToTheMap_ButBothCountAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var one = await EnterAsync(server, "alfa", "Alfa", BellRings.MinimumLevel, ct);
        await using var a = one.Bot;
        var two = await EnterAsync(server, "beta", "Beta", BellRings.MinimumLevel, ct);
        await using var b = two.Bot;
        var flags = server.Services.GetRequiredService<ServerFlags>();
        foreach (var s in new[] { one, two })
        {
            await server.OnTheTickAsync(() => { s.Quest.State.SetName("hunt"); s.Quest.State.SetFlag("wolves", BellRings.Wolves); });
            (await TalkAsync(s, s.Captain, "É este", ct)).Should().NotBeNull();
            await s.Bot.ContinueQuestAsync(ct);
            (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Ouviste");
            await s.Bot.ContinueQuestAsync(ct);
        }

        await Task.Delay(300, ct);
        var notices = 0;
        while (one.Bot.TryTake<ChatOutcoming>(m => m.MessageType == ChatMessageType.NOTICE && m.Message.Contains("voltou a tocar", StringComparison.Ordinal), out var _)) notices++;
        notices.Should().Be(1);
        await server.OnTheTickAsync(() => flags.Get(BellRings.BellFlag(one.Player.Empire)).Should().Be(2));
    }

    /// <summary>A quest with no texts says nothing to the map, not the name of a text, and does not use up the minute of the others</summary>
    [Fact]
    public async Task AQuestWithNoTexts_SaysNothingToTheMapAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var one = await EnterAsync(server, "alfa", "Alfa", BellRings.MinimumLevel, ct);
        await using var a = one.Bot;
        var two = await EnterAsync(server, "beta", "Beta", BellRings.MinimumLevel, ct);
        await using var b = two.Bot;
        await server.OnTheTickAsync(() => one.Quest.Files = null);

        foreach (var (s, says) in new[] { (one, "captain.fits"), (two, "É este") })
        {
            await server.OnTheTickAsync(() => { s.Quest.State.SetName("hunt"); s.Quest.State.SetFlag("wolves", BellRings.Wolves); });
            (await TalkAsync(s, s.Captain, says, ct)).Should().NotBeNull();
        }

        var heard = await b.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.NOTICE, Timeout, ct);
        heard.Message.Should().Contain("voltou a tocar", "it is the first notice of the map");
    }

    [Fact]
    public async Task AFullBag_RingsNothing_AndWithRoomOneClickRingsOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, "alfa", "Alfa", BellRings.MinimumLevel, ct);
        await using var a = s.Bot;
        var (watcher, _) = await server.EnterGameAsync("beta", "Beta", ct);
        await using var b = watcher;
        var flags = server.Services.GetRequiredService<ServerFlags>();
        var flag = BellRings.BellFlag(s.Player.Empire);
        await server.OnTheTickAsync(() => { s.Quest.State.SetName("hunt"); s.Quest.State.SetFlag("wolves", BellRings.Wolves); });
        var filler = new List<Pallasite.API.Core.Models.ItemInstance>();
        foreach (var kind in new[] { TestServer.Sword, TestServer.RedPotion }) // the big ones first, then single cells until none is left
        {
            while (true)
            {
                try { filler.Add(await server.GiveItemAsync(s.Player, kind)); }
                catch (InvalidOperationException) { break; } // no place left for another one
            }
        }

        (await TalkAsync(s, s.Captain, "espaço", ct)).Should().NotBeNull();
        await s.Bot.ContinueQuestAsync(ct);
        await Task.Delay(300, ct);
        s.Quest.State.Name.Should().Be("hunt");
        await server.OnTheTickAsync(() => flags.Get(flag).Should().Be(0));
        watcher.TryTake<ChatOutcoming>(m => m.MessageType == ChatMessageType.NOTICE, out var heard).Should().BeFalse("a refused reward rings nothing");

        await server.OnTheTickAsync(() =>
        {
            foreach (var item in filler) s.Player.Inventory.RemoveItem(item);
        });
        (await TalkAsync(s, s.Captain, "É este", ct)).Should().NotBeNull();
        await s.Bot.ContinueQuestAsync(ct);
        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Ouviste");
        await s.Bot.ContinueQuestAsync(ct);
        await watcher.WaitForAsync<ChatOutcoming>(m => m.MessageType == ChatMessageType.NOTICE && m.Message.Contains("voltou a tocar", StringComparison.Ordinal), Timeout, ct);
        await server.OnTheTickAsync(() => flags.Get(flag).Should().Be(1));
    }

    /// <summary>Every state the class saved (a name and its flag) is read by the file and played on from</summary>
    [Theory]
    [InlineData("hunt", 0, "que faltam: 15")]
    [InlineData("hunt", 7, "que faltam: 8")]
    [InlineData("hunt", 15, "É este")]
    [InlineData("done", 15, null)]
    public async Task ASavedRun_PlaysOnFromItsFlagsAsync(string name, int wolves, string? expected)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, "alfa", "Alfa", BellRings.MinimumLevel, ct);
        await using var a = s.Bot;
        await server.OnTheTickAsync(() => s.Quest.State.TryTransition("", name, ("wolves", wolves), ("new_clapper", 1)));

        if (expected is null)
        {
            await s.Bot.SendAsync(new ClickNpc { Vid = s.Captain.Vid }, ct);
            var silent = async () => await s.Bot.ReadQuestAsync(TimeSpan.FromSeconds(1), ct);
            await silent.Should().ThrowAsync<TimeoutException>();
            await server.OnTheTickAsync(() => s.Player.Inventory.Items.Where(i => i.ItemId == BellRings.RedPotion).Should().BeEmpty("a done quest pays nothing again"));
            return;
        }

        await TalkAsync(s, s.Captain, expected, ct);
        await s.Bot.ContinueQuestAsync(ct);
        if (wolves < BellRings.Wolves)
        {
            s.Quest.State.Name.Should().Be("hunt");
            await server.OnTheTickAsync(() => s.Quest.State.GetFlag("wolves").Should().Be(wolves, "what he had stays"));
            return;
        }

        await s.Bot.ReadQuestAsync(Timeout, ct);
        await s.Bot.ContinueQuestAsync(ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "done"), "the saved run is paid", ct);
    }

    [Fact]
    public async Task AnAnswerOfAccept_AsksAgainTheLevel_WhichFellWhileHeRead()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, "alfa", "Alfa", BellRings.MinimumLevel, ct);
        await using var a = s.Bot;

        (await TalkAsync(s, s.Smith, "Aqui está", ct)).Choices.Should().NotBeEmpty();
        await server.OnTheTickAsync(() => s.Player.SetPoint(EPoint.LEVEL, BellRings.MinimumLevel - 1)); // while he read
        await s.Bot.AnswerQuestAsync(0, ct);
        var said = await s.Bot.ReadQuestAsync(Timeout, ct);

        said.Text.Should().NotBeEmpty("he reads why the offer is gone, not silence");
        s.Quest.State.Name.Should().BeEmpty("the level the offer asked is asked again");
    }
}

using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// QC-06, M6 "The Captain's Trial" (sino_06) played with the shipped script: a duel finished against a character of another account, twenty Grey
/// Wolves of both kinds, and the Captain's reward.
/// </summary>
public sealed class CaptainsTrialQuestTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private const uint SecondKind = 176;

#pragma warning disable CA1849, VSTHRD103 // a test seed read, before the server starts
    private static TestServer NewServer()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "content", "quests", "sino_06.quest"))) dir = dir.Parent;
        var root = Path.Combine(dir?.FullName ?? throw new FileNotFoundException("content/quests/sino_06.quest"), "content", "quests");
        return new TestServer
        {
            ExtraExperience = "6000\n8000\n9000\n10000\n11000\n12000\n13000\n",
            Npcs = [CaptainsTrial.Captain, CrackedClapper.Smith],
            Copies = [CaptainsTrial.GreyWolf, SecondKind, FallenStone.Stone],
            QuestTexts = new Dictionary<string, string>
            {
                ["shipped/sino_06.quest"] = File.ReadAllText(Path.Combine(root, "sino_06.quest")),
                ["shipped/sino_05.quest"] = File.ReadAllText(Path.Combine(root, "sino_05.quest")), // M5 must be on to be done
                ["shipped/sino_04.json"] = """{ "back": { "pt": "Volta.", "en": "Back." }, "w.step": { "pt": "Pedras", "en": "Stones" } }""", // M4 must be on to be done: a quest of its own id, the smallest that is valid
                ["shipped/sino_04.quest.json"] = $$"""{ "format": 1, "id": "sino_04", "npcs": { "smith": 20016 }, "start": { "npc": "smith" }, "steps": [{ "id": "gather", "kind": "kill", "monsters": [{{FallenStone.Stone}}], "count": 1, "shows": { "text": "w.step", "kind": "monster" }, "turnIn": { "npc": "smith", "text": "back" } }] }""",
            },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
        };
    }
#pragma warning restore CA1849, VSTHRD103

    private sealed record Scene(HeadlessClient A, PlayerEntity PlayerA, HeadlessClient B, PlayerEntity PlayerB, MonsterEntity Captain, Pallasite.Game.Quest.Quest Quest);

    private static async Task<Scene> EnterAsync(TestServer server, CancellationToken ct)
    {
        var (a, _) = await server.EnterGameAsync("alfa", "Alfa", ct);
        var (b, _) = await server.EnterGameAsync("beta", "Beta", ct);
        var pa = (PlayerEntity)server.Player("Alfa");
        var pb = (PlayerEntity)server.Player("Beta");
        var captain = server.SpawnGuard(TestServer.WildDog, pa.PositionX + 100, pa.PositionY, CaptainsTrial.Captain);
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == captain.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            pa.SetPoint(EPoint.LEVEL, CaptainsTrial.MinimumLevel);
            pb.SetPoint(EPoint.LEVEL, CaptainsTrial.MinimumLevel);
            pa.QuestOf(FallenStone.Id).State.SetName("done");
        });
        return new Scene(a, pa, b, pb, captain, pa.QuestOf(CaptainsTrial.Id));
    }

    private static async Task<QuestPage> TalkAsync(Scene s, string expected, CancellationToken ct)
    {
        await s.A.SendAsync(new ClickNpc { Vid = s.Captain.Vid }, ct);
        var seen = new List<string>();
        while (true)
        {
            QuestPage page;
            try { page = await s.A.ReadQuestAsync(Timeout, ct); }
            catch (TimeoutException) { throw new TimeoutException("pages seen: " + string.Join(" || ", seen)); }
            if (page.Text.Contains(expected, StringComparison.Ordinal)) return page;
            seen.Add(page.Text + " / " + string.Join(",", page.Choices));
        }
    }

    /// <summary>The two duel and the second dies at the hand of the first, or the first at the hand of the second</summary>
    private static async Task DuelAsync(TestServer server, Scene s, CancellationToken ct, bool lost = false)
    {
        await s.A.ChatAsync("/pvp Beta", ct);
        await s.B.WaitForAsync<Pvp>(p => p.Mode == 1, Timeout, ct);
        await s.B.ChatAsync("/pvp Alfa", ct);
        await s.A.WaitForAsync<Pvp>(p => p.Mode == 2, Timeout, ct);
        await server.OnTheTickAsync(() => (lost ? s.PlayerA : s.PlayerB).Damage(lost ? s.PlayerB : s.PlayerA, EDamageType.NORMAL, int.MaxValue));
        await Task.Delay(300, ct);
    }

    private static async Task KillAsync(TestServer server, Scene s, uint kind, CancellationToken ct)
    {
        var wolf = server.SpawnMonster(kind, s.PlayerA.PositionX, s.PlayerA.PositionY + 80);
        await s.A.WaitForAsync<SpawnCharacter>(c => c.Vid == wolf.Vid, Timeout, ct);
        await server.OnTheTickAsync(() => wolf.Damage(s.PlayerA, EDamageType.NORMAL, int.MaxValue));
    }

    [Fact]
    public async Task ADuelAndTwentyWolvesOfBothKinds_PayTheCaptainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var a = s.A;
        await using var b = s.B;

        (await TalkAsync(s, "duelo", ct)).HasNext.Should().BeTrue();
        await s.A.ContinueQuestAsync(ct);
        (await s.A.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("20");
        await s.A.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "run"), "the quest is accepted", ct);

        await server.OnTheTickAsync(() => s.Quest.State.SetFlag("wolves", 17));
        await KillAsync(server, s, CaptainsTrial.GreyWolf, ct);
        await KillAsync(server, s, SecondKind, ct);
        await KillAsync(server, s, SecondKind, ct);
        await server.WaitOnTheTickAsync(() => s.Quest.State.GetFlag("wolves") == 20, "twenty wolves", ct);
        (await TalkAsync(s, "duelo", ct)).Text.Should().Contain("Ainda não acabaste");
        await s.A.ContinueQuestAsync(ct);
        s.Quest.State.Name.Should().Be("run");

        await DuelAsync(server, s, ct);
        await server.OnTheTickAsync(() => s.Quest.State.GetFlag("duel").Should().Be(1));
        (await TalkAsync(s, "Não caíste", ct)).Should().NotBeNull();
        await s.A.ContinueQuestAsync(ct);
        s.Quest.State.Name.Should().Be("done");
        await server.OnTheTickAsync(() => s.PlayerA.Inventory.Items.Where(i => i.ItemId == CaptainsTrial.Cape).Sum(i => (int)i.Count).Should().Be(5));
    }

    [Fact]
    public async Task ADuelWithACharacterOfTheSameAccount_DoesNotCountAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var a = s.A;
        await using var b = s.B;
        await server.OnTheTickAsync(() =>
        {
            s.Quest.State.SetName("run");
            s.PlayerB.Player.AccountId = s.PlayerA.Player.AccountId;
        });

        await DuelAsync(server, s, ct);

        await server.OnTheTickAsync(() => s.Quest.State.GetFlag("duel").Should().Be(0, "a friend of the same account earns nothing"));
    }

    /// <summary>The Captain says it: to win or to lose counts the same. A player under level 10 is no opponent</summary>
    [Theory]
    [InlineData(10, 1)]
    [InlineData(9, 0)]
    public async Task ALostDuel_Counts_WhenTheOtherHasTheLevelAsync(byte level, int counted)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var a = s.A;
        await using var b = s.B;
        await server.OnTheTickAsync(() =>
        {
            s.Quest.State.SetName("run");
            s.PlayerB.SetPoint(EPoint.LEVEL, level);
        });

        await DuelAsync(server, s, ct, lost: true);

        s.PlayerA.Dead.Should().BeTrue("he lost it");
        await server.OnTheTickAsync(() => s.Quest.State.GetFlag("duel").Should().Be(counted));
    }

    [Fact]
    public async Task UnderLevel12_TheCaptainSaysSo_AndNothingStarts_At12TheNextClickStartsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var a = s.A;
        await using var b = s.B;
        await server.OnTheTickAsync(() => s.PlayerA.SetPoint(EPoint.LEVEL, CaptainsTrial.MinimumLevel - 1));

        (await TalkAsync(s, "verde", ct)).Text.Should().Contain("nível 12");
        await s.A.ContinueQuestAsync(ct);
        s.Quest.State.Name.Should().BeEmpty("nothing started");

        await server.OnTheTickAsync(() => s.PlayerA.SetPoint(EPoint.LEVEL, CaptainsTrial.MinimumLevel));
        await TalkAsync(s, "duelo", ct);
        await s.A.ContinueQuestAsync(ct);
        await s.A.ReadQuestAsync(Timeout, ct);
        await s.A.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "run"), "the accepted quest runs", ct);
    }

    /// <summary>Every state the class saved (a name and its flags) is read by the file and played on from: the step he was in, the count and the duel kept</summary>
    [Theory]
    [InlineData(0, 0, "run")]
    [InlineData(1, 19, "run")]
    [InlineData(0, 20, "run")]
    [InlineData(1, 20, "done")]
    public async Task ASavedRun_PlaysOnFromItsFlagsAsync(int duel, int wolves, string after)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var a = s.A;
        await using var b = s.B;
        await server.OnTheTickAsync(() =>
        {
            s.Quest.State.SetName("run");
            s.Quest.State.SetFlag("duel", duel);
            s.Quest.State.SetFlag("wolves", wolves);
        });

        await TalkAsync(s, after == "done" ? "Não caíste" : duel == 0 ? "Ainda não acabaste" : "que faltam", ct);
        await s.A.ContinueQuestAsync(ct);
        s.Quest.State.Name.Should().Be(after);
        await server.OnTheTickAsync(() => (s.Quest.State.GetFlag("duel"), s.Quest.State.GetFlag("wolves")).Should().Be((duel, wolves), "what he had stays"));
    }

    [Fact]
    public async Task ADoneQuest_IsSilent_AndPaysNothingAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var a = s.A;
        await using var b = s.B;
        await server.OnTheTickAsync(() => s.Quest.State.SetName("done"));

        await s.A.SendAsync(new ClickNpc { Vid = s.Captain.Vid }, ct);
        var silent = async () => await s.A.ReadQuestAsync(TimeSpan.FromSeconds(1), ct);
        await silent.Should().ThrowAsync<TimeoutException>();
        await server.OnTheTickAsync(() => s.PlayerA.Inventory.Items.Where(i => i.ItemId == CaptainsTrial.Cape).Should().BeEmpty());
    }
}

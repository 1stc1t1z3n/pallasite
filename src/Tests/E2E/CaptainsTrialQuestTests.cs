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
/// QC-06, M6 "The Captain's Trial" (sino_06) played with the real text file: a duel finished against a character of another account, twenty Grey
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
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "content", "quests", "sino_06.json"))) dir = dir.Parent;
        var root = Path.Combine(dir?.FullName ?? throw new FileNotFoundException("content/quests/sino_06.json"), "content", "quests");
        return new TestServer
        {
            ExtraExperience = "6000\n8000\n9000\n10000\n11000\n12000\n13000\n",
            Npcs = [CaptainsTrialQuest.Captain, CrackedClapperQuest.Smith],
            Copies = [CaptainsTrialQuest.GreyWolf, SecondKind],
            QuestTexts = new Dictionary<string, string>
            {
                ["shipped/sino_06.json"] = File.ReadAllText(Path.Combine(root, "sino_06.json")),
                ["shipped/sino_05.json"] = "{}", // M5 must be on to be done
            },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
        };
    }
#pragma warning restore CA1849, VSTHRD103

    private sealed record Scene(HeadlessClient A, PlayerEntity PlayerA, HeadlessClient B, PlayerEntity PlayerB, MonsterEntity Captain, CaptainsTrialQuest Quest);

    private static async Task<Scene> EnterAsync(TestServer server, CancellationToken ct)
    {
        var (a, _) = await server.EnterGameAsync("alfa", "Alfa", ct);
        var (b, _) = await server.EnterGameAsync("beta", "Beta", ct);
        var pa = (PlayerEntity)server.Player("Alfa");
        var pb = (PlayerEntity)server.Player("Beta");
        var captain = server.SpawnGuard(TestServer.WildDog, pa.PositionX + 100, pa.PositionY, CaptainsTrialQuest.Captain);
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == captain.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            pa.SetPoint(EPoint.LEVEL, CaptainsTrialQuest.MinimumLevel);
            pb.SetPoint(EPoint.LEVEL, CaptainsTrialQuest.MinimumLevel);
            pa.Quests.Values.OfType<FallenStoneQuest>().Single().State.SetName("done");
        });
        return new Scene(a, pa, b, pb, captain, pa.Quests.Values.OfType<CaptainsTrialQuest>().Single());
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

    /// <summary>The two duel and the second dies at the hand of the first</summary>
    private static async Task DuelAsync(TestServer server, Scene s, CancellationToken ct)
    {
        await s.A.ChatAsync("/pvp Beta", ct);
        await s.B.WaitForAsync<Pvp>(p => p.Mode == 1, Timeout, ct);
        await s.B.ChatAsync("/pvp Alfa", ct);
        await s.A.WaitForAsync<Pvp>(p => p.Mode == 2, Timeout, ct);
        await server.OnTheTickAsync(() => s.PlayerB.Damage(s.PlayerA, EDamageType.NORMAL, int.MaxValue));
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
        (await s.A.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("vinte");
        await s.A.ContinueQuestAsync(ct);
        s.Quest.State.Name.Should().Be("run");

        await server.OnTheTickAsync(() => s.Quest.State.SetFlag("wolves", 17));
        await KillAsync(server, s, CaptainsTrialQuest.GreyWolf, ct);
        await KillAsync(server, s, SecondKind, ct);
        await KillAsync(server, s, SecondKind, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.GetFlag("wolves") == 20), "twenty wolves", ct);
        (await TalkAsync(s, "duelo", ct)).Text.Should().Contain("Ainda não acabaste");
        await s.A.ContinueQuestAsync(ct);
        s.Quest.State.Name.Should().Be("run");

        await DuelAsync(server, s, ct);
        s.Quest.State.GetFlag("duel").Should().Be(1);
        (await TalkAsync(s, "Não caíste", ct)).Should().NotBeNull();
        await s.A.ContinueQuestAsync(ct);
        s.Quest.State.Name.Should().Be("done");
        s.PlayerA.Inventory.Items.Where(i => i.ItemId == CaptainsTrialQuest.Cape).Sum(i => (int)i.Count).Should().Be(5);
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

        s.Quest.State.GetFlag("duel").Should().Be(0, "a friend of the same account earns nothing");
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
        await server.OnTheTickAsync(() => s.PlayerA.SetPoint(EPoint.LEVEL, CaptainsTrialQuest.MinimumLevel - 1));

        (await TalkAsync(s, "verde", ct)).Text.Should().Contain("nível 12");
        await s.A.ContinueQuestAsync(ct);
        s.Quest.State.Name.Should().BeEmpty("nothing started");

        await server.OnTheTickAsync(() => s.PlayerA.SetPoint(EPoint.LEVEL, CaptainsTrialQuest.MinimumLevel));
        await TalkAsync(s, "duelo", ct);
        s.Quest.State.Name.Should().Be("run");
    }
}

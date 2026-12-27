using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;
using QuestPage = Pallasite.HeadlessClient.QuestPage;

namespace E2E;

/// <summary>
/// QC-05, M5 "The Fallen Stone" (sino_05) played with the shipped script: a stone that falls counts for every group that hit it and is near,
/// not for a player alone, and the Captain pays the armor of the class.
/// </summary>
public sealed class FallenStoneQuestTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static string ContentRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "content", "quests", "sino_05.quest"))) dir = dir.Parent;
        return Path.Combine(dir?.FullName ?? throw new FileNotFoundException("content/quests/sino_05.quest"), "content", "quests");
    }

    private static async Task<(HeadlessClient Bot, PlayerEntity Player)> EnterAsync(TestServer server, string name, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct, EPlayerClassGendered.SURA_MALE);
        var player = (PlayerEntity)server.Player(name);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, FallenStone.MinimumLevel);
            player.QuestOf(CrackedClapper.Id).State.SetName("done");
        });
        return (bot, player);
    }

    private static async Task JoinAsync(HeadlessClient leadBot, PlayerEntity lead, HeadlessClient guestBot, PlayerEntity guest, CancellationToken ct)
    {
        await leadBot.SendAsync(new PartyInviteRequest { Vid = guest.Vid }, ct);
        await guestBot.WaitForAsync<PartyInvite>(p => p.LeaderVid == lead.Vid, Timeout, ct);
        await guestBot.SendAsync(new PartyInviteAnswer { LeaderVid = lead.Vid, Accept = 1 }, ct);
        await leadBot.WaitForAsync<PartyLink>(p => p.Pid == guest.Player.Id, Timeout, ct);
    }

#pragma warning disable CA1849, VSTHRD103 // a test seed read, before the server starts
    private static TestServer NewServer(string[]? moreMaps = null)
    {
        return new TestServer
        {
            MoreMaps = moreMaps ?? [],
            ExtraExperience = "6000\n8000\n9000\n10000\n11000\n",
            Npcs = [FallenStone.Captain, CrackedClapper.Smith],
            Copies = [FallenStone.Stone],
            QuestTexts = new Dictionary<string, string>
            {
                ["shipped/sino_05.quest"] = File.ReadAllText(Path.Combine(ContentRoot(), "sino_05.quest")),
                ["shipped/sino_04.json"] = """{ "back": { "pt": "Volta.", "en": "Back." }, "w.step": { "pt": "Pedras", "en": "Stones" } }""", // M4 must be on to be done: a quest of its own id, the smallest that is valid
                ["shipped/sino_04.quest.json"] = $$"""{ "format": 1, "id": "sino_04", "npcs": { "smith": 20016 }, "start": { "npc": "smith", "ask": false }, "steps": [{ "id": "gather", "kind": "kill", "monsters": [{{FallenStone.Stone}}], "count": 1, "shows": { "text": "w.step", "kind": "monster" }, "turnIn": { "npc": "smith", "text": "back" } }] }""",
            },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
        };
    }
#pragma warning restore CA1849, VSTHRD103

    private static string StateOf(PlayerEntity p) => p.QuestOf(FallenStone.Id).State.Name;

    [Fact]
    public async Task OneStone_CountsForEveryGroupThatHitIt_NotForAPlayerAloneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (aBot, a) = await EnterAsync(server, "Alfa", ct);
        var (bBot, b) = await EnterAsync(server, "Beta", ct);
        var (cBot, c) = await EnterAsync(server, "Gama", ct);
        var (dBot, d) = await EnterAsync(server, "Delta", ct);
        var (eBot, e) = await EnterAsync(server, "Epsilon", ct);
        await using var _ = aBot;
        await using var _b = bBot;
        await using var _c = cBot;
        await using var _d = dBot;
        await using var _e = eBot;
        await JoinAsync(aBot, a, bBot, b, ct);
        await JoinAsync(cBot, c, dBot, d, ct);
        await server.OnTheTickAsync(() =>
        {
            foreach (var p in new[] { a, b, c, d, e }) p.QuestOf(FallenStone.Id).State.SetName("stone");
        });

        var stone = server.SpawnMonster(FallenStone.Stone, a.PositionX + 100, a.PositionY);
        await aBot.WaitForAsync<SpawnCharacter>(s => s.Vid == stone.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            stone.Damage(b, EDamageType.NORMAL, (int)(stone.Health / 4)); // the mates take part by hitting
            stone.Damage(c, EDamageType.NORMAL, (int)(stone.Health / 4));
            stone.Damage(d, EDamageType.NORMAL, (int)(stone.Health / 4));
            stone.Damage(e, EDamageType.NORMAL, (int)(stone.Health / 4));
            stone.Damage(a, EDamageType.NORMAL, int.MaxValue); // the kill: another group and a player alone have hit it too
        });

        await Task.Delay(1500, ct);
        $"{StateOf(a)} {StateOf(b)} {StateOf(c)} {StateOf(d)} {StateOf(e)} dead={stone.Dead}".Should().Be("fell fell fell fell stone dead=True");
        StateOf(e).Should().Be("stone", "a player alone does not count");

        var captain = server.SpawnGuard(TestServer.WildDog, a.PositionX + 100, a.PositionY + 100, FallenStone.Captain);
        await aBot.WaitForAsync<SpawnCharacter>(s => s.Vid == captain.Vid, Timeout, ct);
        await aBot.SendAsync(new ClickNpc { Vid = captain.Vid }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(StateOf(a) == "done"), "the reward", ct);
        await server.OnTheTickAsync(() => a.Inventory.Items.Should().Contain(i => i.ItemId == FallenStone.Storm));
    }

    [Fact]
    public async Task TheCaptain_BeginsTheQuest_AndRemindsOfTheGroupWhileTheStoneStandsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (aBot, a) = await EnterAsync(server, "Alfa", ct);
        await using var _ = aBot;
        var captain = server.SpawnGuard(TestServer.WildDog, a.PositionX + 100, a.PositionY + 100, FallenStone.Captain);
        await aBot.WaitForAsync<SpawnCharacter>(s => s.Vid == captain.Vid, Timeout, ct);

        await aBot.SendAsync(new ClickNpc { Vid = captain.Vid }, ct);
        (await aBot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Metin");
        await aBot.ContinueQuestAsync(ct); // the story, then the group
        (await aBot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("grupo");
        await aBot.AnswerQuestAsync(0, ct); // the offer asks: accepted
        await TestServer.WaitUntilAsync(() => Task.FromResult(StateOf(a) == "stone"), "the quest is accepted", ct);

        await aBot.SendAsync(new ClickNpc { Vid = captain.Vid }, ct);
        QuestPage again;
        do again = await aBot.ReadQuestAsync(Timeout, ct); // a window that closed earlier may have left an empty page
        while (again.Text.Length == 0);
        again.Text.Should().Contain("grupo de pelo menos 2", "the Captain repeats what is asked while the stone stands");
        await aBot.ContinueQuestAsync(ct);
        StateOf(a).Should().Be("stone");
    }

    public enum Mate { NearAndHitting, Offline, Far, Idle, Dead }

    [Theory]
    [InlineData(Mate.NearAndHitting)]
    [InlineData(Mate.Offline)]
    [InlineData(Mate.Far)]
    [InlineData(Mate.Idle)]
    [InlineData(Mate.Dead)]
    public async Task TheStone_NeedsAnotherMemberThatIsNearAndTakingPart_AndCountsOncePerGroupAsync(Mate mate)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        server.Services.GetRequiredService<IQuestManager>().RegisterQuest(typeof(QuestEventsTests.Probe));
        var (aBot, a) = await EnterAsync(server, "Alfa", ct);
        var (bBot, b) = await EnterAsync(server, "Beta", ct);
        await using var _ = aBot;
        await using var _b = bBot;
        await JoinAsync(aBot, a, bBot, b, ct);
        await server.OnTheTickAsync(() =>
        {
            foreach (var p in new[] { a, b }) p.QuestOf(FallenStone.Id).State.SetName("stone");
        });

        var x = a.PositionX + (mate == Mate.Far ? 0 : 100);
        var stone = server.SpawnMonster(FallenStone.Stone, x, a.PositionY + (mate == Mate.Far ? 6000 : 0));
        await aBot.WaitForAsync<SpawnCharacter>(s => s.Vid == stone.Vid, Timeout, ct);
        if (mate == Mate.Dead) await server.OnTheTickAsync(() => b.Die());
        if (mate == Mate.Offline)
        {
            await bBot.DisposeAsync();
            await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Beta") is null), "Beta left", ct);
        }

        await server.OnTheTickAsync(() =>
        {
            if (mate is Mate.NearAndHitting or Mate.Far or Mate.Dead) stone.Damage(b, EDamageType.NORMAL, (int)(stone.Health / 4));
            stone.Damage(a, EDamageType.NORMAL, int.MaxValue);
        });
        await Task.Delay(1000, ct);

        StateOf(a).Should().Be(mate == Mate.NearAndHitting ? "fell" : "stone");
        if (mate != Mate.NearAndHitting) return;
        StateOf(b).Should().Be("fell");
        await server.OnTheTickAsync(() => a.GetQuestInstance<QuestEventsTests.Probe>()!.Of(QuestEventKind.Kill).Should().HaveCount(1, "one metin counts once for a group"));
        await server.OnTheTickAsync(() => b.GetQuestInstance<QuestEventsTests.Probe>()!.Of(QuestEventKind.Kill).Should().HaveCount(1));
    }

    [Fact]
    public async Task AMemberOnAnotherMap_DoesNotMakeAGroupAsync()
    {
        const string Elsewhere = "metin2_map_elsewhere";
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer([$"{Elsewhere} 0 0 4 4"]);
        await server.InitializeAsync();
        var (aBot, a) = await EnterAsync(server, "Alfa", ct);
        var (bBot, b) = await EnterAsync(server, "Beta", ct);
        await using var _ = aBot;
        await using var _b = bBot;
        await JoinAsync(aBot, a, bBot, b, ct);
        await server.OnTheTickAsync(() =>
        {
            foreach (var p in new[] { a, b }) p.QuestOf(FallenStone.Id).State.SetName("stone");
            b.Teleport(50_000, 60_000);
        });
        await server.FollowWarpAsync("beta", bBot, "Beta", ct);
        var beta = (PlayerEntity)server.Player("Beta");
        beta.Map.Should().NotBeSameAs(a.Map);
        var stone = server.SpawnMonster(FallenStone.Stone, a.PositionX + 100, a.PositionY);
        await aBot.WaitForAsync<SpawnCharacter>(s => s.Vid == stone.Vid, Timeout, ct);

        await server.OnTheTickAsync(() => stone.Damage(a, EDamageType.NORMAL, int.MaxValue));
        await Task.Delay(1000, ct);

        StateOf(a).Should().Be("stone", "the member is not on the map of the stone");
        StateOf(beta).Should().Be("stone");
    }

    [Fact]
    public async Task AGroupThatHitTheStoneOnce_WithLessThanItsShare_IsNotToldAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (aBot, a) = await EnterAsync(server, "Alfa", ct);
        var (bBot, b) = await EnterAsync(server, "Beta", ct);
        var (cBot, c) = await EnterAsync(server, "Gama", ct);
        var (dBot, d) = await EnterAsync(server, "Delta", ct);
        await using var _ = aBot;
        await using var _b = bBot;
        await using var _c = cBot;
        await using var _d = dBot;
        await JoinAsync(aBot, a, bBot, b, ct);
        await JoinAsync(cBot, c, dBot, d, ct);
        await server.OnTheTickAsync(() =>
        {
            foreach (var p in new[] { a, b, c, d }) p.QuestOf(FallenStone.Id).State.SetName("stone");
        });

        var stone = server.SpawnMonster(FallenStone.Stone, a.PositionX + 100, a.PositionY);
        await aBot.WaitForAsync<SpawnCharacter>(s => s.Vid == stone.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            var share = (int)(stone.Health / 100); // 1 % of its life, from two members: less than the 5 % a group must have taken
            stone.Damage(c, EDamageType.NORMAL, share);
            stone.Damage(d, EDamageType.NORMAL, share);
            stone.Damage(b, EDamageType.NORMAL, (int)(stone.Health / 4));
            stone.Damage(a, EDamageType.NORMAL, int.MaxValue);
        });
        await Task.Delay(1000, ct);

        StateOf(a).Should().Be("fell");
        StateOf(c).Should().Be("stone");
        StateOf(d).Should().Be("stone");
    }

    /// <summary>A player saved by the JSON file that was here before the script: every state it wrote plays on</summary>
    [Theory]
    [InlineData("stone", "grupo de pelo menos 2", "stone")]
    [InlineData("fell", "Ouvi-a rebentar", "done")]
    public async Task ASavedState_PlaysOnFromWhereTheClassLeftItAsync(string saved, string said, string after)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (aBot, a) = await EnterAsync(server, "Alfa", ct);
        await using var _ = aBot;
        await server.OnTheTickAsync(() => a.QuestOf(FallenStone.Id).State.SetName(saved));
        var captain = server.SpawnGuard(TestServer.WildDog, a.PositionX + 100, a.PositionY + 100, FallenStone.Captain);
        await aBot.WaitForAsync<SpawnCharacter>(s => s.Vid == captain.Vid, Timeout, ct);

        await aBot.SendAsync(new ClickNpc { Vid = captain.Vid }, ct);
        (await aBot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain(said);
        await aBot.ContinueQuestAsync(ct);

        await TestServer.WaitUntilAsync(() => Task.FromResult(StateOf(a) == after), "the state after the talk", ct);
        if (after == "done") await server.OnTheTickAsync(() => a.Inventory.Items.Should().Contain(i => i.ItemId == FallenStone.Storm));
    }

    [Fact]
    public async Task ADoneQuest_SaysNothingAtTheCaptainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (aBot, a) = await EnterAsync(server, "Alfa", ct);
        await using var _ = aBot;
        await server.OnTheTickAsync(() => a.QuestOf(FallenStone.Id).State.SetName("done"));
        var captain = server.SpawnGuard(TestServer.WildDog, a.PositionX + 100, a.PositionY + 100, FallenStone.Captain);
        await aBot.WaitForAsync<SpawnCharacter>(s => s.Vid == captain.Vid, Timeout, ct);

        await aBot.SendAsync(new ClickNpc { Vid = captain.Vid }, ct);
        await Task.Delay(500, ct);

        aBot.TryTake<Pallasite.API.Packets.Quest.QuestScript>(null, out var script).Should().BeFalse();
    }
}

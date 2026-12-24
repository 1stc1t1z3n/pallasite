using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Skills;
using Pallasite.Game;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// QC-03, M3 "The Two Paths" (sino_03) played by a bot with the real text file: the choice of the skill path with its confirmation (calls
/// <c>SetSkillGroup</c>), a point in a skill (the skill_up event from the real handler), 15 wolves, the reward. Whoever chose the path before
/// does not see the choice. The Old Woman is the seed's wild dog made an NPC; the wolf is a copy of it under id 102.
/// </summary>
public sealed class TwoPathsQuestTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static TestServer NewServer()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "content", "quests", "sino_03.json"))) dir = dir.Parent;
        var root = Path.Combine(dir?.FullName ?? throw new FileNotFoundException("content/quests/sino_03.json"), "content", "quests");
        return new TestServer
        {
            QuestTexts = new Dictionary<string, string>
            {
                ["shipped/sino_03.json"] = File.ReadAllText(Path.Combine(root, "sino_03.json")),
                ["shipped/sino_02.json"] = WellEquipped.StubTexts,
                ["shipped/sino_02.quest.json"] = WellEquipped.StubFile, // M2 must be on to be done
            },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [TwoPathsQuest.OldWoman, WellEquipped.Store, WellEquipped.ArmorSeller],
            Copies = [TwoPathsQuest.Wolf, 172],
        };
    }

    private sealed record Scene(HeadlessClient Bot, PlayerEntity Player, MonsterEntity OldWoman, TwoPathsQuest Quest);

    private static async Task<Scene> EnterAsync(TestServer server, CancellationToken ct, ESkillGroup group = ESkillGroup.UNKNOWN)
    {
        var (bot, _) = await server.EnterGameAsync("caminhos", "Caminhos", ct);
        var player = (PlayerEntity)server.Player("Caminhos");
        var npc = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, TwoPathsQuest.OldWoman);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, TwoPathsQuest.MinimumLevel);
            player.Player.Experience = 0;
            player.Player.SkillGroup = group;
            player.QuestOf(WellEquipped.Id).State.SetName("done");
        });
        return new Scene(bot, player, npc, player.Quests.Values.OfType<TwoPathsQuest>().Single());
    }

    private static async Task<QuestPage> TalkAsync(Scene s, string expected, CancellationToken ct)
    {
        await s.Bot.SendAsync(new ClickNpc { Vid = s.OldWoman.Vid }, ct);
        while (true)
        {
            var page = await s.Bot.ReadQuestAsync(Timeout, ct);
            if (page.Text.Contains(expected, StringComparison.Ordinal)) return page;
        }
    }

    private static async Task KillWolvesAsync(TestServer server, Scene s, int count, bool called, CancellationToken ct)
    {
        for (var i = 0; i < count; i++)
        {
            var wolf = server.SpawnMonster(i % 2 == 0 ? TwoPathsQuest.Wolf : 172, s.Player.PositionX, s.Player.PositionY + 80);
            wolf.Called = called;
            await server.OnTheTickAsync(() =>
            {
                wolf.Health = 1;
                s.Player.Health = s.Player.GetPoint(EPoint.MAX_HP);
            });
            await s.Bot.WaitForAsync<SpawnCharacter>(c => c.Vid == wolf.Vid, Timeout, ct);
            await TestServer.KillAsync(s.Bot, s.Player, wolf, ct, (int)wolf.Proto.Hp - 1);
        }
    }

    [Fact]
    public async Task ChoosingThePath_RaisingASkill_AndFifteenWolves_PayTheRewardAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var _ = s.Bot;

        // the choice: the options of the class, then the confirmation; "I do not know yet" and "let me think" change nothing
        var page = await TalkAsync(s, "Capitão", ct);
        page.HasNext.Should().BeTrue();
        await s.Bot.ContinueQuestAsync(ct);
        page = await s.Bot.ReadQuestAsync(Timeout, ct);
        page.Choices.Should().Equal("Arma Encantada", "Magia Negra", "Ainda não sei.");
        await s.Bot.AnswerQuestAsync(2, ct);
        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Eu não saio daqui");
        s.Quest.State.Name.Should().BeEmpty();

        await TalkAsync(s, "caminhos", ct);
        await s.Bot.ContinueQuestAsync(ct);
        await s.Bot.ReadQuestAsync(Timeout, ct);
        await s.Bot.AnswerQuestAsync(0, ct); // Arma Encantada
        page = await s.Bot.ReadQuestAsync(Timeout, ct);
        page.Text.Should().Contain("Arma Encantada");
        page.Choices.Should().Equal("Tenho.", "Deixa-me pensar.");
        await s.Bot.AnswerQuestAsync(0, ct);
        var changed = await s.Bot.WaitForAsync<ChangeSkillGroup>(null, Timeout, ct);
        changed.SkillGroup.Should().Be(ESkillGroup.BRANCH_A);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "skill"), "the path was chosen", ct);

        // a point in a skill
        await server.OnTheTickAsync(() =>
        {
            s.Player.SetPoint(EPoint.SKILL, 3);
            s.Player.Skills.SkillUp(ESkill.FINGER_STRIKE);
        });
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "hunt"), "the skill moved the step", ct);

        // a called wolf does not count; 14 do not pay; the 15th does
        await KillWolvesAsync(server, s, 1, called: true, ct);
        await KillWolvesAsync(server, s, 14, called: false, ct);
        s.Quest.State.GetFlag("wolves").Should().Be(14);
        (await TalkAsync(s, "Ainda faltam 1", ct)).Text.Should().Contain("Ainda faltam 1 Lobos");
        await s.Bot.ContinueQuestAsync(ct);
        await KillWolvesAsync(server, s, 1, called: false, ct);

        var gold = s.Player.Player.Gold;
        (await TalkAsync(s, "carroceiro", ct)).Text.Should().Contain("carroceiro");
        await s.Bot.ContinueQuestAsync(ct);
        s.Player.Player.Gold.Should().Be(gold + 3_000);
        // no experience check: level 5 is the last level of the test table, where none is taken (the gold and the potions show the reward)
        await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == TwoPathsQuest.BluePotion && i.Count == 5, Timeout, ct);
        s.Quest.State.Name.Should().Be("done");
    }

    [Fact]
    public async Task WhoChoseThePathBefore_DoesNotSeeTheChoiceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, ESkillGroup.BRANCH_A);
        await using var _ = s.Bot;

        var page = await TalkAsync(s, "janela das habilidades", ct);

        page.Choices.Should().BeEmpty();
        s.Quest.State.Name.Should().Be("skill");
        s.Player.Player.SkillGroup.Should().Be(ESkillGroup.BRANCH_A, "the quest does not change a path that was chosen");
    }

    [Fact]
    public async Task ANoticedClient_IsOfferedTheWindow_AndOnlyThenDoesTheCommandSetThePathAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var _ = s.Bot;
        await s.Bot.SendAsync(new Pallasite.API.Packets.Quest.QuestStepsAsk(), ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Player.NoticesAsked), "the ask", Timeout, ct);

        await s.Bot.ChatAsync("/skillgroup 1", ct);
        await s.Bot.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Commands.SkillGroupNotOffered.Format(Language.Pt), Timeout, ct);
        s.Player.Player.SkillGroup.Should().Be(ESkillGroup.UNKNOWN, "nobody offered the choice");

        var opened = s.Bot.WaitForAsync<Notice>(n => n.Kind == Notice.KindSkillPathOpen && n.Payload.Count == 0, Timeout, ct);
        await TalkAsync(s, "Capitão", ct);
        await s.Bot.ContinueQuestAsync(ct);
        await opened;
        s.Player.Player.SkillGroup.Should().Be(ESkillGroup.UNKNOWN, "the window asks: the dialog set nothing");

        await s.Bot.ChatAsync("/skillgroup 2", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Player.Player.SkillGroup == ESkillGroup.BRANCH_B), "the path", Timeout, ct);
        await s.Bot.ChatAsync("/skillgroup 1", ct);
        await s.Bot.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Commands.SkillGroupChosen.Format(Language.Pt), Timeout, ct);
        s.Player.Player.SkillGroup.Should().Be(ESkillGroup.BRANCH_B, "once");
        await TalkAsync(s, "janela das habilidades", ct);
        s.Quest.State.Name.Should().Be("skill");
    }

    [Fact]
    public async Task WalkingAwayFromHer_AfterTheWindowOpened_RefusesTheChoiceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var _ = s.Bot;
        await s.Bot.SendAsync(new Pallasite.API.Packets.Quest.QuestStepsAsk(), ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Player.NoticesAsked), "the ask", Timeout, ct);
        var opened = s.Bot.WaitForAsync<Notice>(n => n.Kind == Notice.KindSkillPathOpen, Timeout, ct);
        await TalkAsync(s, "Capitão", ct);
        await s.Bot.ContinueQuestAsync(ct);
        await opened;

        // she stays where she is; the player is taken beyond the reach of the window
        await server.OnTheTickAsync(() => s.Player.Move(s.Player.PositionX + Pallasite.Game.PlayerUtils.SashWindow.MAX_DISTANCE + 500, s.Player.PositionY));
        await s.Bot.ChatAsync("/skillgroup 1", ct);

        await s.Bot.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Commands.SkillGroupNotOffered.Format(Language.Pt), Timeout, ct);
        s.Player.Player.SkillGroup.Should().Be(ESkillGroup.UNKNOWN);
    }

    /// <summary>Talks to the Old Woman and answers the first choice with <paramref name="path"/>; returns the confirmation page</summary>
    private static async Task<QuestPage> ToTheConfirmationAsync(Scene s, byte path, CancellationToken ct)
    {
        await TalkAsync(s, "Capitão", ct);
        await s.Bot.ContinueQuestAsync(ct);
        await s.Bot.ReadQuestAsync(Timeout, ct);
        await s.Bot.AnswerQuestAsync(path, ct);
        return await s.Bot.ReadQuestAsync(Timeout, ct);
    }

    [Fact]
    public async Task ARefusalAfterTheLastAnswer_ChangesNothing_AndHeChoosesAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var bot = s.Bot;

        await ToTheConfirmationAsync(s, 0, ct);
        await server.OnTheTickAsync(() => s.Player.PositionX += 10_000); // he walked away while the dialog waited
        await s.Bot.AnswerQuestAsync(0, ct);
        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Estou ocupada");
        s.Quest.State.Name.Should().BeEmpty("the step stays");
        s.Player.Player.SkillGroup.Should().Be(ESkillGroup.UNKNOWN);

        await server.OnTheTickAsync(() => s.Player.PositionX -= 10_000);
        await ToTheConfirmationAsync(s, 0, ct);
        await s.Bot.AnswerQuestAsync(0, ct);
        (await s.Bot.WaitForAsync<ChangeSkillGroup>(null, Timeout, ct)).SkillGroup.Should().Be(ESkillGroup.BRANCH_A);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "skill"), "the step", ct);
    }

    [Fact]
    public async Task APlayerInSkillWithNoGroup_ChoosesAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var bot = s.Bot;
        await server.OnTheTickAsync(() => s.Quest.State.SetName("skill")); // the step was taken, the group was not

        await ToTheConfirmationAsync(s, 1, ct);
        await s.Bot.AnswerQuestAsync(0, ct);

        (await s.Bot.WaitForAsync<ChangeSkillGroup>(null, Timeout, ct)).SkillGroup.Should().Be(ESkillGroup.BRANCH_B);
        s.Quest.State.Name.Should().Be("skill");
    }
}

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
                ["shipped/sino_03.quest.json"] = File.ReadAllText(Path.Combine(root, "sino_03.quest.json")),
                ["shipped/sino_02.json"] = WellEquipped.StubTexts,
                ["shipped/sino_02.quest.json"] = WellEquipped.StubFile, // M2 must be on to be done
            },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [TwoPaths.OldWoman, WellEquipped.Store, WellEquipped.ArmorSeller],
            Copies = [TwoPaths.Wolf, 172],
        };
    }

    private sealed record Scene(HeadlessClient Bot, PlayerEntity Player, MonsterEntity OldWoman, Pallasite.Game.Quest.Quest Quest);

    private static async Task<Scene> EnterAsync(TestServer server, CancellationToken ct, ESkillGroup group = ESkillGroup.UNKNOWN)
    {
        var (bot, _) = await server.EnterGameAsync("caminhos", "Caminhos", ct);
        var player = (PlayerEntity)server.Player("Caminhos");
        var npc = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, TwoPaths.OldWoman);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, TwoPaths.MinimumLevel);
            player.Player.Experience = 0;
            player.Player.SkillGroup = group;
            player.QuestOf(WellEquipped.Id).State.SetName("done");
        });
        return new Scene(bot, player, npc, player.QuestOf(TwoPaths.Id));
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
            var wolf = server.SpawnMonster(i % 2 == 0 ? TwoPaths.Wolf : 172, s.Player.PositionX, s.Player.PositionY + 80);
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
        var page = await TalkAsync(s, "Capitão", ct); // the offer
        await s.Bot.AnswerQuestAsync(0, ct); // accepted: the question comes at once
        page = await s.Bot.ReadQuestAsync(Timeout, ct);
        page.Choices.Should().Equal("Arma Encantada", "Magia Negra", "Ainda não sei.");
        await s.Bot.AnswerQuestAsync(2, ct);
        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Eu não saio daqui");
        s.Quest.State.Name.Should().Be("path");

        await TalkAsync(s, "Que caminho", ct);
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
        await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == TwoPaths.BluePotion && i.Count == 5, Timeout, ct);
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

        await TalkAsync(s, "Capitão", ct); // the offer, then the person says what to do: there is no question
        await s.Bot.AnswerQuestAsync(0, ct);
        var page = await s.Bot.ReadQuestAsync(Timeout, ct);

        page.Text.Should().Contain("janela das habilidades");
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
        await s.Bot.AnswerQuestAsync(0, ct); // the offer is accepted and the window opens
        await opened;
        s.Player.Player.SkillGroup.Should().Be(ESkillGroup.UNKNOWN, "the window asks: the dialog set nothing");

        await s.Bot.ChatAsync("/skillgroup 1", ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Player.Player.SkillGroup == ESkillGroup.BRANCH_A), "the path", Timeout, ct);
        // the step begins at the choice itself, not at the next talk: a point spent now counts
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "skill"), "the quest stepped on with the path", Timeout, ct);
        await s.Bot.WaitForAsync<ChatOutcoming>(c => c.Message.Contains("janela das habilidades", StringComparison.Ordinal), Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            s.Player.SetPoint(EPoint.SKILL, 3);
            s.Player.Skills.SkillUp(ESkill.FINGER_STRIKE);
        });
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "hunt"), "the point counted", Timeout, ct);
        await s.Bot.ChatAsync("/skillgroup 2", ct);
        await s.Bot.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Commands.SkillGroupChosen.Format(Language.Pt), Timeout, ct);
        s.Player.Player.SkillGroup.Should().Be(ESkillGroup.BRANCH_A, "once");
        await TalkAsync(s, "Ainda faltam 15", ct);
        s.Quest.State.Name.Should().Be("hunt");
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
        await TalkAsync(s, "Capitão", ct); // the offer
        await s.Bot.AnswerQuestAsync(0, ct); // accepted: the choice comes at once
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
        if (s.Quest.State.Name.Length == 0)
        {
            await TalkAsync(s, "Capitão", ct); // the offer
            await s.Bot.AnswerQuestAsync(0, ct);
            await s.Bot.ReadQuestAsync(Timeout, ct);
        }
        else
        {
            await TalkAsync(s, "Que caminho", ct);
        }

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
        s.Quest.State.Name.Should().Be("path", "the step stays");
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

    /// <summary>A player saved by the class that was here before the file: its states play on with the same flags and lines</summary>
    [Fact]
    public async Task ASavedHunt_WithAllTheWolves_PaysAtTheOldWomanAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, ESkillGroup.BRANCH_A);
        await using var _ = s.Bot;
        await server.OnTheTickAsync(() =>
        {
            s.Quest.State.SetFlag("wolves", TwoPaths.Wolves);
            s.Quest.State.SetName("hunt");
        });
        var gold = s.Player.Player.Gold;

        await TalkAsync(s, "carroceiro", ct);
        await s.Bot.ContinueQuestAsync(ct);

        s.Player.Player.Gold.Should().Be(gold + 3_000);
        s.Quest.State.Name.Should().Be("done");
    }

    [Fact]
    public async Task ASavedSkill_WithAGroup_SaysWhatToDoAndStaysAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, ESkillGroup.BRANCH_A);
        await using var _ = s.Bot;
        await server.OnTheTickAsync(() => s.Quest.State.SetName("skill"));

        var page = await TalkAsync(s, "janela das habilidades", ct);

        page.Choices.Should().BeEmpty();
        s.Quest.State.Name.Should().Be("skill");
    }

    [Fact]
    public async Task ASavedHunt_WithWolvesLeft_SaysHowManyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, ESkillGroup.BRANCH_A);
        await using var _ = s.Bot;
        await server.OnTheTickAsync(() =>
        {
            s.Quest.State.SetFlag("wolves", TwoPaths.Wolves - 1);
            s.Quest.State.SetName("hunt");
        });

        (await TalkAsync(s, "Ainda faltam 1", ct)).Text.Should().Contain("Ainda faltam 1 Lobos");
        s.Quest.State.Name.Should().Be("hunt");
    }

    [Fact]
    public async Task ASavedSkill_WithAPointAlreadySpent_CountsAtTheNextTalkAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var _ = s.Bot;
        await server.OnTheTickAsync(() =>
        {
            s.Player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A); // the rows of the skills are made with the path
            s.Player.SetPoint(EPoint.SKILL, 3);
            s.Player.Skills.SkillUp(ESkill.FINGER_STRIKE);
            s.Quest.State.SetName("skill"); // the point was spent before the step began
        });

        await TalkAsync(s, "Ainda faltam 15", ct);

        s.Quest.State.Name.Should().Be("hunt");
    }

    [Fact]
    public async Task AnOfferAcceptedByWhoHasAPathAndAPoint_GoesStraightToTheWolvesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var _ = s.Bot;
        await server.OnTheTickAsync(() =>
        {
            s.Player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A); // the rows of the skills are made with the path
            s.Player.SetPoint(EPoint.SKILL, 3);
            s.Player.Skills.SkillUp(ESkill.FINGER_STRIKE);
        });

        await TalkAsync(s, "Capitão", ct);
        await s.Bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "hunt"), "the point counted", Timeout, ct);
    }

    [Fact]
    public async Task WhoAlreadyHasAPoint_IsToldItCounts_AndNotToSpendOneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var _ = s.Bot;
        await server.OnTheTickAsync(() =>
        {
            s.Player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            s.Player.SetPoint(EPoint.SKILL, 3);
            s.Player.Skills.SkillUp(ESkill.FINGER_STRIKE);
        });
        await TalkAsync(s, "Capitão", ct);
        await s.Bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "hunt"), "the point counted", Timeout, ct);
        var told = new List<string>();
        try
        {
            while (true) told.Add((await s.Bot.ReadQuestAsync(TimeSpan.FromSeconds(2), ct)).Text);
        }
        catch (TimeoutException)
        {
            // nothing more is said
        }

        var all = string.Join("\n", told);
        all.Should().Contain("conta", "the point already spent counts");
        all.Should().NotContain("põe um ponto", "nobody is told to spend one that is spent");
    }

    [Fact]
    public async Task ASavedDone_SaysNothingAtTheOldWomanAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, ESkillGroup.BRANCH_A);
        await using var _ = s.Bot;
        await server.OnTheTickAsync(() => s.Quest.State.SetName("done"));
        var gold = s.Player.Player.Gold;

        await s.Bot.SendAsync(new ClickNpc { Vid = s.OldWoman.Vid }, ct);
        await Task.Delay(500, ct);

        s.Bot.TryTake<Pallasite.API.Packets.Quest.QuestScript>(null, out var script).Should().BeFalse();
        s.Player.Player.Gold.Should().Be(gold);
    }
}

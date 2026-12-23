using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Skills;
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

    private static long Total(PlayerEntity p) => new[] { 0, 300, 1100, 2600, 5100 }[p.Player.Level - 1] + p.Player.Experience;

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
                ["shipped/sino_02.json"] = "{}", // M2 must be on to be done
            },
            GameSettings = o => o.Quests.StrictTexts = true,
            Npcs = [TwoPathsQuest.OldWoman, WellEquippedQuest.Store, WellEquippedQuest.ArmorSeller],
            Wolves = [TwoPathsQuest.Wolf],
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
            player.Quests.Values.OfType<WellEquippedQuest>().Single().State.SetName("done");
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
            var wolf = server.SpawnMonster(TwoPathsQuest.Wolf, s.Player.PositionX, s.Player.PositionY + 80);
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

        var (gold, total) = (s.Player.Player.Gold, Total(s.Player));
        (await TalkAsync(s, "carroceiro", ct)).Text.Should().Contain("carroceiro");
        await s.Bot.ContinueQuestAsync(ct);
        s.Player.Player.Gold.Should().Be(gold + 3_000);
        (Total(s.Player) - total).Should().Be(3_000);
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

        var page = await TalkAsync(s, "tecla K", ct);

        page.Choices.Should().BeEmpty();
        s.Quest.State.Name.Should().Be("skill");
        s.Player.Player.SkillGroup.Should().Be(ESkillGroup.BRANCH_A, "the quest does not change a path that was chosen");
    }
}

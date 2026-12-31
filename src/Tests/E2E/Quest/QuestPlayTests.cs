using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game.Quest;
using Pallasite.Game.Quest.Scripts;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;
using QuestPage = Pallasite.HeadlessClient.QuestPage;

namespace E2E;

/// <summary>
/// <c>--play-quest</c> is worth what it has in common with the server: a bot on a server and the player in the terminal do the same things in a shipped quest, and
/// every page they read, every answer they may give and all that is saved of them must be the same
/// </summary>
public sealed class QuestPlayTests
{
    [Fact]
    public async Task TheTerminalAndTheServer_GiveTheSameTalkForTheSameAnswersAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string> { ["shipped/sino_03.quest"] = Newcomer.Shipped("sino_03.quest"), ["shipped/sino_02.quest"] = WellEquipped.Stub },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [TwoPaths.OldWoman, WellEquipped.Store, WellEquipped.ArmorSeller],
            Copies = [TwoPaths.Wolf, 172],
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("terminal", "Terminal", ct);
        await using var leaves = bot;
        var player = (PlayerEntity)server.Player("Terminal");
        var woman = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, TwoPaths.OldWoman);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == woman.Vid, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, TwoPaths.MinimumLevel);
            player.QuestOf(WellEquipped.Id).State.SetName("done");
        });

        var folder = Directory.CreateTempSubdirectory("quest-play");
        try
        {
            var file = Path.Combine(folder.FullName, "sino_03.quest");
            await File.WriteAllTextAsync(file, Newcomer.Shipped("sino_03.quest"), ct);
            var told = new List<string>();
            using var play = await QuestPlay.StartAsync(file, new QuestPlayOptions(TwoPaths.MinimumLevel, player.Player.PlayerClass, player.Player.Empire, Language.Pt), 0, told.Add, ct);
            play.Should().NotBeNull(string.Join('\n', told));
            var read = 0;

            async Task BothAsync(string what, string? wrong, Func<Task> theBot)
            {
                wrong.Should().BeNull(what);
                play.Trouble().Should().BeNull(what);
                await theBot();
                for (; read < play.Pages.Count; read++)
                {
                    var page = await bot.ReadQuestAsync(HeadlessClient.DefaultTimeout, ct);
                    page.Should().BeEquivalentTo(QuestPage.Parse(page.Skin, play.Pages[read]), what);
                }

                var (state, flags) = play.Saved;
                await TestServer.WaitUntilAsync(async () => await server.ReadAsync(() => player.QuestOf(TwoPaths.Id).State.Name) == state, $"{what}: the step is '{state}' on both", ct);
                (await server.ReadAsync(() => player.QuestOf(TwoPaths.Id).State.Flags.ToArray())).Should().BeEquivalentTo(flags, what);
            }

            Task TalkAsync() => BothAsync("talk", play.Talk("woman"), () => bot.SendAsync(new ClickNpc { Vid = woman.Vid }, ct));
            Task AnswerAsync(byte option) => BothAsync($"answer {option}", play.Answer(option), () => bot.AnswerQuestAsync(option, ct));
            async Task CloseAsync()
            {
                play.Close();
                await bot.ContinueQuestAsync(ct);
            }

            Task KillAsync(int wolves) => BothAsync($"kill {wolves}", play.Kill("wolf", wolves), () => server.OnTheTickAsync(() =>
            {
                for (var i = 0; i < wolves; i++) player.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.Kill, TwoPaths.Wolf));
            }));

            await TalkAsync();
            await AnswerAsync(1); // not now
            await CloseAsync();
            await TalkAsync();
            await AnswerAsync(0); // accepted: the question follows
            await AnswerAsync(2); // I do not know yet
            await CloseAsync();
            await TalkAsync();
            await AnswerAsync(1); // the second path
            await AnswerAsync(1); // let me think
            await CloseAsync();
            await TalkAsync();
            await AnswerAsync(0);
            await AnswerAsync(0); // I am sure
            await CloseAsync();
            await BothAsync("a point in a skill", play.RaiseSkill(0), () => server.OnTheTickAsync(() => player.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.SkillUp, (uint)ESkill.FINGER_STRIKE, 1))));
            await KillAsync(14);
            await TalkAsync();
            await CloseAsync();
            await KillAsync(1);
            var yang = await server.ReadAsync(() => player.Player.Gold);
            var before = play.Player.Player.Gold;
            await TalkAsync();

            play.State.Name.Should().Be("done");
            read.Should().BeGreaterThan(10);
            (await server.ReadAsync(() => player.Player.Gold) - yang).Should().Be(play.Player.Player.Gold - before).And.Be(3000u);
            play.Bag.Should().Contain(TwoPaths.BluePotion, 5);
            (await server.ReadAsync(() => player.Player.SkillGroup)).Should().Be(play.Player.Player.SkillGroup);
            told.Should().NotContain(l => l.StartsWith("[log]", StringComparison.Ordinal));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}

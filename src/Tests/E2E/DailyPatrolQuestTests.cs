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
/// QC-08, D1 "The Dusk Patrol" (sino_d1) with the real text file: the round is accepted, thirty wolves of the level, the reward, "done today", and open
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
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "content", "quests", "sino_d1.json"))) dir = dir.Parent;
        var root = Path.Combine(dir?.FullName ?? throw new FileNotFoundException("content/quests/sino_d1.json"), "content", "quests");
        return new TestServer
        {
            ExtraExperience = string.Concat(Enumerable.Range(6, 14).Select(i => $"{i * 1000}\n")),
            Npcs = [DailyPatrolQuest.Captain, BellRingsQuest.Smith],
            Copies = [DailyPatrolQuest.GreyAlpha],
            QuestTexts = new Dictionary<string, string>
            {
                ["shipped/sino_d1.json"] = File.ReadAllText(Path.Combine(root, "sino_d1.json")),
                ["shipped/sino_07.json"] = "{}", // M7 must be on to be done
                ["shipped/sino_06.json"] = "{}",
                ["shipped/sino_05.json"] = "{}",
            },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            ReplaceServices = s => s.AddSingleton<TimeProvider>(clock),
        };
    }
#pragma warning restore CA1849, VSTHRD103

    [Theory]
    [InlineData(10, 105u)]
    [InlineData(12, 105u)]
    [InlineData(13, 106u)]
    [InlineData(15, 106u)]
    [InlineData(16, 107u)]
    [InlineData(30, 107u)]
    public void TheMonsterOfTheRound_FollowsTheLevel(int level, uint monster) => DailyPatrolQuest.MonsterOf(level).Should().Be(monster);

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
        var captain = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, DailyPatrolQuest.Captain);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == captain.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 16);
            player.Quests.Values.OfType<BellRingsQuest>().Single().State.SetName("done");
        });
        var quest = player.Quests.Values.OfType<DailyPatrolQuest>().Single();

        async Task<QuestPage> ClickAsync(string expected)
        {
            await bot.SendAsync(new ClickNpc { Vid = captain.Vid }, ct);
            while (true)
            {
                var page = await bot.ReadQuestAsync(Timeout, ct); // a page left over from the dialog before is skipped
                if (page.Text.Contains(expected, StringComparison.Ordinal)) return page;
            }
        }

        (await ClickAsync("trinta Lobos Alfa Cinza")).Text.Should().Contain("trinta Lobos Alfa Cinza");
        await bot.AnswerQuestAsync(1, ct); // today not
        quest.State.Name.Should().BeEmpty();

        (await ClickAsync("trinta")).Choices.Should().HaveCount(2);
        await bot.AnswerQuestAsync(0, ct);
        // the answer is not a page the server sends after the step: the state moves first and the flags a moment later, so wait for the last of them
        await TestServer.WaitUntilAsync(() => Task.FromResult(quest.State.Name == "run"), "the round runs", ct);
        quest.State.GetFlag("kind").Should().Be(107, "the state and its flags moved in one step");

        await server.OnTheTickAsync(() => quest.State.SetFlag("kills", 29));
        var wolf = server.SpawnMonster(DailyPatrolQuest.GreyAlpha, player.PositionX, player.PositionY + 80);
        await bot.WaitForAsync<SpawnCharacter>(c => c.Vid == wolf.Vid, Timeout, ct);
        await server.OnTheTickAsync(() => wolf.Damage(player, EDamageType.NORMAL, int.MaxValue));
        await TestServer.WaitUntilAsync(() => Task.FromResult(quest.State.GetFlag("kills") == 30), "thirty kills", ct);

        (await ClickAsync("Ronda feita")).Text.Should().Contain("Ronda feita");
        await bot.ContinueQuestAsync(ct);
        quest.State.Name.Should().Be("rest");
        player.Inventory.Items.Where(i => i.ItemId == DailyPatrolQuest.RedPotion).Sum(i => (int)i.Count).Should().Be(5);

        (await ClickAsync("Já fizeste a ronda de hoje")).Text.Should().Contain("Já fizeste a ronda de hoje");
        await bot.ContinueQuestAsync(ct);
        quest.State.Name.Should().Be("rest");

        clock.Ahead = TimeSpan.FromDays(1);
        (await ClickAsync("trinta")).Text.Should().Contain("trinta");
        await bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(quest.State.Name == "run"), "the round runs", ct);
    }
}

using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Pallasite.API.Game.Types.Quest;
using Xunit;
using QuestPage = Pallasite.API.Packets.Quest.QuestPage;

namespace E2E;

/// <summary>The quest window's page (0xEE): sent only to a client that asked (0xED), with marks in the body, and with the prizes of the reward that pays</summary>
public sealed class QuestWindowTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private const string Texts = """
        {
          "title": { "pt": "Os Lobos", "en": "The Wolves" },
          "line1": { "pt": "Abate *{count:wolves}* {monster:102}.", "en": "Slay *{count:wolves}* {monster:102}." },
          "line2": { "pt": "Fala com {npc:guard|a Guarda}.", "en": "Talk to {npc:guard|the Guard}." },
          "wolves.step": { "pt": "Lobos", "en": "Wolves" }
        }
        """;

    private static TestServer NewServer() => new()
    {
        QuestTexts = new Dictionary<string, string> { ["shipped/janela_t.json"] = Texts },
        GameSettings = o => o.Quests.RefuseBadTexts = true,
    };

    private static readonly QuestReward Prize = new(1_000, 2_000, [new QuestRewardItem(27002, 5), new QuestRewardItem(27005, 3)]);

    [Quest("janela_t", Texts = true)]
    public sealed class WindowQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        protected override IReadOnlyList<QuestStep>? Steps => [new(QuestStepKind.Monster, "wolves.step", 3, 20)];

        public override void Init() => RegisterNpcClickEvent("Janela", TestServer.WildDog, (_, _) => TalkAsync());

        private async Task TalkAsync()
        {
            if (State.Name.Length == 0)
            {
                State.SetName("hunt");
                ShowPage(QuestPageState.Offered, 1, 1, ["line1", "line2"], Prize, level: 5, speaker: "Guarda");
                Line("line1");
            }
            else
            {
                var paid = await CompleteAsync("hunt", "done", Prize);
                if (paid == QuestRewardResult.Granted) Line("line2");
            }

            Done();
        }
    }

    [Fact]
    public async Task OnlyAClientThatAsked_GetsThePage_WithTheMarksAndThePrizesThatArePaidAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        server.Services.GetRequiredService<IQuestManager>().RegisterQuest(typeof(WindowQuest));
        var (plain, _) = await server.EnterGameAsync("simples", "Simples", ct);
        await using var _a = plain;
        var (bot, _) = await server.EnterGameAsync("janela", "Janela", ct);
        await using var _b = bot;
        var npc = server.SpawnMonster(TestServer.WildDog, server.Player("Janela").PositionX + 100, server.Player("Janela").PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, Timeout, ct);
        await bot.SendAsync(new QuestStepsAsk(), ct);

        await bot.SendAsync(new ClickNpc { Vid = npc.Vid }, ct);
        var page = await bot.WaitForAsync<QuestPage>(null, Timeout, ct);
        page.Should().BeEquivalentTo(new { State = (byte)0, Page = (byte)1, Pages = (byte)1, QuestId = "janela_t", Level = (ushort)5, Title = "Os Lobos", Speaker = "Guarda", Experience = 2_000u, Yang = 1_000u });
        page.Steps.Should().Equal(new QuestPageStep(QuestSteps.Monster, 3, 20, "Lobos", ""));
        var body = System.Text.Encoding.UTF8.GetString(page.Body);
        body.Should().Contain("Abate ").And.Contain("Guarda").And.NotContain("[");
        page.Body.Should().Contain(QuestMarks.TokenMark, "the marks are tokens in the body, not words");

        // what the page shows is what is paid
        var shown = page.Items.Select(i => (i.Vnum, i.Count)).ToArray();
        var before = server.Player("Janela").Player.Gold;
        await bot.SendAsync(new ClickNpc { Vid = npc.Vid }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(((PlayerEntity)server.Player("Janela")).QuestOf("janela_t").State.Name == "done"), "paid", ct);
        server.Player("Janela").Player.Gold.Should().Be(before + page.Yang);
        var bag = await server.ReadAsync(() => ((PlayerEntity)server.Player("Janela")).Inventory.Items.ToList());
        foreach (var (vnum, count) in shown) bag.Where(i => i.ItemId == vnum).Sum(i => i.Count).Should().BeGreaterThanOrEqualTo(count);
        shown.Should().Equal(Prize.Items!.Select(i => (i.Vnum, (ushort)i.Count)));

        var none = async () => await plain.WaitForAsync<QuestPage>(null, TimeSpan.FromSeconds(1), ct);
        await none.Should().ThrowAsync<TimeoutException>("a client that did not ask gets no page");
    }
}

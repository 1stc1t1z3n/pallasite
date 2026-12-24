using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.Quest;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Two code quests of one person, both named after him: the buttons of the list carry the title of each quest, not "Captain" twice</summary>
public sealed class QuestButtonsTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    [Quest("botao_a", Texts = true)]
    public sealed class FirstQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init() => RegisterNpcClickEvent("Chefe", TestServer.WildDog, (_, _) => { Done(); return Task.CompletedTask; });
    }

    [Quest("botao_b", Texts = true)]
    public sealed class SecondQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init() => RegisterNpcClickEvent("Chefe", TestServer.WildDog, (_, _) => { Done(); return Task.CompletedTask; });
    }

    [Fact]
    public async Task TwoButtonsWithTheSameName_ReadAsTheTitlesOfTheirQuestsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string>
            {
                ["shipped/botao_a.json"] = """{ "title": { "pt": "A Pedra", "en": "The Stone" } }""",
                ["shipped/botao_b.json"] = """{ "title": { "pt": "O Sino", "en": "The Bell" } }""",
            },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
        };
        await server.InitializeAsync();
        var manager = server.Services.GetRequiredService<IQuestManager>();
        manager.RegisterQuest(typeof(FirstQuest));
        manager.RegisterQuest(typeof(SecondQuest));
        var (bot, _) = await server.EnterGameAsync("botoes", "Botoes", ct);
        await using var _ = bot;
        var player = server.Player("Botoes");
        var person = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == person.Vid, Timeout, ct);

        await bot.SendAsync(new ClickNpc { Vid = person.Vid }, ct);
        var page = await bot.ReadQuestAsync(Timeout, ct);
        page.Choices.Should().Equal("A Pedra", "O Sino", "Fechar"); // and the way out
    }
}

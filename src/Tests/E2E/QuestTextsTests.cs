using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game.Quest;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>QM-10: the NPC says what its quest's files say, in the language of the player (the seed has no NPC: the test monster talks)</summary>
public sealed class QuestTextsTests
{
    [Quest("e2e_texts")]
    public sealed class Talker(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init() => RegisterNpcClickEvent("Talker", TestServer.WildDog, (_, _) => TalkAsync());

        private async Task TalkAsync()
        {
            Line("greet", Player.Name);
            Line("next");
            await NextAsync();
            var choice = await ChoiceAsync(false, Say("yes.option"), Say("no.option"));
            Line(choice == 0 ? "said.yes" : "said.no");
            Done();
        }
    }

    [Quest("e2e_marks")]
    public sealed class Marked(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init() => RegisterNpcClickEvent("Marked", TestServer.WildDog, (_, _) => AskAsync());

        private async Task AskAsync()
        {
            var refused = 0;
            foreach (var bad in new[] { "a;b", "a|b", "a]b" })
            {
                try
                {
                    await ChoiceAsync(false, "ok", bad);
                }
                catch (ArgumentException)
                {
                    refused++;
                }
            }

            Text($"refused {refused}");
            Done();
        }
    }

    [Fact]
    public async Task AnOptionWithTheMarksOfTheScript_IsRefused_AndNeverReachesTheClient()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        server.Services.GetRequiredService<IQuestManager>().RegisterQuest(typeof(Marked));
        var (bot, _) = await server.EnterGameAsync("marcado", "Marcado", ct);
        await using var _ = bot;
        var player = server.Player("Marcado");
        var npc = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ClickNpc { Vid = npc.Vid }, ct);

        var script = await bot.WaitForAsync<QuestScript>(_ => true, HeadlessClient.DefaultTimeout, ct);
        Assert.Contains("refused 3", script.Source, StringComparison.Ordinal);
        Assert.DoesNotContain("a;b", script.Source, StringComparison.Ordinal);
        Assert.DoesNotContain("a]b", script.Source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheNpcSaysWhatTheFilesSay()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string>
            {
                ["e2e_texts.json"] = """
                {
                  "greet": {"pt": "Bom dia, {0}.", "en": "Good morning, {0}."},
                  "next": {"pt": "Vamos.", "en": "Come."},
                  "yes.option": {"pt": "Sim", "en": "Yes"},
                  "no.option": {"pt": "Não", "en": "No"},
                  "said.yes": {"pt": "Disseste sim.", "en": "You said yes."},
                  "said.no": {"pt": "Disseste não.", "en": "You said no."}
                }
                """,
            },
        };
        await server.InitializeAsync();
        server.Services.GetRequiredService<IQuestManager>().RegisterQuest(typeof(Talker));
        var (bot, _) = await server.EnterGameAsync("falador", "Falador", ct);
        await using var _ = bot;
        var player = server.Player("Falador");
        var npc = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ClickNpc { Vid = npc.Vid }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("Bom dia, Falador."), HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new QuestAnswer { Answer = 254 }, ct); // [NEXT]
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("1;Sim|2;N"), HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new QuestAnswer { Answer = 0 }, ct);
        await bot.WaitForAsync<QuestScript>(s => s.Source.Contains("Disseste sim."), HeadlessClient.DefaultTimeout, ct);
    }

    [Fact]
    public async Task ATextThatBreaksTheLimits_StopsTheStartOfTheDevelopmentServer()
    {
#pragma warning disable CA2000 // disposed below, inside the try: the host never started and may throw again
        var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string>
            {
                ["e2e_texts.json"] = $$$"""{"greet": {"pt": "{{{new string('a', 51)}}}", "en": "{{{new string('a', 51)}}}"}}""",
            },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
        };
#pragma warning restore CA2000

        var thrown = await Assert.ThrowsAnyAsync<Exception>(async () => await server.InitializeAsync());

        Assert.Contains("at most 50", thrown.ToString(), StringComparison.Ordinal);
        try
        {
            await server.DisposeAsync(); // the host that never started may say the same again
        }
        catch (Exception e) when (e.ToString().Contains("quest texts", StringComparison.Ordinal))
        {
        }
    }
}

using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// A quest that cannot run in this realm says nothing at its NPC: its NPC is not an
/// NPC of the monsters' table (a shipped quest is left out, with a line in the log), or the realm lists it in <c>Game:Quests:Off</c>
/// </summary>
public sealed class QuestOffTests
{
    private const uint Npc = 20355;

    private static Dictionary<string, string> Shipped() => new() { ["shipped/q_off.quest"] = Newcomer.Stub("q_off", Npc) };

    private static async Task AssertSilentAsync(TestServer server, CancellationToken ct)
    {
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("desligado", "Desligado", ct);
        await using var _ = bot;
        var player = server.Player("Desligado");
        var npc = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, Npc);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ClickNpc { Vid = npc.Vid }, ct);
        await Task.Delay(500, ct);

        Assert.False(bot.TryTake<QuestScript>(null, out var script), "an NPC of a quest that is off says nothing");
    }

    /// <summary>A realm that updates with a quest in JSON, the form before the scripts: it would only go missing, so the start stops and says what to do with it</summary>
    [Fact]
    public async Task AQuestInJson_StopsTheStart_WithItsNameAndThePageAsync()
    {
        var files = Shipped();
        files["q_own.quest.json"] = """{ "format": 1, "id": "q_own", "npcs": { "boss": 20355 } }""";
        files["q_own.json"] = """{ "back": { "pt": "Volta.", "en": "Back." } }""";
#pragma warning disable CA2000 // disposed below: the host throws again on stop
        var server = new TestServer { QuestTexts = files, Npcs = [Npc], GameSettings = o => o.Quests.RefuseBadTexts = true };
#pragma warning restore CA2000

        var stop = await Assert.ThrowsAsync<FatalLoadException>(async () => await server.InitializeAsync());

        Assert.Contains("quests/q_own.quest.json", stop.Message, StringComparison.Ordinal);
        Assert.Contains("docs/guide/guides/writing-quests.md, 'From a quest in JSON'", stop.Message, StringComparison.Ordinal);
        await Assert.ThrowsAsync<FatalLoadException>(async () => await server.DisposeAsync()); // the host says it again when it stops
    }

    [Fact]
    public async Task WithAnNpcThatTheTableDoesNotHave_TheShippedQuestIsLeftOutAsync()
    {
        await using var server = new TestServer { QuestTexts = Shipped(), Npcs = [] };
        await AssertSilentAsync(server, TestContext.Current.CancellationToken);
        Assert.Contains(server.Logs, l => l.Contains("Quests left out", StringComparison.Ordinal) && l.Contains($"NPC {Npc} is not in", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnIdInTheOffList_TurnsTheQuestOffAsync()
    {
        await using var server = new TestServer
        {
            QuestTexts = Shipped(),
            Npcs = [Npc],
            Configuration = new Dictionary<string, string?> { ["Game:Quests:Off:0"] = "q_off" },
        };
        await AssertSilentAsync(server, TestContext.Current.CancellationToken);
        Assert.Contains(server.Logs, l => l.Contains("Quest q_off is off", StringComparison.Ordinal) && l.Contains("Game:Quests:Off", StringComparison.Ordinal));
    }
}

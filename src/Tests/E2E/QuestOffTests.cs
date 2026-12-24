using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// A quest from a file that cannot run in this realm says nothing at its NPC: its texts file is missing (the start stops with the fault), its NPC is not an
/// NPC of the monsters' table (a shipped quest is left out, with a line in the log), or the realm lists it in <c>Game:Quests:Off</c>
/// </summary>
public sealed class QuestOffTests
{
    private const uint Npc = 20355;

    private const string Texts = """{ "back": { "pt": "Volta.", "en": "Back." }, "w.step": { "pt": "Cães", "en": "Dogs" } }""";

    private const string File = """{ "format": 1, "id": "q_off", "npcs": { "boss": 20355 }, "start": { "npc": "boss" }, "steps": [{ "id": "gather", "kind": "kill", "monsters": [101], "count": 1, "shows": { "text": "w.step", "kind": "monster" }, "turnIn": { "npc": "boss", "text": "back" } }] }""";

    private static Dictionary<string, string> Shipped(bool texts = true) =>
        texts ? new() { ["shipped/q_off.json"] = Texts, ["shipped/q_off.quest.json"] = File } : new() { ["shipped/q_off.quest.json"] = File };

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

    [Fact]
    public async Task WithoutItsTextsFile_TheStartStopsWithTheFaultAsync()
    {
#pragma warning disable CA2000 // disposed below: the host throws again on stop
        var server = new TestServer { QuestTexts = Shipped(texts: false), Npcs = [Npc] };
#pragma warning restore CA2000

        var stop = await Assert.ThrowsAsync<FatalLoadException>(async () => await server.InitializeAsync());

        Assert.Contains("q_off.json (the texts) is missing", stop.Message, StringComparison.Ordinal);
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

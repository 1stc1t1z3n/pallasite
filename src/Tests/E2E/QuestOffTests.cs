using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game.Quest;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// A quest that cannot run in this realm is off, with one line in the log, and its NPC does nothing from it: its texts file is missing, its NPC is
/// not an NPC of the monsters' table, or the realm lists it in <c>Game:Quests:Off</c> (the numbers mean something else there)
/// </summary>
public sealed class QuestOffTests
{
    private const string Texts = """{"captain.1": {"pt": "Olá.", "en": "Hello."}}""";

    private static async Task AssertOffAsync(TestServer server, CancellationToken ct)
    {
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("desligado", "Desligado", ct);
        await using var _ = bot;
        var player = server.Player("Desligado");
        var npc = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, NewcomerQuest.Captain);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == npc.Vid, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new ClickNpc { Vid = npc.Vid }, ct);
        await Task.Delay(500, ct);

        Assert.False(bot.TryTake<QuestScript>(null, out var script), "an NPC of a quest that is off says nothing");
        Assert.Contains(server.Logs, l => l.Contains("Quest sino_01 is off", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithoutItsTextsFile_TheQuestIsOffAsync()
    {
        await using var server = new TestServer { Npcs = [NewcomerQuest.Captain, NewcomerQuest.Guard] };
        await AssertOffAsync(server, TestContext.Current.CancellationToken);
        // an error, not a line among others: a release without its shipped texts must be noticed
        Assert.Contains(server.Logs, l => l.StartsWith("Error ", StringComparison.Ordinal) && l.Contains("quests/sino_01.json is missing", StringComparison.Ordinal));
    }

    [Fact]
    public async Task WithAnNpcThatTheTableDoesNotHave_TheQuestIsOffAsync()
    {
        await using var server = new TestServer { QuestTexts = new Dictionary<string, string> { ["shipped/sino_01.json"] = Texts }, Npcs = [NewcomerQuest.Captain] };
        await AssertOffAsync(server, TestContext.Current.CancellationToken);
        Assert.Contains(server.Logs, l => l.Contains($"NPC {NewcomerQuest.Guard} is not in", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnIdInTheOffList_TurnsTheQuestOffAsync()
    {
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string> { ["shipped/sino_01.json"] = Texts },
            Npcs = [NewcomerQuest.Captain, NewcomerQuest.Guard],
            Configuration = new Dictionary<string, string?> { ["Game:Quests:Off:0"] = "sino_01" },
        };
        await AssertOffAsync(server, TestContext.Current.CancellationToken);
        Assert.Contains(server.Logs, l => l.Contains("Game:Quests:Off", StringComparison.Ordinal));
    }
}

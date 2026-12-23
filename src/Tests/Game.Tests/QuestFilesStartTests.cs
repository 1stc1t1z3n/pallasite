using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.Game;
using Pallasite.Game.Quest;

namespace Game.Tests;

/// <summary>A quest file that is wrong stops the start with every fault, as a dungeon file does: nothing runs in its place</summary>
public sealed class QuestFilesStartTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "qstart-" + Guid.NewGuid().ToString("N"));

    public QuestFilesStartTests() => Directory.CreateDirectory(Path.Combine(_root, "quests", "shipped"));

    public void Dispose() => Directory.Delete(_root, true);

    private const string Good = """
        { "format": 1, "id": "q_one", "npcs": { "boss": 20355 }, "start": { "npc": "boss", "pages": [["a"]] },
          "steps": [{ "id": "run", "kind": "kill", "monsters": [106], "count": 5, "turnIn": { "npc": "boss" } }] }
        """;

    private async Task LoadAsync(string shipped, string? realm = null)
    {
        await File.WriteAllTextAsync(Path.Combine(_root, "quests", "shipped", "q_one.quest.json"), shipped, TestContext.Current.CancellationToken);
        if (realm is not null) await File.WriteAllTextAsync(Path.Combine(_root, "quests", "q_one.quest.json"), realm, TestContext.Current.CancellationToken);
        using var files = new PhysicalFileProvider(_root);
        var services = new ServiceCollection().AddSingleton<IFileProvider>(files).BuildServiceProvider();
        await new QuestManager(services, NullLogger<QuestManager>.Instance).LoadAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task AGoodFile_Starts()
    {
        await LoadAsync(Good);
    }

    [Fact]
    public async Task AFaultyRealmFile_StopsTheStart_TheShippedOneDoesNotRunInItsPlace()
    {
        var stop = await Assert.ThrowsAsync<FatalLoadException>(() => LoadAsync(Good, Good.Replace("\"count\": 5", "\"count\": 5000, \"nonsense\": 1")));

        stop.Message.Should().Contain("quests/q_one.quest.json").And.Contain("unknown_field").And.Contain("over_limit", "every fault comes at once");
    }

    [Fact]
    public async Task AFileWithEnabledFalse_MustBeRightToo()
    {
        await LoadAsync(Good, Good.Replace("\"id\": \"q_one\",", "\"id\": \"q_one\", \"enabled\": false,"));
        await Assert.ThrowsAsync<FatalLoadException>(() => LoadAsync(Good, "{ \"enabled\": false }"));
    }
}

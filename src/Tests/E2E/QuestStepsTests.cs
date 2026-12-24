using AwesomeAssertions;
using Pallasite.API.Packets.Quest;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>QM-12: the things a quest asks for (QuestSteps, 0xED), sent only to a client that asked, one packet for the changes of a tick; the sixth quest has a duel and wolves</summary>
public sealed class QuestStepsTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

#pragma warning disable CA1849, VSTHRD103 // a test seed read, before the server starts
    private static TestServer NewServer()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "content", "quests", "sino_06.json"))) dir = dir.Parent;
        var root = Path.Combine(dir?.FullName ?? throw new FileNotFoundException("content/quests/sino_06.json"), "content", "quests");
        return new TestServer
        {
            Npcs = [CaptainsTrial.Captain],
            Copies = [CaptainsTrial.GreyWolf],
            QuestTexts = new Dictionary<string, string>
            {
                ["shipped/sino_06.json"] = File.ReadAllText(Path.Combine(root, "sino_06.json")),
                ["shipped/sino_06.quest.json"] = File.ReadAllText(Path.Combine(root, "sino_06.quest.json")),
                ["shipped/sino_05.json"] = """{ "back": { "pt": "Volta.", "en": "Back." }, "w.step": { "pt": "Cães", "en": "Dogs" } }""",
                ["shipped/sino_05.quest.json"] = """{ "format": 1, "id": "sino_05", "npcs": { "captain": 20355 }, "start": { "npc": "captain" }, "steps": [{ "id": "stub", "kind": "kill", "monsters": [101], "count": 1, "shows": { "text": "w.step", "kind": "monster" }, "turnIn": { "npc": "captain", "text": "back" } }] }""",
            },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
        };
    }
#pragma warning restore CA1849, VSTHRD103

    [Fact]
    public async Task AClientThatAsks_GetsTheStepsOnce_AndOnePacketForTheChangesOfATickAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("passos", "Passos", ct);
        await using var _ = bot;
        var quest = ((PlayerEntity)server.Player("Passos")).QuestOf(CaptainsTrial.Id);

        await server.OnTheTickAsync(() => quest.State.SetName("run"));
        await bot.WaitForAsync<QuestInfo>(q => q.Begin == true, Timeout, ct);
        var early = async () => await bot.WaitForAsync<QuestSteps>(null, TimeSpan.FromSeconds(1), ct);
        await early.Should().ThrowAsync<TimeoutException>("it has not asked");

        await bot.SendAsync(new QuestStepsAsk(), ct);
        var first = await bot.WaitForAsync<QuestSteps>(null, Timeout, ct);
        first.Steps.Should().Equal(
            new QuestStepEntry(QuestSteps.Duel, 0, 1, first.Steps[0].Text),
            new QuestStepEntry(QuestSteps.Monster, 0, 20, first.Steps[1].Text));
        first.Steps[1].Text.Should().Be("Lobos Cinza");

        await bot.SendAsync(new QuestStepsAsk(), ct); // after the first: does nothing
        var again = async () => await bot.WaitForAsync<QuestSteps>(null, TimeSpan.FromSeconds(1), ct);
        await again.Should().ThrowAsync<TimeoutException>("a second ask does nothing");

        await server.OnTheTickAsync(() =>
        {
            quest.State.SetFlag("duel", 1);
            quest.State.AddFlag("wolves", 2);
            quest.State.AddFlag("wolves", 3);
        });
        var changed = await bot.WaitForAsync<QuestSteps>(null, Timeout, ct);
        changed.Index.Should().Be(first.Index);
        changed.Steps.Select(s => (s.Kind, s.Done, s.Total)).Should().Equal((QuestSteps.Duel, (ushort)1, (ushort)1), (QuestSteps.Monster, (ushort)5, (ushort)20));

        await server.OnTheTickAsync(() => quest.State.SetName("waiting")); // a step that asks for nothing: the panel is told to drop the old list
        (await bot.WaitForAsync<QuestSteps>(null, Timeout, ct)).Steps.Should().BeEmpty();
    }
}

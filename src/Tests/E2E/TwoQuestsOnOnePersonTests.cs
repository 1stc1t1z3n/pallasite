using AwesomeAssertions;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>When one person has two quests, the dialog lists them and each button carries the title of its quest in the player's language</summary>
public sealed class TwoQuestsOnOnePersonTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private const uint Person = 20355, Wolf = 106;

    private static string Definition(string id) => $$"""
        { "format": 1, "id": "{{id}}", "npcs": { "boss": {{Person}} }, "start": { "npc": "boss", "pages": [["start"]] },
          "steps": [{ "id": "run", "kind": "all", "turnIn": { "npc": "boss" },
            "steps": [{ "id": "wolves", "kind": "kill", "monsters": [{{Wolf}}], "count": 3 }] }] }
        """;

    private static string Texts(string pt, string en) => $$"""{ "title": { "pt": "{{pt}}", "en": "{{en}}" }, "start": { "pt": "Vai.", "en": "Go." } }""";

    [Fact]
    public async Task EachButtonCarriesTheTitleOfItsQuestAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            Npcs = [Person],
            Copies = [Wolf],
            QuestTexts = new Dictionary<string, string>
            {
                ["shipped/pair_a.quest.json"] = Definition("pair_a"),
                ["shipped/pair_a.json"] = Texts("A primeira", "The first"),
                ["shipped/pair_b.quest.json"] = Definition("pair_b"),
                ["shipped/pair_b.json"] = Texts("A segunda", "The second"),
            },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("dupla", "Dupla", ct);
        await using var _ = bot;
        var player = server.Player("Dupla");
        var person = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, Person);

        await bot.WaitForAsync<SpawnCharacter>(c => c.Vid == person.Vid, Timeout, ct);
        await bot.SendAsync(new ClickNpc { Vid = person.Vid }, ct);

        var page = await bot.ReadQuestAsync(Timeout, ct);
        page.Choices.Should().Equal("A primeira", "A segunda");
    }
}

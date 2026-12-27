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

    private static string Quest(string id, string title, string level = "") => Newcomer.Stub(id, Person, title, "run", Wolf, level);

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
                ["shipped/pair_a.quest"] = Quest("pair_a", "\"A primeira\" | \"The first\""),
                ["shipped/pair_b.quest"] = Quest("pair_b", "\"A segunda\" | \"The second\""),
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
        page.Choices.Should().Equal("A primeira", "A segunda", "Fechar"); // and the way out
    }

    [Fact]
    public async Task ALevelOverTheMaximum_IsNotOfferedTheQuestAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            ExtraExperience = string.Concat(Enumerable.Range(6, 14).Select(i => $"{i * 1000}\n")),
            Npcs = [Person],
            Copies = [Wolf],
            QuestTexts = new Dictionary<string, string>
            {
                ["shipped/pair_a.quest"] = Quest("pair_a", "\"A primeira\" | \"The first\"", "level 1 to 5"),
                ["shipped/pair_b.quest"] = Quest("pair_b", "\"A segunda\" | \"The second\""),
            },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("alto", "Alto", ct);
        await using var _ = bot;
        var player = (Pallasite.Game.World.Entities.PlayerEntity)server.Player("Alto");
        var person = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, Person);
        await bot.WaitForAsync<SpawnCharacter>(c => c.Vid == person.Vid, Timeout, ct);
        await server.OnTheTickAsync(() => player.SetPoint(Pallasite.API.Game.Types.Entities.EPoint.LEVEL, 10));

        await bot.SendAsync(new ClickNpc { Vid = person.Vid }, ct);

        var shown = await bot.ReadQuestAsync(Timeout, ct);
        shown.Choices.Should().NotContain("A primeira", "the first quest is for levels up to 5: only the second answers, and talks at once").And.HaveCount(2);
        await bot.SendAsync(new Pallasite.API.Packets.Quest.QuestAnswer { Answer = 0 }, ct);
        await TestServer.WaitUntilAsync(() => server.ReadAsync(() => player.QuestOf("pair_b").State.Name == "run"), "the second quest began", ct);
        player.QuestOf("pair_a").State.Name.Should().BeEmpty();
    }
}

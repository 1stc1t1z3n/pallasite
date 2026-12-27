using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;
using QuestPage = Pallasite.HeadlessClient.QuestPage;

namespace E2E;

/// <summary>
/// QC-01, M1 "Newcomer" (sino_01), played by a bot from the Captain to the reward with the real text file of the quest: leaving in the middle
/// keeps the counter, the potions and the reward are given once, a full bag keeps the step. The Captain and the Guard are the seed's wild dog
/// made NPCs (<see cref="TestServer.SpawnGuard"/>).
/// </summary>
public sealed class NewcomerQuestTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    /// <summary>Total experience from the level and the points in it (the test table: 300, 800, 1500, 2500, 4300)</summary>
    private static long Total(IPlayerEntity p) => new[] { 0, 300, 1100, 2600, 5100 }[p.Player.Level - 1] + p.Player.Experience;

    private static TestServer NewServer()
    {
        return new TestServer
        {
            QuestTexts = new Dictionary<string, string> { ["shipped/sino_01.quest"] = Newcomer.Shipped("sino_01.quest") },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [Newcomer.Captain, Newcomer.Guard],
            Copies = [171], // the dog of every second pack: the same to the eye, it counts too
        };
    }

    private static async Task<QuestPage> TalkAsync(HeadlessClient bot, MonsterEntity npc, CancellationToken ct)
    {
        await bot.SendAsync(new ClickNpc { Vid = npc.Vid }, ct);
        QuestPage page;
        do page = await bot.ReadQuestAsync(Timeout, ct); // the empty page that closed the accepted offer may come first
        while (page.Text.Length == 0);
        return page;
    }

    private static async Task<(HeadlessClient Bot, MonsterEntity Captain, MonsterEntity Guard)> EnterAsync(TestServer server, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync("recemchegado", "Recem", ct);
        var player = server.Player("Recem");
        var captain = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, Newcomer.Captain);
        var guard = server.SpawnGuard(TestServer.WildDog, player.PositionX - 100, player.PositionY, Newcomer.Guard);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == captain.Vid, Timeout, ct);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == guard.Vid, Timeout, ct);
        return (bot, captain, guard);
    }

    private static async Task KillDogsAsync(TestServer server, HeadlessClient bot, int count, CancellationToken ct, bool called = false)
    {
        var player = server.Player("Recem");
        for (var i = 0; i < count; i++)
        {
            var dog = server.SpawnMonster(i % 2 == 0 ? Newcomer.WildDog : 171, player.PositionX, player.PositionY + 80);
            dog.Called = called;
            await server.OnTheTickAsync(() =>
            {
                dog.Health = 1; // one hit: the test is about the quest, not the fight (the player is level 1)
                player.Health = player.GetPoint(Pallasite.API.Game.Types.Entities.EPoint.MAX_HP);
            });
            await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);
            await TestServer.KillAsync(bot, player, dog, ct, (int)dog.Proto.Hp - 1);
        }
    }

    private static async Task<int> SavedDogsAsync(TestServer server, uint characterId)
    {
        using var scope = server.Services.CreateScope();
        var saved = (await scope.ServiceProvider.GetRequiredService<IQuestStateRepository>().GetAsync(characterId)).SingleOrDefault(x => x.QuestId == Newcomer.Id);
        return saved?.Flags.FirstOrDefault(f => f.Key == "dogs").Value ?? -1;
    }

    /// <summary>
    /// Esc on the first page of an offer: the client sends the refusal (answer 1) while the server waits for Next. The talk ends there, and the
    /// same person (and another) answers the next click, not only after a new login.
    /// </summary>
    [Fact]
    public async Task ARefusalOnTheFirstPage_EndsTheTalk_AndThePeopleAnswerAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, captain, guard) = await EnterAsync(server, ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Recem");

        (await TalkAsync(bot, captain, ct)).HasNext.Should().BeTrue();
        await bot.AnswerQuestAsync(1, ct); // Esc on page 1: "not now"
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.CurrentQuest is null), "the talk is closed", Timeout, ct);

        (await TalkAsync(bot, captain, ct)).HasNext.Should().BeTrue("the same person answers again");
        await bot.AnswerQuestAsync(1, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.CurrentQuest is null), "the talk is closed again", Timeout, ct);

        await bot.SendAsync(new ClickNpc { Vid = guard.Vid }, ct); // another person: not the Captain's quest, a click must not be refused for a dead talk
        await Task.Delay(300, ct);
        player.CurrentQuest.Should().BeNull();
    }

    /// <summary>Two clicks in a row on the same person at a Next page: the second begins a new talk, and the first one that ends late does not clear it</summary>
    [Fact]
    public async Task TwoClicksInARowOnTheSamePerson_TheTalkIsAnsweredNormallyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, captain, _) = await EnterAsync(server, ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Recem");

        (await TalkAsync(bot, captain, ct)).HasNext.Should().BeTrue();
        (await TalkAsync(bot, captain, ct)).HasNext.Should().BeTrue("the second click begins the talk again");
        await Task.Delay(300, ct); // the end of the first wait has come by now
        player.CurrentQuest.Should().NotBeNull("the new talk is still open");
        await bot.ContinueQuestAsync(ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(player.QuestOf(Newcomer.Id).State.Name == "talk_guard"), "the quest is accepted", Timeout, ct);
    }

    [Fact]
    public async Task FromTheCaptainToTheReward_LeavingInTheMiddleKeepsTheCounterAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, captain, guard) = await EnterAsync(server, ct);
        var characterId = server.Player("Recem").Player.Id;

        // the Guard says nothing before the Captain
        await bot.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        await Task.Delay(300, ct);
        bot.TryTake<Pallasite.API.Packets.Quest.QuestScript>(null, out _).Should().BeFalse();

        // the Captain: two pages, and the quest begins
        var page = await TalkAsync(bot, captain, ct);
        page.HasNext.Should().BeTrue();
        page.Text.Should().EndWith("Há 3 noites que o sino não toca.", "the second page begins with the stone");
        await bot.ContinueQuestAsync(ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(((PlayerEntity)server.Player("Recem")).QuestOf(Newcomer.Id).State.Name == "talk_guard"), "the quest is accepted", ct);

        // the Guard: five potions, once
        page = await TalkAsync(bot, guard, ct);
        page.Text.Should().Contain("Procura-os", "the Guard says on which side the dogs are");
        await bot.ContinueQuestAsync(ct);
        (await bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Poções Vermelhas").And.Contain("bebe antes", "one line says when to drink");
        await bot.ContinueQuestAsync(ct);
        await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.NewcomerPotion && i.Count == 5, Timeout, ct);
        (await TalkAsync(bot, guard, ct)).Text.Should().Contain("Cães Selvagens que faltam: 10").And.Contain("Procura-os", "the Guard says on which side the dogs are");
        await bot.ContinueQuestAsync(ct);
        await server.OnTheTickAsync(() => server.Player("Recem").Inventory.Items.Where(i => i.ItemId == TestServer.NewcomerPotion).Sum(i => i.Count).Should().Be(5, "given once"));

        // a dog that was called does not count; five that were not do, then leaving
        await KillDogsAsync(server, bot, 1, ct, called: true);
        await KillDogsAsync(server, bot, 5, ct);
        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(async () => server.World.GetPlayer("Recem") is null && await SavedDogsAsync(server, characterId) == 5,
            "the logout saved the counter at 5", ct);

        // back, the counter is where it was; five more dogs and the reward
        (bot, captain, guard) = await EnterAsync(server, ct);
        await using (bot)
        {
            (await TalkAsync(bot, guard, ct)).Text.Should().Contain("Cães Selvagens que faltam: 5");
            await bot.ContinueQuestAsync(ct);
            await KillDogsAsync(server, bot, 5, ct);
            var player = server.Player("Recem");
            var (goldBefore, totalBefore) = (player.Player.Gold, Total(player));

            (await TalkAsync(bot, guard, ct)).Text.Should().Contain("10 a menos");
            await bot.ContinueQuestAsync(ct);

            player.Player.Gold.Should().Be(goldBefore + 1_000);
            (Total(player) - totalBefore).Should().Be(1_000);
            await bot.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
            await Task.Delay(300, ct);
            bot.TryTake<Pallasite.API.Packets.Quest.QuestScript>(null, out _).Should().BeFalse("a quest that is done says nothing");
            player.Player.Gold.Should().Be(goldBefore + 1_000, "the reward is given once");
        }
    }

    [Fact]
    public async Task AFullBag_KeepsTheStepAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, captain, guard) = await EnterAsync(server, ct);
        await using var _ = bot;
        await TalkAsync(bot, captain, ct);
        await bot.ContinueQuestAsync(ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(((PlayerEntity)server.Player("Recem")).QuestOf(Newcomer.Id).State.Name == "talk_guard"), "the quest is accepted", ct);

        var player = server.Player("Recem");
        await server.OnTheTickAsync(async () =>
        {
            using var move = MoveScope.Begin(MoveReason.GmCommand);
            for (var n = 0; n < 1_000; n++)
            {
                if (!await player.Inventory.PlaceItemAsync(new ItemInstance { ItemId = TestServer.RedPotion, Count = 1, PlayerId = player.Player.Id })) break;
            }
        });

        (await TalkAsync(bot, guard, ct)).Text.Should().Contain("Não tens espaço para o que te quero dar.");
        await bot.ContinueQuestAsync(ct);
        (await TalkAsync(bot, guard, ct)).Text.Should().Contain("Não tens espaço", "the step did not move");
        await bot.ContinueQuestAsync(ct);
        await server.OnTheTickAsync(() => player.Inventory.Items.Any(i => i.ItemId == TestServer.NewcomerPotion).Should().BeFalse());
    }

    [Fact]
    public async Task AClientThatAsked_GetsTheQuestWindowPage_OfferedThenRunning_BeforeTheLinesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, captain, guard) = await EnterAsync(server, ct);
        await using var _ = bot;
        await bot.SendAsync(new Pallasite.API.Packets.Quest.QuestStepsAsk(), ct);
        await server.OnTheTickAsync(() => { }); // the ask is answered before the click

        await bot.SendAsync(new ClickNpc { Vid = captain.Vid }, ct);
        var offered = await bot.WaitForAsync<Pallasite.API.Packets.Quest.QuestPage>(p => p.State == 0 && p.Page == 1, Timeout, ct);
        (offered.Pages, offered.Title, offered.Yang, offered.Experience).Should().Be((2, "Recém-Chegado", 1_000u, 1_000u));
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.ContinueQuestAsync(ct);
        await bot.WaitForAsync<Pallasite.API.Packets.Quest.QuestPage>(p => p.State == 0 && p.Page == 2, Timeout, ct);
        await bot.ReadQuestAsync(Timeout, ct);
        await bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(((PlayerEntity)server.Player("Recem")).QuestOf(Newcomer.Id).State.Name == "talk_guard"), "the quest is accepted", ct);

        await bot.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
        var running = await bot.WaitForAsync<Pallasite.API.Packets.Quest.QuestPage>(p => p.State == 1, Timeout, ct);
        running.Pages.Should().Be(2, "the Guard's two pages, with the next step on the panel");
        await bot.ReadQuestAsync(Timeout, ct);
    }

    /// <summary>Every state the class saved (a name and the flag <c>dogs</c>) is read by the file and played on from</summary>
    [Theory]
    [InlineData("talk_guard", 0, "Procura-os")]
    [InlineData("hunting", 0, "Cães Selvagens que faltam: 10")]
    [InlineData("hunting", 5, "Cães Selvagens que faltam: 5")]
    [InlineData("hunting", 10, "10 a menos")]
    [InlineData("done", 10, null)]
    public async Task ASavedRun_PlaysOnFromItsFlagsAsync(string name, int dogs, string? expected)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, _, guard) = await EnterAsync(server, ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Recem");
        await server.OnTheTickAsync(() => player.QuestOf(Newcomer.Id).State.TryTransition("", name, ("dogs", dogs)));

        if (expected is null)
        {
            await bot.SendAsync(new ClickNpc { Vid = guard.Vid }, ct);
            await Task.Delay(300, ct);
            bot.TryTake<Pallasite.API.Packets.Quest.QuestScript>(null, out var extra).Should().BeFalse("a quest that is done says nothing");
            return;
        }

        var gold = player.Player.Gold;
        (await TalkAsync(bot, guard, ct)).Text.Should().Contain(expected);
        await bot.ContinueQuestAsync(ct);
        var after = player.QuestOf(Newcomer.Id).State;
        switch (name)
        {
            case "talk_guard":
                await bot.ReadQuestAsync(Timeout, ct);
                await bot.ContinueQuestAsync(ct);
                await TestServer.WaitUntilAsync(() => Task.FromResult(after.Name == "hunting"), "the potions are given and the hunt begins", ct);
                await server.OnTheTickAsync(() => player.Inventory.Items.Where(i => i.ItemId == TestServer.NewcomerPotion).Sum(i => i.Count).Should().Be(5));
                break;
            case "hunting" when dogs < Newcomer.Dogs:
                after.Name.Should().Be("hunting");
                await server.OnTheTickAsync(() => after.GetFlag("dogs").Should().Be(dogs, "what he had stays"));
                break;
            default:
                await TestServer.WaitUntilAsync(() => Task.FromResult(after.Name == "done"), "the saved hunt is paid", ct);
                player.Player.Gold.Should().Be(gold + 1_000);
                break;
        }
    }
}

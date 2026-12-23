using AwesomeAssertions;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Game.Extensions;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The line of a quest in the client's quest page (GC 81): created at the step, counted down, deleted at the end, sent again at login</summary>
public sealed class QuestPageTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

#pragma warning disable CA1849, VSTHRD103 // a test seed read, before the server starts
    private static TestServer NewServer(Action<GameOptions>? more = null)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "content", "quests", "sino_01.json"))) dir = dir.Parent;
        var file = Path.Combine(dir?.FullName ?? throw new FileNotFoundException("content/quests/sino_01.json"), "content", "quests", "sino_01.json");
        return new TestServer
        {
            QuestTexts = new Dictionary<string, string> { ["shipped/sino_01.json"] = File.ReadAllText(file) },
            GameSettings = o =>
            {
                o.Quests.RefuseBadTexts = true;
                more?.Invoke(o);
            },
            Npcs = [NewcomerQuest.Captain, NewcomerQuest.Guard],
        };
    }
#pragma warning restore CA1849, VSTHRD103

    [Fact]
    public async Task TheLine_IsCreated_CountsWhatIsLeft_AndIsDeletedAtTheEndAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("pagina", "Pagina", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Pagina");
        var quest = player.Quests.Values.OfType<NewcomerQuest>().Single();

        await server.OnTheTickAsync(() => quest.State.SetName("hunting"));
        var begin = await bot.WaitForAsync<QuestInfo>(q => q.Begin == true, Timeout, ct);
        begin.Title.Should().Be("Recém-Chegado");
        begin.CounterName.Should().Be("Cães Selvagens");
        begin.CounterValue.Should().Be(10, "what is left");

        await server.OnTheTickAsync(() => quest.State.AddFlag("dogs", 3));
        var update = await bot.WaitForAsync<QuestInfo>(q => q.Begin is null && q.CounterValue == 7, Timeout, ct);
        update.Index.Should().Be(begin.Index);
        update.Title.Should().BeNull("an update only carries the counter");

        await server.OnTheTickAsync(() => quest.State.SetName("done"));
        (await bot.WaitForAsync<QuestInfo>(q => q.Begin == false, Timeout, ct)).Index.Should().Be(begin.Index);
    }

    [Fact]
    public async Task TheArrow_IsOnTheNpcOfTheStep_AndMovesWithItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("seta", "Seta", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Seta");
        var quest = player.Quests.Values.OfType<NewcomerQuest>().Single();

        var guard = server.SpawnGuard(TestServer.WildDog, player.PositionX - 100, player.PositionY, NewcomerQuest.Guard);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == guard.Vid, Timeout, ct);

        await server.OnTheTickAsync(() => quest.State.SetName("talk_guard"));
        var create = await bot.WaitForAsync<TargetCreate>(t => t.Type == TargetCreate.Character, Timeout, ct);
        create.Vid.Should().Be(guard.Vid, "he is in view: the arrow stands over the person himself, not over a point inside his body");
        var at = await bot.WaitForAsync<TargetUpdate>(t => t.Id == create.Id, Timeout, ct);
        (at.X, at.Y).Should().Be((guard.PositionX, guard.PositionY), "the marks of the maps keep his point");

        await server.OnTheTickAsync(() => quest.State.SetName("hunting"));
        (await bot.WaitForAsync<TargetDelete>(t => t.Id == create.Id, Timeout, ct)).Id.Should().Be(create.Id, "the field has no arrow here");

        await server.OnTheTickAsync(() => quest.State.AddFlag("dogs", 10));
        await bot.WaitForAsync<TargetUpdate>(t => t.Id == create.Id, Timeout, ct); // all ten: back to the Guard

        await server.OnTheTickAsync(() => quest.State.SetName("done"));
        await bot.WaitForAsync<TargetDelete>(t => t.Id == create.Id, Timeout, ct);
    }

    [Fact]
    public async Task AtLogin_TheLineOfARunningQuestIsSentAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (first, _) = await server.EnterGameAsync("volta", "Volta", ct);
        var player = (PlayerEntity)server.Player("Volta");
        await server.OnTheTickAsync(() =>
        {
            var quest = player.Quests.Values.OfType<NewcomerQuest>().Single();
            quest.State.SetName("hunting");
            quest.State.AddFlag("dogs", 4);
        });
        await first.WaitForAsync<QuestInfo>(q => q.CounterValue == 6, Timeout, ct);
        await first.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Volta") is null), "the player left", ct);

        var (second, _) = await server.EnterGameAsync("volta", "Volta", ct);
        await using var _ = second;
        var line = await second.WaitForAsync<QuestInfo>(q => q.Begin == true, Timeout, ct);
        line.CounterValue.Should().Be(6);
    }

    [Fact]
    public async Task AClickOnTheLine_SaysWhatToDoNow_TheInfoRequestGetsTheTitleAgain_AndAnotherIndexDoesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("clique", "Clique", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Clique");
        var quest = player.Quests.Values.OfType<NewcomerQuest>().Single();
        await server.OnTheTickAsync(() => quest.State.SetName("hunting"));
        var begin = await bot.WaitForAsync<QuestInfo>(q => q.Begin == true, Timeout, ct);

        await bot.SendAsync(new ScriptButton { Index = 0x80000000u | begin.Index }, ct);
        var again = await bot.WaitForAsync<QuestInfo>(q => q.Begin is null && q.Title != null, Timeout, ct);
        (again.Index, again.Title, again.CounterValue).Should().Be((begin.Index, "Recém-Chegado", 10));

        await bot.SendAsync(new ScriptButton { Index = 99 }, ct); // not a quest of his: nothing, and the connection stays
        await bot.SendAsync(new ScriptButton { Index = begin.Index }, ct);
        (await bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Cães Selvagens");
        await bot.ContinueQuestAsync(ct);
    }

    [Fact]
    public async Task TheClickAndTheInfo_HaveAPace_AndAClickInADialogIsIgnoredAsAnyOtherWindowAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer(o => (o.Quests.LetterClicksPerMinute, o.Quests.LetterInfosPerMinute) = (2, 1));
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("ritmo", "Ritmo", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Ritmo");
        var quest = player.Quests.Values.OfType<NewcomerQuest>().Single();
        await server.OnTheTickAsync(() => quest.State.SetName("hunting"));
        var begin = await bot.WaitForAsync<QuestInfo>(q => q.Begin == true, Timeout, ct);

        await bot.SendAsync(new ScriptButton { Index = 0x80000000u | begin.Index }, ct);
        await bot.WaitForAsync<QuestInfo>(q => q.Begin is null && q.Title != null, Timeout, ct);
        await bot.SendAsync(new ScriptButton { Index = 0x80000000u | begin.Index }, ct); // over the pace of the info
        await bot.SendAsync(new ScriptButton { Index = begin.Index }, ct);
        await bot.ReadQuestAsync(Timeout, ct); // the page is open: the dialog of a quest
        await bot.SendAsync(new ScriptButton { Index = begin.Index }, ct); // second click: the window is open, so it is not a new page
        await Task.Delay(300, ct);
        bot.TryTake<QuestInfo>(q => q.Begin is null && q.Title != null, out var extra).Should().BeFalse("the second info request was over the pace");
        await bot.ContinueQuestAsync(ct);
    }

    private static string TextsOf(string quest)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "content", "quests", quest + ".json"))) dir = dir.Parent;
#pragma warning disable CA1849, VSTHRD103 // a test seed read, before the server starts
        return File.ReadAllText(Path.Combine(dir?.FullName ?? throw new FileNotFoundException(quest), "content", "quests", quest + ".json"));
#pragma warning restore CA1849, VSTHRD103
    }

    private static string KindOf(string quest) => quest switch
    {
        "sino_02" => nameof(WellEquippedQuest),
        "sino_03" => nameof(TwoPathsQuest),
        _ => nameof(FallenStoneQuest),
    };

    [Fact]
    public async Task TheArrow_IsOnAPlaceWhileTheGuardIsOutOfView_AndOverHimWhenTheBotWalksIntoViewAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("vista", "Vista", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Vista");
        var quest = player.Quests.Values.OfType<NewcomerQuest>().Single();
        var guard = server.SpawnGuard(TestServer.WildDog, player.PositionX + 9800, player.PositionY, NewcomerQuest.Guard); // a little inside the view, not inside the arrow's own limit
        await TestServer.WaitUntilAsync(() => Task.FromResult(guard.Map is not null), "the guard is on the map", ct);

        await server.OnTheTickAsync(() => quest.State.SetName("talk_guard"));
        var place = await bot.WaitForAsync<TargetCreate>(t => t.Type == TargetCreate.Place, Timeout, ct);
        place.Vid.Should().Be(0);
        (await bot.WaitForAsync<TargetUpdate>(t => t.Id == place.Id, Timeout, ct)).X.Should().Be(guard.PositionX);

        (await bot.WalkAsync(steps: 6, cancellationToken: ct)).Should().BeTrue();
        await bot.WaitForAsync<TargetDelete>(t => t.Id == place.Id, Timeout, ct);
        (await bot.WaitForAsync<TargetCreate>(t => t.Type == TargetCreate.Character && t.Id == place.Id, Timeout, ct)).Vid.Should().Be(guard.Vid, "in view: over the person");
    }

    [Fact]
    public async Task AtLogin_TheArrowOfARunningQuestIsSentOnceThePlayerIsOnTheMapAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (first, _) = await server.EnterGameAsync("seta2", "Seta2", ct);
        var player = (PlayerEntity)server.Player("Seta2");
        var guard = server.SpawnGuard(TestServer.WildDog, player.PositionX - 100, player.PositionY, NewcomerQuest.Guard);
        await first.WaitForAsync<SpawnCharacter>(s => s.Vid == guard.Vid, Timeout, ct);
        await server.OnTheTickAsync(() => player.Quests.Values.OfType<NewcomerQuest>().Single().State.SetName("talk_guard"));
        await first.WaitForAsync<TargetCreate>(t => t.Type == TargetCreate.Character, Timeout, ct);
        await first.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Seta2") is null), "the player left", ct);

        var (second, _) = await server.EnterGameAsync("seta2", "Seta2", ct);
        await using var __ = second;
        (await second.WaitForAsync<TargetCreate>(t => t.Type == TargetCreate.Character, Timeout, ct)).Vid.Should().Be(guard.Vid, "a login with a running quest brings its arrow, with no other change");
    }

    [Theory]
    [InlineData("sino_02", "buy", 9003u)]
    [InlineData("sino_02", "report", 9002u)]
    [InlineData("sino_03", "hunt", 9006u)]
    [InlineData("sino_05", "fell", 20355u)]
    public async Task TheQuestsThatAreClasses_NameThePersonOfTheirStepAsync(string quest, string step, uint npc)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            QuestTexts = Enumerable.Range(1, 7).Select(n => $"sino_0{n}").ToDictionary(n => $"shipped/{n}.json", n => n == quest || n == "sino_01" ? TextsOf(n) : "{}"),
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            Npcs = [NewcomerQuest.Captain, NewcomerQuest.Guard, WellEquippedQuest.Store, WellEquippedQuest.ArmorSeller, TwoPathsQuest.OldWoman],
            Copies = [TwoPathsQuest.Wolf, 172],
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("seta3" + quest[^1], "Seta3" + quest[^1], ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Seta3" + quest[^1]);
        var person = server.SpawnGuard(TestServer.WildDog, player.PositionX - 100, player.PositionY, npc);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == person.Vid, Timeout, ct);

        await server.OnTheTickAsync(() =>
        {
            var q = player.Quests.Values.OfType<Pallasite.Game.Quest.Quest>().Single(x => x.GetType().Name == KindOf(quest));
            if (quest == "sino_03") q.State.SetFlag("wolves", 99);
            q.State.SetName(step);
        });

        (await bot.WaitForAsync<TargetCreate>(t => t.Type == TargetCreate.Character, Timeout, ct)).Vid.Should().Be(person.Vid);
    }

    [Fact]
    public async Task AfterAWarp_TheArrowIsSentAgainOnceThePlayerIsOnTheNewMapAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("seta4", "Seta4", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Seta4");
        var guard = server.SpawnGuard(TestServer.WildDog, player.PositionX - 100, player.PositionY, NewcomerQuest.Guard);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == guard.Vid, Timeout, ct);
        var quest = player.Quests.Values.OfType<NewcomerQuest>().Single();
        await server.OnTheTickAsync(() => quest.State.SetName("talk_guard"));
        var first = await bot.WaitForAsync<TargetCreate>(t => t.Type == TargetCreate.Character, Timeout, ct);

        // a warp or a login: the client forgot every target, the server forgets what it sent (the same call), and the tick sends the arrow again
        await server.OnTheTickAsync(quest.ForgetArrows);
        (await bot.WaitForAsync<TargetCreate>(t => t.Id == first.Id && t.Type == TargetCreate.Character, Timeout, ct)).Vid.Should().Be(guard.Vid);
    }

    [Fact]
    public async Task TheHorseTest_HasALineInTheQuestPage_ThatNamesTheMonsterAndCountsTheKillsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            QuestTexts = new Dictionary<string, string> { ["shipped/horse.json"] = TextsOf("horse") },
            GameSettings = o => { o.Quests.RefuseBadTexts = true; o.Horse.FirstTestMonster = TestServer.WildDog; },
        };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("cavalo", "Cavalo", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Cavalo");
        var quest = player.QuestOf("horse");
        await bot.SendAsync(new QuestStepsAsk(), ct);
        await server.OnTheTickAsync(() =>
        {
            quest.State.SetName("testing");
            quest.State.SetFlag("kills", 2);
        });

        var begin = await bot.WaitForAsync<QuestInfo>(q => q.Begin == true, Timeout, ct);
        begin.Title.Should().Be("O Teste do Cavalo");
        var steps = await bot.WaitForAsync<QuestSteps>(s => s.Steps.Length == 1, Timeout, ct);
        steps.Steps[0].Kind.Should().Be(QuestSteps.Monster);
        steps.Steps[0].Done.Should().Be(2);
        steps.Steps[0].Text.Should().StartWith("Abater ").And.NotContain("{").And.NotContain("?");
    }
}

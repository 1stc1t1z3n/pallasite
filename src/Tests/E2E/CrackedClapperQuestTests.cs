using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// QC-04, M4 "The Cracked Clapper" (sino_04) played by a bot with the real script: the claws drop from the Alpha and Blue Wolves and their
/// second kinds, the handover takes only what is missing from the server's own stack, and the reward is the weapon of the class and path.
/// </summary>
public sealed class CrackedClapperQuestTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static TestServer NewServer(Func<string, Task>? beforeItemRepository = null, uint clawAntiFlags = 0)
    {
        return new TestServer
        {
            ClawAntiFlags = clawAntiFlags, // as in the realm's table: none; the server binds what a quest drops
            ExtraExperience = "6000\n8000\n",
            QuestTexts = new Dictionary<string, string>
            {
                ["shipped/sino_04.quest"] = Newcomer.Shipped("sino_04.quest"),
                ["shipped/sino_03.json"] = TwoPaths.StubTexts, // M3 must be on to be done
                ["shipped/sino_03.quest.json"] = TwoPaths.StubFile,
                ["shipped/sino_02.json"] = WellEquipped.StubTexts,
                ["shipped/sino_02.quest.json"] = WellEquipped.StubFile,
            },
            GameSettings = o => o.Quests.RefuseBadTexts = true,
            ReplaceServices = services =>
            {
                if (beforeItemRepository is not null) CloseSaveTests.Decorate<Pallasite.API.IItemRepository>(services, beforeItemRepository);
            },
            Npcs = [CrackedClapper.Smith, TwoPaths.OldWoman, WellEquipped.Store, WellEquipped.ArmorSeller],
            Copies = [CrackedClapper.AlphaWolf, CrackedClapper.BlueWolf, 173, 174],
        };
    }

    private sealed record Scene(HeadlessClient Bot, PlayerEntity Player, MonsterEntity Smith, Pallasite.Game.Quest.Quest Quest);

    private static async Task<Scene> EnterAsync(TestServer server, CancellationToken ct, Pallasite.API.Game.Types.Skills.ESkillGroup path = Pallasite.API.Game.Types.Skills.ESkillGroup.BRANCH_A,
        EPlayerClassGendered job = EPlayerClassGendered.SURA_MALE)
    {
        var (bot, _) = await server.EnterGameAsync("badalo", "Badalo", ct, job);
        var player = (PlayerEntity)server.Player("Badalo");
        var smith = server.SpawnGuard(TestServer.WildDog, player.PositionX + 100, player.PositionY, CrackedClapper.Smith);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == smith.Vid, Timeout, ct);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, CrackedClapper.MinimumLevel);
            player.Player.SkillGroup = path;
            player.QuestOf(TwoPaths.Id).State.SetName("done");
        });
        player.Player.Level.Should().Be(CrackedClapper.MinimumLevel);
        return new Scene(bot, player, smith, player.QuestOf(CrackedClapper.Id));
    }

    private static async Task<Pallasite.HeadlessClient.QuestPage> TalkAsync(Scene s, string expected, CancellationToken ct)
    {
        await s.Bot.SendAsync(new ClickNpc { Vid = s.Smith.Vid }, ct);
        var seen = new List<string>();
        while (true)
        {
            QuestPage page;
            try { page = await s.Bot.ReadQuestAsync(Timeout, ct); }
            catch (TimeoutException) { throw new TimeoutException("pages seen: " + string.Join(" || ", seen)); }
            if (page.Text.Contains(expected, StringComparison.Ordinal)) return page;
            seen.Add(page.Text + " / " + string.Join(",", page.Choices));
        }
    }

    /// <summary>The Blacksmith asks for the claws, whether they were dragged or he was talked to: the answer is yes</summary>
    private static async Task SayYesAsync(Scene s, CancellationToken ct)
    {
        QuestPage page;
        do page = await s.Bot.ReadQuestAsync(Timeout, ct); // the empty page of the accepted offer may come first
        while (page.Text.Length == 0);
        page.Text.Should().Contain("Queres entregar-mo?");
        await s.Bot.AnswerQuestAsync(0, ct);
    }

    /// <summary>The bot drags a stack of <paramref name="have"/> claws onto the Blacksmith, asking for <paramref name="give"/> of them, and says yes</summary>
    private static async Task HandOverAsync(TestServer server, Scene s, int have, byte give, CancellationToken ct)
    {
        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = (byte)have);
        var set = await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.QuestClaw && i.Count == have, Timeout, ct);
        await s.Bot.SendAsync(new ItemGive { TargetVid = s.Smith.Vid, Window = set.Window, Position = (ushort)set.Position, Count = give }, ct);
        await SayYesAsync(s, ct);
    }

    private static int Claws(PlayerEntity p) => p.Inventory.Items.Where(i => i.ItemId == TestServer.QuestClaw).Sum(i => (int)i.Count);

    [Fact]
    public async Task TheClawsDropFromBothKinds_AreHandedOverInTwoGoes_AndThePlayerGetsTheWeaponAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var bot = s.Bot;

        (await TalkAsync(s, "badalo", ct)).HasNext.Should().BeTrue();
        await s.Bot.ContinueQuestAsync(ct);
        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("todas de uma vez");
        await s.Bot.AnswerQuestAsync(0, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "gather"), "the quest is accepted", ct);

        // the second kind drops too: at 20 % it shows up inside sixty kills (miss chance 1 in 600,000)
        var dropped = false;
        for (var n = 0; n < 60 && !dropped; n++)
        {
            var wolf = server.SpawnMonster(173, s.Player.PositionX, s.Player.PositionY + 80);
            await s.Bot.WaitForAsync<SpawnCharacter>(c => c.Vid == wolf.Vid, Timeout, ct);
            await server.OnTheTickAsync(() => wolf.Damage(s.Player, EDamageType.NORMAL, int.MaxValue));
            await Task.Delay(100, ct);
            dropped = s.Bot.TryTake<GroundItemAdd>(g => g.ItemId == TestServer.QuestClaw, out _);
        }

        dropped.Should().BeTrue("the claw falls from the second kind of the Alpha Wolf");

        // three, then a stack of four of which one is left over
        await HandOverAsync(server, s, 3, 3, ct);
        Pallasite.HeadlessClient.QuestPage left;
        do left = await s.Bot.ReadQuestAsync(Timeout, ct); // the empty page of the accepted offer may come first
        while (left.Text.Length == 0);
        left.Text.Should().Contain("Traz-me mais 2");
        await s.Bot.ContinueQuestAsync(ct);
        await server.OnTheTickAsync(() => s.Quest.State.GetFlag("claws").Should().Be(3));

        await HandOverAsync(server, s, 4, 4, ct);
        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Chegam");
        await s.Bot.ContinueQuestAsync(ct);
        s.Quest.State.Name.Should().Be("done");
        (await server.ReadAsync(() => Claws(s.Player))).Should().Be(2, "of the four given, two were needed and the stack keeps what was not");
        await server.OnTheTickAsync(() => s.Player.Inventory.Items.Should().Contain(i => i.ItemId == CrackedClapper.LongSword));
    }

    [Fact]
    public async Task TheCounterOfTheLetter_FollowsTheBag_AndIsRightAfterAPartialHandOverAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var bot = s.Bot;

        (await TalkAsync(s, "badalo", ct)).HasNext.Should().BeTrue();
        await s.Bot.ContinueQuestAsync(ct);
        await s.Bot.ReadQuestAsync(Timeout, ct);
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.Bot.WaitForAsync<Pallasite.API.Packets.Quest.QuestInfo>(q => q.CounterValue == 5, Timeout, ct);

        // two claws are picked up and not handed over: nothing tells the quest, the once-a-second look does. A dungeon key of the same number is no claw
        var key = new Pallasite.API.Core.Models.ItemInstance { ItemId = TestServer.QuestClaw, Count = 1, IsKey = true };
        await server.OnTheTickAsync(() => s.Player.Bag.TryPlaceFirstFree(key));
        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 2);
        await s.Bot.WaitForAsync<Pallasite.API.Packets.Quest.QuestInfo>(q => q.CounterValue == 3, Timeout, ct);
        await server.OnTheTickAsync(() => s.Player.Bag.RemoveItem(key));

        // handed over: the claws leave the bag and are counted by the quest instead, so the line says 3 and never 1 (counted twice) or 5
        var set = await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.QuestClaw && i.Count == 2, Timeout, ct);
        await s.Bot.SendAsync(new ItemGive { TargetVid = s.Smith.Vid, Window = set.Window, Position = (ushort)set.Position, Count = 2 }, ct);
        await SayYesAsync(s, ct);
        await server.WaitOnTheTickAsync(() => s.Quest.State.GetFlag("claws") == 2 && Claws(s.Player) == 0, "the claws are handed over", ct);
        await Task.Delay(1500, ct); // the look of a second runs on top
        await s.Bot.SyncAsync(ct);
        var counters = new List<int?>();
        while (s.Bot.TryTake<Pallasite.API.Packets.Quest.QuestInfo>(null, out var info)) counters.Add(info.CounterValue);
        counters.Should().NotContain(c => c != null && c != 3, "the counter of the letter is 3 after 2 of 5 were handed over, and no other value was shown on the way");
    }

    /// <summary>He talks to the Smith with the claws in the bag: the Smith asks. A no takes nothing, a yes takes what is missing, from two stacks, and pays once</summary>
    [Fact]
    public async Task ATalkWithTheClawsInTheBag_AsksBeforeItTakesThemAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var bot = s.Bot;
        var key = new Pallasite.API.Core.Models.ItemInstance { ItemId = TestServer.QuestClaw, Count = 1, IsKey = true };
        await server.OnTheTickAsync(() =>
        {
            s.Quest.State.SetName("gather");
            s.Player.Bag.TryPlaceFirstFree(key);
        });
        (await TalkAsync(s, "Traz-me mais 5", ct)).Choices.Should().BeEmpty("a key of a dungeon is no claw: there is nothing to ask");
        await s.Bot.ContinueQuestAsync(ct);
        await server.OnTheTickAsync(() => s.Player.Bag.RemoveItem(key));
        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 3);
        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 4);

        var asked = await TalkAsync(s, "Queres entregar-mo?", ct);
        asked.Text.Should().Contain(": 5", "he reads how many go");
        asked.Choices.Should().HaveCount(2);
        await s.Bot.AnswerQuestAsync(1, ct); // the last one: what Esc answers
        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Traz-me mais 5");
        await s.Bot.ContinueQuestAsync(ct);
        (await server.ReadAsync(() => (Claws(s.Player), s.Quest.State.GetFlag("claws")))).Should().Be((7, 0), "a no takes nothing");

        await TalkAsync(s, "Queres entregar-mo?", ct);
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.Bot.AnswerQuestAsync(0, ct);
        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Chegam");
        await s.Bot.ContinueQuestAsync(ct);
        s.Quest.State.Name.Should().Be("done");
        (await server.ReadAsync(() => (Claws(s.Player), s.Quest.State.GetFlag("claws")))).Should().Be((2, 5));
        await server.OnTheTickAsync(() => s.Player.Inventory.Items.Count(i => i.ItemId == CrackedClapper.LongSword).Should().Be(1, "paid once"));
    }

    /// <summary>The question stays open and he walks away, the claws leave the bag, or another window holds them: his yes takes nothing</summary>
    [Theory]
    [InlineData("walks")]
    [InlineData("gone")]
    [InlineData("held")]
    public async Task AYesThatComesTooLate_TakesNothingAsync(string what)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var bot = s.Bot;
        await server.OnTheTickAsync(() => s.Quest.State.SetName("gather"));
        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 5);
        await TalkAsync(s, "Queres entregar-mo?", ct);

        var claws = await server.ReadAsync(() => s.Player.Inventory.Items.Single(i => i.ItemId == TestServer.QuestClaw));
        if (what == "walks") await server.OnTheTickAsync(() => s.Player.Move(s.Player.PositionX + 5_000, s.Player.PositionY));
        else if (what == "held") await server.OnTheTickAsync(() => s.Player.Bag.Mark(claws));
        else await server.OnTheTickAsync(async () => await s.Player.TakeItemAsync(claws, 5));
        await s.Bot.AnswerQuestAsync(0, ct);
        await s.Bot.ReadQuestAsync(Timeout, ct);

        s.Quest.State.Name.Should().Be("gather");
        await server.OnTheTickAsync(() => s.Quest.State.GetFlag("claws").Should().Be(0));
        (await server.ReadAsync(() => Claws(s.Player))).Should().Be(what == "gone" ? 0 : 5);
    }

    [Fact]
    public async Task AStackDraggedWithACountOfOne_GivesWhatTheStepLacks_InOneGoAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var bot = s.Bot;
        await server.OnTheTickAsync(() => s.Quest.State.SetName("gather"));

        await HandOverAsync(server, s, 8, 1, ct);
        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Chegam");
        await s.Bot.ContinueQuestAsync(ct);
        s.Quest.State.Name.Should().Be("done");
        await server.OnTheTickAsync(() => s.Quest.State.GetFlag("claws").Should().Be(5));
        (await server.ReadAsync(() => Claws(s.Player))).Should().Be(3, "of the eight, five were lacking and the stack keeps the rest");
    }

    [Fact]
    public async Task TwoHandOversOfTheSameStackAtOnce_TakeNoMoreThanTheStepAsksAndTheCounterMatchesTheBagAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var bot = s.Bot;
        await server.OnTheTickAsync(() => s.Quest.State.SetName("gather"));

        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 8);
        var set = await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.QuestClaw && i.Count == 8, Timeout, ct);
        var give = new ItemGive { TargetVid = s.Smith.Vid, Window = set.Window, Position = (ushort)set.Position, Count = 8 };
        await s.Bot.SendAsync(give, ct);
        await s.Bot.SendAsync(give, ct); // the question of the first is open: it is not heard
        await SayYesAsync(s, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "done"), "the step is finished", ct);
        await Task.Delay(300, ct);

        await server.OnTheTickAsync(() => s.Quest.State.GetFlag("claws").Should().Be(5));
        (await server.ReadAsync(() => Claws(s.Player))).Should().Be(3, "what was credited is exactly what left the bag");
    }

    [Theory]
    [InlineData(Pallasite.API.Game.Types.Skills.ESkillGroup.BRANCH_A, CrackedClapper.Dagger, false)]
    [InlineData(Pallasite.API.Game.Types.Skills.ESkillGroup.BRANCH_B, CrackedClapper.LongBow, true)]
    [InlineData((Pallasite.API.Game.Types.Skills.ESkillGroup)3, CrackedClapper.Dagger, false)] // no path that the game knows (a row edited by hand): paid like who has none
    public async Task TheNinja_GetsTheDaggerOnTheBladePath_AndTheBowWithTwoHundredArrowsOnTheBowPathAsync(
        Pallasite.API.Game.Types.Skills.ESkillGroup path, uint weapon, bool arrows)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct, path, EPlayerClassGendered.NINJA_MALE);
        await using var bot = s.Bot;
        await server.OnTheTickAsync(() => s.Quest.State.SetName("gather"));

        await HandOverAsync(server, s, 5, 5, ct);
        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Chegam");
        await s.Bot.ContinueQuestAsync(ct);

        await server.OnTheTickAsync(() => s.Player.Inventory.Items.Should().Contain(i => i.ItemId == weapon));
        await server.OnTheTickAsync(() => s.Player.Inventory.Items.Where(i => i.ItemId == CrackedClapper.Arrows).Sum(i => (int)i.Count).Should().Be(arrows ? 200 : 0));
    }

    [Fact]
    public async Task TwoHandoversAtTheSameInstant_TakeNoMoreThanTheFiveAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var bot = s.Bot;
        await server.OnTheTickAsync(() => s.Quest.State.SetName("gather"));

        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 5);
        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 5);
        var sets = new List<SetItem>();
        while (sets.Count < 2) sets.Add(await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.QuestClaw && !sets.Any(x => x.Position == i.Position), Timeout, ct));
        foreach (var set in sets) await s.Bot.SendAsync(new ItemGive { TargetVid = s.Smith.Vid, Window = set.Window, Position = (ushort)set.Position, Count = 5 }, ct);
        await SayYesAsync(s, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Quest.State.Name == "done"), "the reward", ct);

        (await server.ReadAsync(() => Claws(s.Player))).Should().Be(5, "ten were given to hold, five were taken and five stay");
        await server.OnTheTickAsync(() => s.Quest.State.GetFlag("claws").Should().Be(5));
    }

    /// <summary>Every state the class saved (a name and its flags) is read by the file and played on from</summary>
    [Theory]
    [InlineData(0, "Traz-me mais 5", "gather")]
    [InlineData(2, "Traz-me mais 3", "gather")]
    [InlineData(5, "Chegam", "done")]
    public async Task ASavedGather_PlaysOnFromItsClawsAsync(int claws, string expected, string after)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var bot = s.Bot;
        await server.OnTheTickAsync(() =>
        {
            s.Quest.State.SetName("gather");
            s.Quest.State.SetFlag("claws", claws);
        });

        await TalkAsync(s, expected, ct);
        await s.Bot.ContinueQuestAsync(ct);
        s.Quest.State.Name.Should().Be(after);
        await server.OnTheTickAsync(() => s.Quest.State.GetFlag("claws").Should().Be(claws, "what he had stays"));
    }

    /// <summary>
    /// The rows that the JSON file saved for this quest (the step "gather" and "claws" = 3, and nothing else), read from the database at a login, with one claw in the
    /// bag: the script plays on from them and pays once
    /// </summary>
    [Fact]
    public async Task ThePlayerOfTheOldFile_FinishesWithTheScript_AndIsPaidOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var before = await EnterAsync(server, ct);
        await server.GiveItemAsync(before.Player, TestServer.QuestClaw, i => i.Count = 1);
        await server.OnTheTickAsync(() =>
        {
            before.Quest.State.SetName("gather");
            before.Quest.State.SetFlag("claws", 3);
        });
        await before.Bot.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Badalo") is null), "the logout", ct);

        var s = await EnterAsync(server, ct);
        await using var bot = s.Bot;
        s.Quest.Should().NotBeSameAs(before.Quest);
        await server.OnTheTickAsync(() => s.Quest.State.ToData().Flags.ToArray().Should().BeEquivalentTo([KeyValuePair.Create("claws", 3)]));
        (s.Quest.State.Name, (await server.ReadAsync(() => Claws(s.Player)))).Should().Be(("gather", 1));
        var gold = s.Player.Player.Gold;
        var set = await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.QuestClaw, Timeout, ct);
        await s.Bot.SendAsync(new ItemGive { TargetVid = s.Smith.Vid, Window = set.Window, Position = (ushort)set.Position, Count = 1 }, ct);
        await SayYesAsync(s, ct);
        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Traz-me mais 1");
        await s.Bot.ContinueQuestAsync(ct);
        await HandOverAsync(server, s, 1, 1, ct);
        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Chegam");
        await s.Bot.ContinueQuestAsync(ct);
        await s.Bot.SendAsync(new ClickNpc { Vid = s.Smith.Vid }, ct); // nothing more to be had
        await s.Bot.SyncAsync(ct);

        s.Quest.State.Name.Should().Be("done");
        (await server.ReadAsync(() => Claws(s.Player))).Should().Be(0);
        s.Player.Player.Gold.Should().Be(gold + 5000, "paid once");
        await server.OnTheTickAsync(() => s.Player.Inventory.Items.Count(i => i.ItemId == CrackedClapper.LongSword).Should().Be(1, "paid once"));
    }

    /// <summary>While the Smith asks for the claws he drags something onto somebody else: the talk is still with the Smith</summary>
    [Fact]
    public async Task ASecondDragOntoAnother_WhileTheFirstIsTaken_DoesNotMoveTheTalkAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var bot = s.Bot;
        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 1);
        var claw = await server.ReadAsync(() => s.Player.Inventory.Items.Single(i => i.ItemId == TestServer.QuestClaw));
        var events = server.Services.GetRequiredService<GameEventManager>();

        await server.OnTheTickAsync(() =>
        {
            s.Quest.State.SetName("gather");
            s.Player.GivingTo = s.Smith.Vid;
            GameEventManager.RunWithoutWaiting(events.OnNpcGiveAsync(CrackedClapper.Smith, s.Player, claw, 1), Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
            s.Player.GivingTo = s.Smith.Vid + 1; // the first still waits for his answer
        });
        await SayYesAsync(s, ct);

        (await s.Bot.ReadQuestAsync(Timeout, ct)).Text.Should().Contain("Traz-me mais 4");
        ((Pallasite.Game.Quest.Scripts.ScriptQuest)s.Quest).TalkingTo.Should().Be(s.Smith.Vid);
    }

    [Fact]
    public async Task OnlyTheItemTheStepStillWants_IsTakenByTheQuest_AnyOtherGoesOnToTheSmithsRefiningAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var bot = s.Bot;
        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 1);
        var claw = await server.ReadAsync(() => s.Player.Inventory.Items.Single(i => i.ItemId == TestServer.QuestClaw));
        var other = new Pallasite.API.Core.Models.ItemInstance { ItemId = CrackedClapper.Arrows, Count = 1 };

        await server.OnTheTickAsync(() => s.Quest.State.SetName("gather"));
        GameEventManager.AQuestTakes(CrackedClapper.Smith, s.Player, claw, 1).Should().BeTrue("he still lacks claws");
        GameEventManager.AQuestTakes(CrackedClapper.Smith, s.Player, other, 1).Should().BeFalse("another item is not the quest's: the refining takes it");

        await server.OnTheTickAsync(() => s.Quest.State.SetFlag("claws", 5));
        GameEventManager.AQuestTakes(CrackedClapper.Smith, s.Player, claw, 1).Should().BeFalse("he has all five: the claw is not asked for any more");
    }

    [Fact]
    public async Task ASecondClickWhileTheRewardIsBeingPaid_SaysNothing_AndPaysOnceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var bot = s.Bot;
        await server.OnTheTickAsync(() => { s.Quest.State.SetName("gather"); s.Quest.State.SetFlag("claws", 5); });

        await s.Bot.SendAsync(new ClickNpc { Vid = s.Smith.Vid }, ct);
        await s.Bot.SendAsync(new ClickNpc { Vid = s.Smith.Vid }, ct);
        var seen = new List<string>();
        try
        {
            while (true)
            {
                seen.Add((await s.Bot.ReadQuestAsync(TimeSpan.FromSeconds(2), ct)).Text);
                await s.Bot.ContinueQuestAsync(ct);
            }
        }
        catch (TimeoutException)
        {
            // nothing more to read
        }

        s.Quest.State.Name.Should().Be("done");
        await server.OnTheTickAsync(() => s.Player.Inventory.Items.Count(i => i.ItemId == CrackedClapper.LongSword).Should().Be(1, "paid once"));
        seen.Should().NotContain(t => t.Contains("ocupado", StringComparison.Ordinal), "the second click says nothing");
    }

    [Fact]
    public async Task TheClawOfARealmTableWithoutFlags_IsBoundByTheServer_AndStaysOffTheGroundAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var s = await EnterAsync(server, ct);
        await using var bot = s.Bot;
        await server.GiveItemAsync(s.Player, TestServer.QuestClaw, i => i.Count = 1);
        var slot = await s.Bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.QuestClaw, Timeout, ct);

        await s.Bot.SendAsync(new ItemDrop { Window = slot.Window, Position = slot.Position, Count = 1 }, ct);

        await s.Bot.WaitForAsync<ChatOutcoming>(c => c.Message.StartsWith("Este item não pode ser largado", StringComparison.Ordinal), Timeout, ct);
        s.Bot.PacketLog.Select(e => e.Packet).OfType<GroundItemAdd>().Should().NotContain(g => g.ItemId == TestServer.QuestClaw);

        // destroying it is still allowed: a full bag never holds a player to it
        await s.Bot.SendAsync(new ItemDestroy { Window = slot.Window, Position = slot.Position }, ct);
        await server.WaitOnTheTickAsync(() => Claws(s.Player) == 0, "the claw is destroyed", ct);
    }
}

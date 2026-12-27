using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pallasite.API;
using Core.Persistence;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets;
using Pallasite.API.Game.World;
using Pallasite.Game.Content;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quest;
using Pallasite.Game.Quest.Files;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)

namespace Game.Tests;

/// <summary>QM-03: the reward of a quest step (state, items, yang) on the real player, all or nothing</summary>
public partial class ItemDropPersistenceTests
{
    private const string REWARD_ID = "reward_test";

    [Quest(REWARD_ID)]
    public sealed class RewardQuest(QuestState state, IPlayerEntity player) : Pallasite.Game.Quest.Quest(state, player)
    {
        public override void Init()
        {
        }

        public Task<QuestRewardResult> CompleteStepAsync(string from, string to, QuestReward? reward) =>
            CompleteAsync(from, to, reward);
    }

    /// <summary>A reward quest wired as the quest manager wires it: every change of its state is queued for the player</summary>
    private RewardQuest NewRewardQuest(string state = "open")
    {
        var quest = new RewardQuest(new QuestState(REWARD_ID), _player);
        quest.State.Changed += changed => _player.SaveQuestState(changed.ToData());
        quest.State.SetName(state);
        return quest;
    }

    [Quest("renamed_now", Aliases = ["renamed_before"])]
    public sealed class RenamedQuest(QuestState state, IPlayerEntity player) : Pallasite.Game.Quest.Quest(state, player)
    {
        public override void Init()
        {
        }
    }

    /// <summary>
    /// The first save of a quest with a new id takes the row of the old one away. The database refuses that save: the session ends, the old row stays whole, and the
    /// next session finds it, with the mark of what was paid, and moves it. Every save of the quest names the old ids, not only the first
    /// </summary>
    [Fact]
    public async Task ARenamedQuest_WhoseFirstSaveIsRefused_IsMovedByTheNextSessionAsync()
    {
        var quests = new QuestManager(_services, Microsoft.Extensions.Logging.Abstractions.NullLogger<QuestManager>.Instance);
        quests.RegisterQuest(typeof(RenamedQuest));
        var before = new QuestStateData("renamed_before", "mid", [new("paid_x", 1)]);
        Queue.SaveQuestState(PLAYER_ID, before, null);
        await Queue.FlushAsync();

        using var first = EntityOfSelection(await SelectAsync());
        _writeFailures.On("INSERT", "PlayerQuests");
        quests.InitializePlayer(first, await SavedQuestsAsync());
        await Queue.FlushAsync();
        _writeFailures.Stop();
        first.Quests.Values.OfType<RenamedQuest>().Single().State.SetName("late"); // the session is over: dropped
        (await SavedQuestsAsync()).Should().BeEquivalentTo([before], "the refused save changed nothing");

        using var second = EntityOfSelection(await SelectAsync());
        quests.InitializePlayer(second, await SavedQuestsAsync());
        var state = second.Quests.Values.OfType<RenamedQuest>().Single().State;
        state.GetFlag("paid_x").Should().Be(1);
        Queue.SaveQuestState(PLAYER_ID, before, null); // an older core saves the old id once more
        await Queue.FlushAsync();
        state.SetName("late");

        (await SavedQuestsAsync()).Should().BeEquivalentTo([new QuestStateData("renamed_now", "late", [new("paid_x", 1)])]);
    }

    private static QuestReward Reward(uint gold, int items = 1) => new(gold, 0,
        [.. Enumerable.Range(0, items).Select(_ => new QuestRewardItem(VNUM))]);

    private async Task<QuestStateData[]> SavedQuestsAsync()
    {
        await Queue.FlushAsync();
        using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IQuestStateRepository>().GetAsync(PLAYER_ID);
    }

    [Fact]
    public async Task Complete_GivesStateItemAndGold_AndTheDatabaseHasAllOfItAsync()
    {
        var quest = NewRewardQuest();
        quest.State.SetFlag("kills", 10);
        var gold = _player.GetPoint(EPoint.GOLD);

        var result = await quest.CompleteStepAsync("open", "done", Reward(1_000));

        result.Should().Be(QuestRewardResult.Granted);
        quest.State.Name.Should().Be("done");
        _player.GetPoint(EPoint.GOLD).Should().Be(gold + 1_000);
        _player.Inventory.Items.Should().ContainSingle();
        var saved = (await SavedQuestsAsync()).Should().ContainSingle().Subject;
        (saved.QuestId, saved.State).Should().Be((REWARD_ID, "done"));
        saved.Flags.Should().BeEquivalentTo([new KeyValuePair<string, int>("kills", 10)]);
        (await RowsAsync()).Should().ContainSingle();
        (await DbGoldAsync()).Should().Be(gold + 1_000);
    }

    [Fact]
    public async Task Complete_TheSameDialogAnsweredTwice_GivesTheRewardOnceAsync()
    {
        var quest = NewRewardQuest();
        var gold = _player.GetPoint(EPoint.GOLD);

        // both start before either ends: the first claims the state before its first await
        var first = quest.CompleteStepAsync("open", "done", Reward(500));
        var second = quest.CompleteStepAsync("open", "done", Reward(500));

        (await Task.WhenAll(first, second)).Should().BeEquivalentTo([QuestRewardResult.Granted, QuestRewardResult.WrongState]);
        (await quest.CompleteStepAsync("open", "done", Reward(500))).Should().Be(QuestRewardResult.WrongState);
        _player.GetPoint(EPoint.GOLD).Should().Be(gold + 500);
        (await DbGoldAsync()).Should().Be(gold + 500);
        (await RowsAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task Complete_ItemsDoNotFit_NothingIsGivenAndTheStepIsBackAsync()
    {
        var quest = NewRewardQuest();
        var dbGold = await DbGoldAsync();
        var gold = _player.GetPoint(EPoint.GOLD);

        var result = await quest.CompleteStepAsync("open", "done", Reward(500, items: 181)); // the bag has 180 slots

        result.Should().Be(QuestRewardResult.NoSpace);
        quest.State.Name.Should().Be("open");
        _player.Inventory.Items.Should().BeEmpty();
        _player.GetPoint(EPoint.GOLD).Should().Be(gold);
        (await RowsAsync()).Should().BeEmpty();
        (await DbGoldAsync()).Should().Be(dbGold);
        (await SavedQuestsAsync()).Should().ContainSingle().Which.State.Should().Be("open");
        Queue.DeadLettered.Should().Be(0);
        (await quest.CompleteStepAsync("open", "done", Reward(500))).Should().Be(QuestRewardResult.Granted, "it can be tried again");
    }

    [Fact]
    public async Task Complete_TooMuchGold_RefusesBeforeChangingAnythingAsync()
    {
        var quest = NewRewardQuest();
        _player.SetPoint(EPoint.GOLD, 1_999_999_950);

        (await quest.CompleteStepAsync("open", "done", Reward(100))).Should().Be(QuestRewardResult.TooMuchGold);

        quest.State.Name.Should().Be("open");
        _player.Inventory.Items.Should().BeEmpty();
        _player.GetPoint(EPoint.GOLD).Should().Be(1_999_999_950);
    }

    [Fact]
    public async Task Complete_FromAStateTheQuestIsNotIn_ChangesNothingAsync()
    {
        var quest = NewRewardQuest("other");
        var gold = _player.GetPoint(EPoint.GOLD);

        (await quest.CompleteStepAsync("open", "done", Reward(500))).Should().Be(QuestRewardResult.WrongState);

        _player.GetPoint(EPoint.GOLD).Should().Be(gold);
        _player.Inventory.Items.Should().BeEmpty();
    }

    /// <summary>An error inside the step: its items are out of the bag and the player can get another reward</summary>
    [Fact]
    public async Task Complete_AnErrorInsideTheStep_LeavesNoItemsAndNothingPendingAsync()
    {
        var quest = NewRewardQuest();
        var broken = true;
        quest.State.Changed += _ =>
        {
            if (broken) throw new InvalidOperationException("simulated error in the step");
        };

        var complete = () => quest.CompleteStepAsync("open", "done", Reward(500));

        await complete.Should().ThrowAsync<InvalidOperationException>();
        _player.Inventory.Items.Should().BeEmpty();
        _player.RewardPending.Should().BeFalse();
        broken = false;
        quest.State.SetName("open");
        (await quest.CompleteStepAsync("open", "done", Reward(500))).Should().Be(QuestRewardResult.Granted);
        _player.Inventory.Items.Should().ContainSingle();
    }

    /// <summary>The database refuses the item: the step, the item and the yang are all missing after the dead letter</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Complete_DatabaseRefuses_NeitherTheStepNorTheItemNorTheGoldIsWrittenAsync(DatabaseProvider provider)
    {
        var quest = NewRewardQuest();
        quest.State.SetFlag("kills", 10);
        await Queue.FlushAsync();
        var gold = await DbGoldAsync();
        await FailOnAsync(FAIL_INSERT);

        await quest.Awaiting(x => x.CompleteStepAsync("open", "done", Reward(1_000))).Should().ThrowAsync<DeadLetterException>();
        await Queue.FlushAsync();
        _connection.DidNotReceive().Send(Arg.Any<SetItem>()); // the client saw nothing

        Queue.DeadLettered.Should().Be(1);
        (await DbGoldAsync()).Should().Be(gold);
        (await RowsAsync()).Should().BeEmpty();
        var saved = await SavedQuestsAsync();
        saved.Should().ContainSingle().Which.State.Should().Be("open");
    }

    /// <summary>The write is held: the item is held in memory, the client has seen nothing, and no other reward is given</summary>
    [Fact]
    public async Task Complete_WhileTheWriteIsHeld_TheItemIsHeldTheClientSawNothingAndAChainedStepWaitsAsync()
    {
        var quest = NewRewardQuest();
        // The row of the quest is written first and awaited, so the write that is held below is always the same one: the
        // UPDATE of the step. Held on the INSERT it raced with the consumer (a descheduled test thread let the first
        // write through before the hold, and the hold was never reached).
        await Queue.FlushAsync();
        var hold = HoldWrites("UPDATE", "PlayerQuests");

        var clock = System.Diagnostics.Stopwatch.StartNew();
        quest.State.AddFlag("kills", 1); // only queued: the tick does not wait
        var first = quest.CompleteStepAsync("open", "done", Reward(10));
        clock.Stop();
        clock.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3));
        await ReachedAsync(hold);

        first.IsCompleted.Should().BeFalse("it waits for the database");
        var item = _player.Inventory.Items.Should().ContainSingle().Subject;
        _player.IsHeld(item).Should().BeTrue();
        _connection.DidNotReceive().Send(Arg.Any<SetItem>());
        (await quest.CompleteStepAsync("done", "next", Reward(5))).Should().Be(QuestRewardResult.Busy);
        quest.State.Name.Should().Be("done");

        hold.Gate.Set();
        (await first).Should().Be(QuestRewardResult.Granted);
        _player.IsHeld(item).Should().BeFalse();
        _connection.Received(1).Send(Arg.Is<SetItem>(s => s.ItemId == VNUM));
        (await quest.CompleteStepAsync("done", "next", Reward(5))).Should().Be(QuestRewardResult.Granted);
        (await SavedQuestsAsync()).Should().ContainSingle().Which.State.Should().Be("next");
    }

    [Fact]
    public async Task Complete_TheCacheFails_TheRewardIsStillGivenAndShownAsync()
    {
        var quest = NewRewardQuest();
        _serverCache.FailSet = _ => true;
        _serverCache.FailDel = _ => true;

        var result = await quest.CompleteStepAsync("open", "done", Reward(10));

        _serverCache.FailSet = null;
        _serverCache.FailDel = null;
        result.Should().Be(QuestRewardResult.Granted);
        _connection.Received(1).Send(Arg.Is<SetItem>(s => s.ItemId == VNUM));
        (await RowsAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task Complete_DeadOrEndedSession_RefusesBeforeTouchingAnythingAsync()
    {
        var quest = NewRewardQuest();
        await Queue.FlushAsync();
        _player.Die();

        (await quest.CompleteStepAsync("open", "done", Reward(10))).Should().Be(QuestRewardResult.Unavailable);

        quest.State.Name.Should().Be("open");
        _player.Inventory.Items.Should().BeEmpty();
        Queue.Pending.Should().Be(0);
    }

    [Fact]
    public async Task Complete_SessionEnded_RefusesBeforeTouchingAnythingAsync()
    {
        var quest = NewRewardQuest();
        _player.AbortSession("test");

        (await quest.CompleteStepAsync("open", "done", Reward(10))).Should().Be(QuestRewardResult.Unavailable);

        quest.State.Name.Should().Be("open");
        _player.Inventory.Items.Should().BeEmpty();
    }

    /// <summary>The bag has room for the first two of three: none goes in, nothing is queued, the room is still there</summary>
    [Fact]
    public async Task Complete_TheLastOfSeveralItemsDoesNotFit_NothingChangesAsync()
    {
        var quest = NewRewardQuest();
        var bag = _player.Bag;
        await Queue.FlushAsync();
        for (var i = 0; i < bag.Size - 2; i++) bag.TryPlaceFirstFree(new ItemInstance { ItemId = VNUM, Count = 1 }).Should().BeTrue();
        var before = _player.Inventory.Items.Count;

        (await quest.CompleteStepAsync("open", "done", Reward(500, items: 3))).Should().Be(QuestRewardResult.NoSpace);

        quest.State.Name.Should().Be("open");
        _player.Inventory.Items.Count.Should().Be(before);
        Queue.Pending.Should().Be(0);
        _connection.DidNotReceive().Send(Arg.Any<SetItem>());
        bag.TryPlaceFirstFree(new ItemInstance { ItemId = VNUM, Count = 1 }).Should().BeTrue("the room is still free");
        bag.TryPlaceFirstFree(new ItemInstance { ItemId = VNUM, Count = 1 }).Should().BeTrue();
    }

    [Fact]
    public async Task Complete_TheSameRewardTwice_GivesTwoItemsOfItsOwnAsync()
    {
        var reward = Reward(0, items: 1);
        var quest = NewRewardQuest();

        (await quest.CompleteStepAsync("open", "done", reward)).Should().Be(QuestRewardResult.Granted);
        quest.State.SetName("open");
        (await quest.CompleteStepAsync("open", "done", reward)).Should().Be(QuestRewardResult.Granted);

        _player.Inventory.Items.Should().HaveCount(2);
        _player.Inventory.Items.Select(x => x.Id).Distinct().Should().HaveCount(2);
        (await RowsAsync()).Should().HaveCount(2);
    }

    /// <summary>The player leaves with the step half done and comes back: the counter and the step are where they were</summary>
    [Fact]
    public async Task Relogin_QuestStateAndFlagsAreBackAsync()
    {
        _services.GetRequiredService<IQuestManager>().RegisterQuest(typeof(RewardQuest));
        await _player.LoadAsync();
        var quest = (RewardQuest)_player.Quests[typeof(RewardQuest).FullName!];
        quest.State.SetName("hunting");
        quest.State.AddFlag("kills", 5);
        await _player.OnDespawnAsync();

        using var again = ActivatorUtilities.CreateInstance<PlayerEntity>(_services,
            new PlayerData { Id = PLAYER_ID, Name = "Dropper", Empire = EEmpire.CHUNJO },
            Substitute.For<IGameConnection>());
        await again.LoadAsync();

        var back = again.Quests[typeof(RewardQuest).FullName!].State;
        back.Name.Should().Be("hunting");
        back.GetFlag("kills").Should().Be(5);
        back.QuestId.Should().Be(REWARD_ID);
    }

    /// <summary>Refused after the commit started: the yang is taken back, the session ends and nothing is written later</summary>
    [Fact]
    public async Task Complete_DatabaseRefuses_TheSessionEnds_AndTheYangIsTakenBackAsync()
    {
        var quest = NewRewardQuest();
        await Queue.FlushAsync();
        var gold = await DbGoldAsync();
        var inMemory = _player.Player.Gold;
        await FailOnAsync(FAIL_INSERT);

        await quest.Awaiting(x => x.CompleteStepAsync("open", "done", Reward(1_000))).Should().ThrowAsync<DeadLetterException>();

        _connection.Received().Close(Arg.Any<bool>());
        _player.Player.Gold.Should().Be(inMemory, "the grant takes back what it added; the session ends all the same");
        _player.SavePlayerSnapshot(); // nothing of this session is written any more
        await StopFailingAsync();
        await Queue.FlushAsync();
        (await DbGoldAsync()).Should().Be(gold);
    }

    private Task<PlayerEntity.Granted> HandOverAsync(RewardQuest quest, ItemInstance item, byte take) =>
        _player.GrantAsync(new PlayerEntity.Grant([], Spend: item, SpendCount: take, InUnit: () => quest.State.AddFlag("claws", take)));

    /// <summary>A hand-over is one unit: the counter and the item leave in the same write, so a stop never leaves one without the other</summary>
    [Fact]
    public async Task HandOver_TheCounterAndTheStackAreWrittenInOneUnitAsync()
    {
        var quest = NewRewardQuest();
        var item = await GiveStackAsync(5);
        await Queue.FlushAsync();

        (await HandOverAsync(quest, item, 3)).Done.Should().BeTrue();
        (await RowsAsync()).Should().ContainSingle().Which.Count.Should().Be(2);
        (await SavedQuestsAsync()).Should().ContainSingle().Which.Flags.Should().ContainKey("claws").WhoseValue.Should().Be(3);
        item.Count.Should().Be(2);
    }

    [Fact]
    public async Task HandOver_DatabaseRefuses_TheStackIsWholeAndNothingIsWrittenAsync()
    {
        var quest = NewRewardQuest();
        var item = await GiveStackAsync(5);
        await Queue.FlushAsync();
        await FailOnAsync("UPDATE Items");

        await FluentActions.Awaiting(() => HandOverAsync(quest, item, 3)).Should().ThrowAsync<DeadLetterException>();
        await Queue.FlushAsync();

        item.Count.Should().Be(5, "the take was undone in memory");
        (await RowsAsync()).Should().ContainSingle().Which.Count.Should().Be(5);
        (await SavedQuestsAsync()).Should().NotContain(q => q.Flags.Any(f => f.Key == "claws"));
    }

    [Fact]
    public async Task HandOver_OfMoreThanTheStackHolds_ChangesNothingAsync()
    {
        var quest = NewRewardQuest();
        var item = await GiveStackAsync(2);

        (await HandOverAsync(quest, item, 3)).Done.Should().BeFalse();

        item.Count.Should().Be(2);
        quest.State.GetFlag("claws").Should().Be(0);
    }

    [Fact]
    public async Task HandOver_TwoAtOnce_TheSecondWaitsAndTheStackIsTakenOnceAsync()
    {
        var quest = NewRewardQuest();
        var item = await GiveStackAsync(5);

        var first = HandOverAsync(quest, item, 3);
        var second = HandOverAsync(quest, item, 3);

        (await Task.WhenAll(first, second)).Count(g => g.Done).Should().Be(1);
        item.Count.Should().Be(2);
        quest.State.GetFlag("claws").Should().Be(3);
    }

    /// <summary>What a script takes: two stacks and yang, for a prize in yang. All of it in one unit</summary>
    private Task<PlayerEntity.Granted> TakeAsync(RewardQuest quest, uint cost, params (ItemInstance, byte)[] takes) =>
        _player.GrantAsync(new PlayerEntity.Grant([], Gold: 30, InUnit: () => quest.State.AddFlag("given", 1), Takes: takes, Cost: cost));

    [Fact]
    public async Task Take_StacksAndYang_GoInOneUnitWithTheStateAsync()
    {
        var quest = NewRewardQuest();
        var (whole, part) = (await GiveStackAsync(2), await GiveStackAsync(5));
        _player.Player.Gold = 1_000;
        await Queue.FlushAsync();

        (await TakeAsync(quest, 400, (whole, 2), (part, 1))).Done.Should().BeTrue();

        (await RowsAsync()).Should().ContainSingle().Which.Count.Should().Be(4);
        (await DbGoldAsync()).Should().Be(630);
        (await SavedQuestsAsync()).Should().ContainSingle().Which.Flags.Should().ContainKey("given");
        _player.Inventory.Items.Should().ContainSingle().Which.Should().BeSameAs(part);
    }

    [Fact]
    public async Task Take_DatabaseRefuses_EverythingIsBackAsync()
    {
        var quest = NewRewardQuest();
        var (whole, part) = (await GiveStackAsync(2), await GiveStackAsync(5));
        _player.Player.Gold = 1_000;
        await Queue.FlushAsync();
        await FailOnAsync("UPDATE Items");

        await FluentActions.Awaiting(() => TakeAsync(quest, 400, (whole, 2), (part, 1))).Should().ThrowAsync<DeadLetterException>();

        (whole.Count, part.Count, _player.Player.Gold).Should().Be(((byte)2, (byte)5, 1_000u));
        _player.Inventory.Items.Should().HaveCount(2);
    }

    /// <summary>It stops before the yang moved: what was never taken is not given back, and what was never given is not taken</summary>
    [Fact]
    public async Task Take_FailsBeforeTheYangMoves_TheYangIsWhatItWasAsync()
    {
        var part = await GiveStackAsync(5);
        _player.Player.Gold = 1_000;

        await FluentActions.Awaiting(() => _player.GrantAsync(new PlayerEntity.Grant([], Gold: 30, InUnit: () => throw new InvalidOperationException(), Takes: [(part, 1)], Cost: 400)))
            .Should().ThrowAsync<InvalidOperationException>();

        (_player.Player.Gold, part.Count).Should().Be((1_000u, (byte)5));
    }

    [Theory]
    [InlineData(1_001u, 1, false)] // the yang
    [InlineData(400u, 6, false)] // more than the stack holds
    [InlineData(400u, 0, false)]
    [InlineData(400u, 1, true)] // the same stack twice
    public async Task Take_OfWhatHeHasNot_ChangesNothingAsync(uint cost, byte take, bool twice)
    {
        var quest = NewRewardQuest();
        var part = await GiveStackAsync(5);
        _player.Player.Gold = 1_000;

        (await (twice ? TakeAsync(quest, cost, (part, take), (part, take)) : TakeAsync(quest, cost, (part, take)))).Done.Should().BeFalse();

        (_player.Player.Gold, part.Count, quest.State.GetFlag("given")).Should().Be((1_000u, (byte)5, 0));
    }

    // ---- the hand-over of a quest file itself: the counter goes back only when the unit is known not to be written

    /// <summary>A quest file whose step wants five of <see cref="VNUM"/>, two of them delivered before, and a stack of three to hand over</summary>
    private async Task<(Func<Task> HandOver, QuestState State, ItemInstance Item)> FileHandOverAsync()
    {
        var report = new ContentReport();
        var definition = QuestDefinitionReader.Read("reward_test.quest.json", System.Text.Encoding.UTF8.GetBytes($$"""
            { "format": 1, "id": "{{REWARD_ID}}", "npcs": { "smith": 20016 }, "start": { "npc": "smith", "level": { "min": 1 } },
              "steps": [{ "id": "gather", "kind": "deliver", "flag": "claws", "npc": "smith", "item": {{VNUM}}, "count": 5, "turnIn": { "npc": "smith" }, "shows": { "text": "c.step", "kind": "item" } }],
              "reward": { "items": [{ "item": {{VNUM}} }], "full": "f", "busy": "b" } }
            """), report);
        definition.Should().NotBeNull(string.Join("; ", report.Faults.Select(f => f.Pointer + " " + f.Message)));
        var state = new QuestState(REWARD_ID);
        state.Changed += changed => _player.SaveQuestState(changed.ToData());
        state.SetName("gather");
        state.SetFlag("claws", 2);
        var item = await GiveStackAsync(3);
        await Queue.FlushAsync();
        var quest = new FileQuest(state, _player, definition!);
        return (() => quest.HandOverAsync(definition!.Steps[0], definition.Steps[0], item), state, item);
    }

    /// <summary>A part of the missing experience, in a script and in a file: never above <c>Game:Quests:Limits:MaxExperience</c>, and nothing at the last level, whatever its row of the table says</summary>
    [Theory]
    [InlineData(true, 100_000u, false, 5_000u)]
    [InlineData(true, 100_000_000u, false, 1_000_000u)]
    [InlineData(true, 100_000u, true, 0u)]
    [InlineData(false, 100_000u, false, 5_000u)]
    [InlineData(false, 100_000_000u, false, 1_000_000u)]
    [InlineData(false, 100_000u, true, 0u)]
    public void APartOfTheMissingExperience_IsHeldToTheLimit_AndIsNothingAtTheLastLevel(bool script, uint needed, bool last, uint paid)
    {
        var table = _services.GetRequiredService<IExperienceManager>();
        table.GetNeededExperience(Arg.Any<byte>()).Returns(needed);
        table.MaxLevel.Returns((byte)(last ? _player.Player.Level : _player.Player.Level + 1));
        var report = new ContentReport();

        QuestReward? reward;
        if (script)
        {
            var quest = Pallasite.Game.Quest.Scripts.ScriptCompiler.Read("reward_test.quest", System.Text.Encoding.UTF8.GetBytes("""
                // A part of the experience.
                quest reward_test "Uma" | "One"
                npc smith = 20016
                start {
                    from smith
                    offer {
                        smith: "Vai." | "Go."
                    }
                }
                step gather {
                    goal talk smith "Falar" | "Talk"
                    on talk smith {
                        finish {
                            experience 5% of missing
                        }
                    }
                }
                """.ReplaceLineEndings("\n")), report);
            quest.Should().NotBeNull(report.ToText());
            reward = new Pallasite.Game.Quest.Scripts.ScriptQuest(new QuestState(REWARD_ID), _player, quest!.Script!).RewardOf(quest.Script!.Pays[0]);
        }
        else
        {
            var definition = QuestDefinitionReader.Read("reward_test.quest.json", System.Text.Encoding.UTF8.GetBytes($$"""
                { "format": 1, "id": "{{REWARD_ID}}", "npcs": { "smith": 20016 }, "start": { "npc": "smith", "level": { "min": 1 } },
                  "steps": [{ "id": "gather", "kind": "deliver", "flag": "claws", "npc": "smith", "item": {{VNUM}}, "count": 5, "turnIn": { "npc": "smith" }, "shows": { "text": "c.step", "kind": "item" } }],
                  "reward": { "xp": { "percentOfMissing": 5 }, "full": "f", "busy": "b" } }
                """), report);
            definition.Should().NotBeNull(string.Join("; ", report.Faults.Select(f => f.Pointer + " " + f.Message)));
            reward = new FileQuest(new QuestState(REWARD_ID), _player, definition!).RewardOf(definition!.Reward);
        }

        reward!.Experience.Should().Be(paid);
    }

    private async Task<int> SavedClawsAsync() => (await SavedQuestsAsync()).Single().Flags.Single(f => f.Key == "claws").Value;

    [Fact]
    public async Task FileHandOver_DatabaseRefuses_TheCounterAndTheStackAreAsTheyWereAsync()
    {
        var (handOver, state, item) = await FileHandOverAsync();
        await FailOnAsync(FAIL_DELETE);

        await handOver.Should().ThrowAsync<DeadLetterException>();

        state.GetFlag("claws").Should().Be(2);
        item.Count.Should().Be(3);
        (await SavedClawsAsync()).Should().Be(2);
        (await RowsAsync()).Should().ContainSingle().Which.Count.Should().Be(3);
    }

    /// <summary>What a quest takes at a hand-in is written with its reason: a line with none is counted as a mistake ("movements with no reason")</summary>
    [Fact]
    public async Task FileHandOver_IsWrittenAsTakenByAQuestAsync()
    {
        var (handOver, _, item) = await FileHandOverAsync();
        await ClearLogAsync();

        await handOver();
        await Queue.FlushAsync();

        var lines = await _db.ItemMovements.AsNoTracking().ToArrayAsync(TestContext.Current.CancellationToken);
        lines.Should().Contain(l => l.ItemId == item.Id).And.OnlyContain(l => l.Reason == (short)MoveReason.Quest);
    }

    [Fact]
    public async Task FileHandOver_UnknownOutcome_PutsNothingBackAsync()
    {
        var (handOver, state, _) = await FileHandOverAsync();
        LoseTheNextCommit();

        await handOver.Should().ThrowAsync<WriteOutcomeUnknownException>();

        state.GetFlag("claws").Should().Be(5, "the row may be stored: the session ends and the next login reads the database");
    }

    /// <summary>The unit is written and only the cache entry of the item fails: the item is gone, so the credit stays, in memory and in the database</summary>
    [Fact]
    public async Task FileHandOver_TheCacheFailsAfterTheCommit_TheCreditStaysAsync()
    {
        var (handOver, state, _) = await FileHandOverAsync();
        _serverCache.FailDel = key => key.StartsWith("item:", StringComparison.Ordinal);

        await handOver.Should().ThrowAsync<Exception>();
        _serverCache.FailDel = null;

        (await RowsAsync()).Should().BeEmpty("the item was handed over");
        state.GetFlag("claws").Should().Be(5);
        (await SavedClawsAsync()).Should().Be(5);
    }
}

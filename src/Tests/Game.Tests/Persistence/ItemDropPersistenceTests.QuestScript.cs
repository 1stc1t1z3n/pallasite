using System.Text;
using AwesomeAssertions;
using Pallasite.API;
using Core.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Content;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quest.Scripts;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;
using Xunit;

#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)

namespace Game.Tests;

/// <summary>What a quest script pays, on the real player and database: once, with its state and its mark, whatever stops in the middle</summary>
public partial class ItemDropPersistenceTests
{
    private static readonly string PaysTwice = """
        // Pays a potion, then yang.
        quest reward_test "Teste" | "Test"

        npc smith = 20016
        item potion = 27001

        saved visits number 0 to 9

        start {
            from smith
            offer {
                smith: "Olá." | "Hello."
            }
        }

        step first {
            goal talk smith "Falar" | "Talk"

            on talk smith {
                add 1 to visits
                pay potion {
                    item 1 potion
                    yang 100
                    experience 1
                    add 2 to visits
                    go second
                }
            }
        }

        step second {
            goal talk smith "Falar" | "Talk"

            on talk smith {
                if visits is 9 {
                    go first
                }
                finish {
                    yang 500
                }
            }
        }
        """.ReplaceLineEndings("\n");

    private static (Func<Task> Talk, QuestState State) NewScriptQuest(PlayerEntity player, QuestStateData? saved = null, QuestFlagBudget? budget = null, string? text = null)
    {
        var report = new ContentReport();
        var script = ScriptCompiler.Read(REWARD_ID + ".quest", Encoding.UTF8.GetBytes(text ?? PaysTwice), report)?.Script;
        script.Should().NotBeNull(report.ToText());
        var state = new QuestState(REWARD_ID, budget);
        state.TryTransition("", saved?.State ?? "first", [.. (saved?.Flags ?? []).Select(f => (f.Key, f.Value))]);
        state.Changed += changed => player.SaveQuestState(changed.ToData());
        if (saved is null) player.SaveQuestState(state.ToData());
        var quest = new ScriptQuest(state, player, script!);
        quest.Init();
        player.Quests[REWARD_ID] = quest; // his lasting bonuses are asked of his quests
        return (() => quest.NpcClickEvents.Single().Callback(player, 1), state);
    }

    private static string Boosting(int value, string time) => PaysTwice.Replace("item 1 potion", $"boost attack {value} for {time}\n            item 1 potion", StringComparison.Ordinal);

    private async Task<AffectData[]> SavedAffectsAsync()
    {
        await Queue.FlushAsync();
        using var scope = _services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IDbPlayerRepository>().GetAffectsAsync(PLAYER_ID);
    }

    /// <summary>A bonus for a time is part of the payment's write: with it refused, neither a row nor the player has it, and the step is still to pay</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AScript_BonusForATime_IsInThePaymentsWriteAsync(bool refused)
    {
        _player.RestoreAffects();
        var (talk, state) = NewScriptQuest(_player, text: Boosting(50, "30 minutes"));
        await Queue.FlushAsync();
        if (refused) await FailOnAsync(FAIL_INSERT); // the potion of the same payment

        try
        {
            await talk();
        }
        catch (Exception e) when (refused && e is not OperationCanceledException)
        {
            // the session ends with the write that was refused
        }

        _writeFailures.Stop();
        var saved = await SavedAffectsAsync();
        var on = _player.AffectSecondsLeft(PlayerEntity.QuestBoostAffect, EApplyType.ATT_GRADE_BONUS);
        if (refused)
        {
            saved.Should().BeEmpty("the row is in the write that was refused");
            on.Should().BeNull("he has it only once it is written");
            state.Name.Should().Be("first");
        }
        else
        {
            saved.Should().ContainSingle().Which.Should().Match<AffectData>(a => a.Type == PlayerEntity.QuestBoostAffect && a.Value == 50);
            on.Should().BeInRange(1, 1800);
        }
    }

    /// <summary>A smaller or shorter prize does not cut a bigger one that runs</summary>
    [Theory]
    [InlineData(40, "2 hours", 50, false)]
    [InlineData(50, "10 minutes", 50, false)]
    [InlineData(50, "2 hours", 50, true)]
    [InlineData(60, "1 minute", 60, true)]
    public async Task AScript_BonusForATime_DoesNotCutABetterOneAsync(int value, string time, int kept, bool replaced)
    {
        _player.RestoreAffects();
        _player.AddAffect(PlayerEntity.QuestBoostAffect, EApplyType.ATT_GRADE_BONUS, 50, 0, 1800, 0);
        var (talk, _) = NewScriptQuest(_player, text: Boosting(value, time));

        await talk();

        var row = (await SavedAffectsAsync()).Should().ContainSingle().Subject;
        row.Value.Should().Be(kept);
        _player.GetAffectBonus(EApplyType.ATT_GRADE_BONUS).Should().Be(kept);
        var left = _player.AffectSecondsLeft(PlayerEntity.QuestBoostAffect, EApplyType.ATT_GRADE_BONUS);
        if (!replaced) left.Should().BeInRange(1700, 1800);
        else left.Should().NotBeInRange(1700, 1800);
    }

    [Fact]
    public async Task AScript_PaysWithItsStateItsNamesAndItsMark_InOneWriteAsync()
    {
        var (talk, state) = NewScriptQuest(_player);
        var gold = _player.Player.Gold;

        await talk();

        state.Name.Should().Be("second");
        _player.Player.Gold.Should().Be(gold + 100);
        (await RowsAsync()).Should().ContainSingle();
        var saved = (await SavedQuestsAsync()).Should().ContainSingle().Subject;
        saved.State.Should().Be("second");
        saved.Flags.Should().BeEquivalentTo([new KeyValuePair<string, int>("paid_potion", 1), new KeyValuePair<string, int>("visits", 3)]);

        await talk();
        state.Name.Should().Be("done");
        await talk();
        _player.Player.Gold.Should().Be(gold + 600, "a quest that is done pays nothing");
    }

    /// <summary>The player is back in the step that paid (the script was edited, or a way leads back): what goes with the payment runs, the payment does not</summary>
    [Fact]
    public async Task AScript_ThatPaidAlready_GoesOnWithoutPayingAsync()
    {
        var (talk, state) = NewScriptQuest(_player, new QuestStateData(REWARD_ID, "first", [new("paid_potion", 1)]));
        var gold = _player.Player.Gold;

        await talk();

        state.Name.Should().Be("second");
        state.GetFlag("visits").Should().Be(3);
        _player.Player.Gold.Should().Be(gold);
        (await RowsAsync()).Should().BeEmpty();
    }

    /// <summary>The server stops between the prize and its save: nothing of it was written, so after the next login it is paid, once</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task AScript_StoppedBetweenThePrizeAndTheSave_PaysOnceAsync(DatabaseProvider provider)
    {
        var (talk, _) = NewScriptQuest(_player);
        await Queue.FlushAsync();
        var gold = await DbGoldAsync();
        await FailOnAsync(FAIL_INSERT);

        await talk.Should().ThrowAsync<DeadLetterException>();
        await Queue.FlushAsync();
        var saved = (await SavedQuestsAsync()).Should().ContainSingle().Subject;
        saved.State.Should().Be("first");
        saved.Flags.Should().BeEmpty("neither the mark nor the names of an unpaid payment are saved");
        (await RowsAsync()).Should().BeEmpty();
        (await DbGoldAsync()).Should().Be(gold);
        await StopFailingAsync();

        using var again = EntityOfSelection(await SelectAsync()); // the next login
        again.Player.Gold = 50; // the seed's yang is near the most a purse holds
        await again.LoadAsync();
        var (talkAgain, state) = NewScriptQuest(again, saved);
        await talkAgain();
        state.Name.Should().Be("second");
        (await SavedQuestsAsync()).Single().Flags.Should().Contain(new KeyValuePair<string, int>("paid_potion", 1));
        (await RowsAsync()).Should().ContainSingle();
        (await DbGoldAsync()).Should().Be(150);
    }

    /// <summary>His horse goes up with what is taken for it; a database that refuses it leaves the yang, the horse and the state as they were, in memory too</summary>
    [Theory]
    [InlineData(5, false)]
    [InlineData(5, true)]
    [InlineData(0, false)]
    [InlineData(30, false)]
    public async Task AScript_RaisesHisHorse_WithWhatItTakes_OrNothingAsync(byte level, bool refused)
    {
        var (talk, state) = NewScriptQuest(_player, new QuestStateData(REWARD_ID, "second", [new("visits", 3)]), text: PaysTwice.Replace("yang 500", "take 1000 yang\n                    horse level next\n                    set visits to 7", StringComparison.Ordinal));
        _player.Player.Gold = 5000;
        _player.GiveHorse(level);
        var health = _player.Player.HorseHealth = Math.Max(0, _player.Player.HorseHealth - 1);
        await Queue.FlushAsync();
        if (refused) await FailOnAsync(FAIL_UPDATE.Replace("Items", "Players", StringComparison.Ordinal));

        if (refused) await talk.Should().ThrowAsync<DeadLetterException>();
        else await talk();

        var raised = level == 5 && !refused;
        (_player.Player.HorseLevel, _player.Player.HorseHealth, _player.Player.Gold, state.Name, state.GetFlag("visits")).Should()
            .Be(raised ? ((byte)6, Pallasite.Game.HorseRules.MaxHealth(6), 4000u, "done", 7) : (level, health, 5000u, "second", 3));
    }

    /// <summary>A lasting bonus is worked out from the mark of its payment: it is there with the payment, and goes when the database refuses it</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AScript_GivesALastingBonus_WithItsPayment_OrNothingAsync(bool refused)
    {
        var (talk, state) = NewScriptQuest(_player, text: PaysTwice.Replace("yang 100", "bonus life 500", StringComparison.Ordinal).Replace("finish {", "finish last {", StringComparison.Ordinal).Replace("yang 500", "bonus defence 7", StringComparison.Ordinal));
        _player.RefreshLastingBonuses();
        var before = (_player.GetBonus(EApplyType.MAX_HP), _player.GetBonus(EApplyType.DEF_GRADE_BONUS), _player.GetPoint(EPoint.MAX_HP));
        await Queue.FlushAsync();
        if (refused) await FailOnAsync(FAIL_INSERT);

        if (refused) await talk.Should().ThrowAsync<DeadLetterException>();
        else await talk();

        state.GetFlag("paid_potion").Should().Be(refused ? 0 : 1);
        (_player.GetBonus(EApplyType.MAX_HP), _player.GetPoint(EPoint.MAX_HP)).Should().Be(refused ? (before.Item1, before.Item3) : (before.Item1 + 500, before.Item3 + 500));
        if (refused) return;

        await talk();
        state.Name.Should().Be("done");
        (_player.GetBonus(EApplyType.MAX_HP), _player.GetBonus(EApplyType.DEF_GRADE_BONUS)).Should().Be((before.Item1 + 500, before.Item2 + 7));
        _player.RefreshLastingBonuses();
        _player.GetBonus(EApplyType.MAX_HP).Should().Be(before.Item1 + 500, "counted once, however often the sums are worked out");
    }

    /// <summary>The names all his quests save have a limit: a payment that would pass it is refused before anything is given</summary>
    [Fact]
    public async Task AScript_WithNoRoomForWhatItSaves_GivesNothingAsync()
    {
        var budget = new QuestFlagBudget();
        for (var q = 0; q * QuestState.MaxFlagsPerQuest < QuestState.MaxFlagsPerPlayer; q++)
            new QuestState($"other{q}", budget).Load("on", Enumerable.Range(0, QuestState.MaxFlagsPerQuest).Select(i => new KeyValuePair<string, int>($"f{i}", 1)));
        var (talk, state) = NewScriptQuest(_player, budget: budget);
        var (gold, experience) = (_player.Player.Gold, _player.Player.Experience);

        await talk();

        state.Name.Should().Be("first");
        state.Flags.Should().BeEmpty();
        (_player.Player.Gold, _player.Player.Experience).Should().Be((gold, experience));
        (await RowsAsync()).Should().BeEmpty();
        _player.RewardPending.Should().BeFalse();
    }

    [Fact]
    public async Task AScript_WithAFullBag_ChangesNothingAsync()
    {
        var (talk, state) = NewScriptQuest(_player);
        for (var i = 0; i < _player.Bag.Size; i++) _player.Bag.TryPlaceFirstFree(new ItemInstance { ItemId = VNUM, Count = 200 });
        var gold = _player.Player.Gold;

        await talk();

        state.Name.Should().Be("first");
        state.Flags.Should().BeEmpty("the visit was not counted either: what an event changes is saved together");
        _player.Player.Gold.Should().Be(gold);
    }
}

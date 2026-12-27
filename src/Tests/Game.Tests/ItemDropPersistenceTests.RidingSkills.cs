using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quest;
using Xunit;

#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)

namespace Game.Tests;

/// <summary>The Horse Riding Manual: the manual, the point and the wait are one unit, so a database that refuses it gives the manual back and no point and no wait</summary>
public partial class ItemDropPersistenceTests
{
    [Fact]
    public async Task RidingManual_DatabaseRefuses_TheManualIsBack_NoPointNoWaitAsync()
    {
        _player.HorseOptions.ManualItem = VNUM;
        var quest = new RidingSkillsQuest(new QuestState("riding_skills"), _player);
        _player.Quests[typeof(RidingSkillsQuest).FullName!] = quest;
        quest.Flags.Changed += changed => _player.SaveQuestState(changed.ToData()); // the hook a login attaches: the flags are saved as they change
        _player.Player.Level = 60;
        _player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
        _player.RollInclusive = (min, _) => min; // a win
        var manual = new ItemInstance { ItemId = VNUM, Count = 2 };
        (await _player.Inventory.PlaceItemAsync(manual)).Should().BeTrue();
        await Queue.FlushAsync();
        await FailOnAsync("UPDATE Items");

        var act = () => _player.ReadRidingManualAsync(manual);

        await act.Should().ThrowAsync<DeadLetterException>();
        manual.Count.Should().Be(2);
        quest.Flags.GetFlag("points").Should().Be(0);
        quest.Flags.GetFlag("next").Should().Be(0);
        await Queue.FlushAsync();
        (await _db.PlayerQuestFlags.AsNoTracking().AnyAsync(f => f.PlayerId == PLAYER_ID && f.Name == "points" && f.Value > 0, TestContext.Current.CancellationToken))
            .Should().BeFalse("the point is written in the manual's unit, so the refusal keeps it out of the database too");
    }

    [Fact]
    public async Task RidingManual_TwoReadsAtOnce_GiveOnePointAndUseOneManualAsync()
    {
        _player.HorseOptions.ManualItem = VNUM;
        var quest = new RidingSkillsQuest(new QuestState("riding_skills"), _player);
        _player.Quests[typeof(RidingSkillsQuest).FullName!] = quest;
        _player.Player.Level = 60;
        _player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
        _player.RollInclusive = (min, _) => min;
        var first = new ItemInstance { ItemId = VNUM, Count = 2 };
        var second = new ItemInstance { ItemId = VNUM, Count = 2 };
        (await _player.Inventory.PlaceItemAsync(first)).Should().BeTrue();
        (await _player.Inventory.PlaceItemAsync(second)).Should().BeTrue();
        await Queue.FlushAsync();

        await Task.WhenAll(_player.ReadRidingManualAsync(first), _player.ReadRidingManualAsync(second));

        quest.Flags.GetFlag("points").Should().Be(1);
        (first.Count + second.Count).Should().Be(3, "one manual went");
    }
}

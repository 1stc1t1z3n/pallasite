using AwesomeAssertions;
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
    }
}

using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quest;
using Pallasite.Game.Skills;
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

    [Fact]
    public async Task RidingManual_DatabaseRefusesAReadThatSkipsTheWait_KeepsTheAffect_AndSaysNothingAsync()
    {
        _player.HorseOptions.ManualItem = VNUM;
        var quest = new RidingSkillsQuest(new QuestState("riding_skills"), _player);
        _player.Quests[typeof(RidingSkillsQuest).FullName!] = quest;
        _player.Player.Level = 60;
        _player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
        _player.RollInclusive = (min, _) => min; // a win
        var waitsUntil = (int)_player.UtcNow.ToUnixTimeSeconds() + 100_000;
        quest.Flags.SetFlag("next", waitsUntil); // waiting, so the read uses up the affect that skips it
        _player.AddAffect(PlayerSkills.NoBookDelayAffect, EApplyType.NONE, 0, 0, 3600, 0, evenIfZero: true);
        _player.HasAffect(PlayerSkills.NoBookDelayAffect).Should().BeTrue("the setup adds the affect that skips the wait");
        var manual = new ItemInstance { ItemId = VNUM, Count = 2 };
        (await _player.Inventory.PlaceItemAsync(manual)).Should().BeTrue();
        await Queue.FlushAsync();
        await FailOnAsync("UPDATE Items");
        var before = _connection.ReceivedCalls().Count();

        var act = () => _player.ReadRidingManualAsync(manual);

        await act.Should().ThrowAsync<DeadLetterException>();
        _player.HasAffect(PlayerSkills.NoBookDelayAffect).Should().BeTrue("the manual was not used, so the affect was not either");
        quest.Flags.GetFlag("next").Should().Be(waitsUntil);
        var sent = _connection.ReceivedCalls().Skip(before).SelectMany(c => c.GetArguments()).ToArray();
        sent.OfType<CharacterPointChange>().Should().BeEmpty("no point was won");
        ChatsOf(_connection).Should().NotContain(m => m.Contains("ponto de montada", StringComparison.Ordinal) || m.Contains("riding point", StringComparison.Ordinal));
    }
}

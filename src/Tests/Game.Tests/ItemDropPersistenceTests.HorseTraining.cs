using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API.Core.Models;
using Pallasite.Game;
using Pallasite.Game.Horse;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quest;
using Xunit;

#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)

namespace Game.Tests;

/// <summary>The Stable Boy's payments are one unit: a database that refuses it leaves the medal, the yang, the horse and the quest state as they were</summary>
public partial class ItemDropPersistenceTests
{
    private HorseTrainingQuest QuestOf(string state, params (string Flag, int Value)[] flags)
    {
        var quest = new QuestState("horse_training");
        foreach (var (flag, value) in flags) quest.SetFlag(flag, value);
        quest.SetName(state);
        return new HorseTrainingQuest(quest, _player);
    }

    [Fact]
    public async Task HorseTraining_TheWonRollIsRefused_TheMedalTheHorseAndTheStateStayAsync()
    {
        _player.HorseOptions.MedalItem = VNUM;
        _player.GiveHorse(5);
        var health = _player.Player.HorseHealth - 1;
        _player.Player.HorseHealth = health;
        var medal = new ItemInstance { ItemId = VNUM, Count = 2 };
        (await _player.Inventory.PlaceItemAsync(medal)).Should().BeTrue();
        await Queue.FlushAsync();
        _player.RollInclusive = (min, _) => min; // the d100 gives 1: a win
        var quest = QuestOf("back", ("target", 6), ("wait", 99));
        await FailOnAsync("UPDATE Items");

        var act = () => quest.ReportAsync(_player);

        await act.Should().ThrowAsync<DeadLetterException>();
        _player.Player.HorseLevel.Should().Be(5);
        _player.Player.HorseHealth.Should().Be(health);
        medal.Count.Should().Be(2);
        quest.State.Name.Should().Be("back");
        quest.State.GetFlag("target").Should().Be(6);
        quest.State.GetFlag("wait").Should().Be(99);
    }

    [Fact]
    public async Task HorseTraining_TheBigStepIsRefused_TheYangTheSealTheHorseAndTheStateStayAsync()
    {
        const int price = 1000;
        _player.Services.GetRequiredService<HorseTestsService>().Set(new HorseTestsFile
        {
            Tests = [new() { Level = 11, Monsters = [1], Count = 1, Minutes = 30, Price = price, RiderLevel = 1 }],
        });
        _player.GiveHorse(10);
        _player.Player.Gold = 5000;
        var seal = new ItemInstance { ItemId = HorseRules.SealOf(10), Count = 2 };
        (await _player.Inventory.PlaceItemAsync(seal)).Should().BeTrue();
        await Queue.FlushAsync();
        var ready = (int)(_player.UtcNow - new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)).TotalSeconds - 1; // the wait is over
        var quest = QuestOf("bigwait", ("target", 11), ("ready", ready));
        await FailOnAsync("UPDATE Items");

        var act = () => quest.ReportAsync(_player);
        await act.Should().ThrowAsync<DeadLetterException>();
        _player.Player.Gold.Should().Be(5000);
        _player.Player.HorseLevel.Should().Be(10);
        seal.Count.Should().Be(2);
        quest.State.Name.Should().Be("bigwait");
        quest.State.GetFlag("ready").Should().Be(ready);
    }
}

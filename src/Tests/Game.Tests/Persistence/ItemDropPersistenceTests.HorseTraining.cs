using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Xunit;

#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)

namespace Game.Tests;

/// <summary>The Stable Boy's payments are one unit: a database that refuses it leaves the medal, the yang, the horse and the quest state as they were</summary>
public partial class ItemDropPersistenceTests
{
    /// <summary>The script of the guide, which has a ride, a hunt and the big tests</summary>
    private static string Training(uint medal, uint seal) => File.ReadAllText(Path.Combine(QuestScriptTests.Repository(), "docs", "guide", "guides", "horse-training.md")).ReplaceLineEndings("\n")
        .Split("```quest\n")[1].Split("```")[0]
        .Replace("quest horse_training", $"quest {REWARD_ID}", StringComparison.Ordinal)
        .Replace("medal = 50050", $"medal = {medal}", StringComparison.Ordinal).Replace("picture = 50051", $"picture = {seal}", StringComparison.Ordinal);

    [Fact]
    public async Task HorseTraining_TheWonRollIsRefused_TheMedalTheHorseAndTheStateStayAsync()
    {
        _player.GiveHorse(5);
        var health = _player.Player.HorseHealth - 1;
        _player.Player.HorseHealth = health;
        var medal = new ItemInstance { ItemId = VNUM, Count = 2 };
        (await _player.Inventory.PlaceItemAsync(medal)).Should().BeTrue();
        _player.RollInclusive = (min, _) => min; // the d100 gives 1: a win
        var (talk, state) = NewScriptQuest(_player, new QuestStateData(REWARD_ID, "back", [new("target", 6), new("wait", 99)]), text: Training(VNUM, 50051));
        await Queue.FlushAsync();
        await FailOnAsync("UPDATE Items");

        await talk.Should().ThrowAsync<DeadLetterException>();

        _player.Player.HorseLevel.Should().Be(5);
        _player.Player.HorseHealth.Should().Be(health);
        medal.Count.Should().Be(2);
        state.Name.Should().Be("back");
        state.GetFlag("target").Should().Be(6);
        state.GetFlag("wait").Should().Be(99);
    }

    [Fact]
    public async Task HorseTraining_TheBigStepIsRefused_TheYangTheSealTheHorseAndTheStateStayAsync()
    {
        _player.GiveHorse(10);
        _player.Player.Gold = 600_000;
        var seal = new ItemInstance { ItemId = VNUM, Count = 2 };
        (await _player.Inventory.PlaceItemAsync(seal)).Should().BeTrue();
        _time.Advance(new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero) - _time.GetUtcNow()); // the times of a quest begin in 2026
        var ready = (int)(_player.UtcNow - new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero)).TotalSeconds - 1; // the wait is over
        var (talk, state) = NewScriptQuest(_player, new QuestStateData(REWARD_ID, "bigwait", [new("target", 11), new("ready", ready)]), text: Training(50050, VNUM));
        await Queue.FlushAsync();
        await FailOnAsync("UPDATE Items");

        await talk.Should().ThrowAsync<DeadLetterException>();

        _player.Player.Gold.Should().Be(600_000);
        _player.Player.HorseLevel.Should().Be(10);
        seal.Count.Should().Be(2);
        state.Name.Should().Be("bigwait");
        state.GetFlag("ready").Should().Be(ready);
    }
}

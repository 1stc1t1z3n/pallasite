using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Persistence;
using Xunit;

namespace Game.Tests;

/// <summary>The Biologist of the guide (docs/guide/guides/biologist.md) with a real queue: a unit the database refuses takes nothing and writes nothing</summary>
public partial class ItemDropPersistenceTests
{
    private const uint BIO_PIECE = 27541, BIO_STONE = 27542, BIO_BOX = 27543;

    private (Func<uint, Task> Hand, QuestState State) NewBiologist(string step)
    {
        if (_time.GetUtcNow().Year < 2026) _time.Advance(new DateTimeOffset(2030, 3, 1, 12, 0, 0, TimeSpan.Zero) - _time.GetUtcNow()); // the times of a quest begin in 2026
        _player.RollInclusive = (min, _) => min; // every piece is accepted
        var script = File.ReadAllText(Path.Combine(QuestScriptTests.Repository(), "docs", "guide", "guides", "biologist.md")).ReplaceLineEndings("\n").Split("```quest\n")[1].Split("```")[0]
            .Replace("quest biologist", $"quest {REWARD_ID}", StringComparison.Ordinal).Replace("30001", $"{BIO_PIECE}", StringComparison.Ordinal).Replace("30002", $"{BIO_STONE}", StringComparison.Ordinal)
            .Replace("30003", $"{BIO_BOX}", StringComparison.Ordinal).Replace("hand 3 sample_30", "hand 1 sample_30", StringComparison.Ordinal);
        var (_, state) = NewScriptQuest(_player, new QuestStateData(REWARD_ID, step, []), text: script);
        var quest = (Pallasite.Game.Quest.Scripts.ScriptQuest)_player.Quests[REWARD_ID];
        return (item => quest.NpcGiveEvents.Single().Callback(_player, new ItemInstance { ItemId = item, Count = 1 }, 1), state);
    }

    private async Task<ItemInstance> BagAsync(uint item)
    {
        var instance = new ItemInstance { ItemId = item, Count = 1 };
        (await _player.Inventory.PlaceItemAsync(instance)).Should().BeTrue();
        await Queue.FlushAsync();
        return instance;
    }

    [Fact]
    public async Task APiece_RefusedByTheDatabase_StaysInTheBag_AndNothingIsWrittenAsync()
    {
        var (hand, state) = NewBiologist("level_30");
        var piece = await BagAsync(BIO_PIECE);
        await FailOnAsync(FAIL_PLAYER_UPDATE);

        var handing = () => hand(BIO_PIECE);

        await handing.Should().ThrowAsync<DeadLetterException>();
        piece.Count.Should().Be(1);
        (state.Name, state.GetFlag("got_30"), state.GetFlag("ready_at")).Should().Be(("level_30", 0, 0), "the state is back as it was");
        _player.Inventory.Items.Should().Contain(i => ReferenceEquals(i, piece), "the unit was refused: the piece is still his");
        (await SavedQuestsAsync()).Should().NotContain(q => q.Flags.Any(f => f.Key == "got_30" || f.Key == "ready_at"), "nothing of the refused unit reached the database");
    }

    [Fact]
    public async Task AStone_RefusedByTheDatabase_GivesNoBoxAndNoBonusAsync()
    {
        var (hand, state) = NewBiologist("level_30_stone");
        var stone = await BagAsync(BIO_STONE);
        await FailOnAsync(FAIL_PLAYER_UPDATE);

        var handing = () => hand(BIO_STONE);

        await handing.Should().ThrowAsync<DeadLetterException>();
        _player.Inventory.Items.Should().Contain(i => ReferenceEquals(i, stone));
        _player.Inventory.Items.Should().NotContain(i => i.ItemId == BIO_BOX, "no box");
        _player.GetBonus(EApplyType.MAX_HP).Should().Be(0, "no bonus");
        (state.Name, state.GetFlag("paid_stone_30")).Should().Be(("level_30_stone", 0), "the step is back as it was");
        (await SavedQuestsAsync()).Should().NotContain(q => q.State == "before_40", "the step did not move in the database");
    }

    [Fact]
    public async Task AStone_WithNoRoomForTheBox_IsKept_AndTheStepStaysAsync()
    {
        var (hand, state) = NewBiologist("level_30_stone");
        var stone = await BagAsync(BIO_STONE);
        var filler = new ItemInstance { ItemId = VNUM, Count = 1 };
        while (_player.Bag.TryPlaceFirstFree(filler)) filler = new ItemInstance { ItemId = VNUM, Count = 1 };

        await hand(BIO_STONE);

        _player.Inventory.Items.Should().Contain(i => ReferenceEquals(i, stone), "the stone stays: no room for the box");
        (state.Name, state.GetFlag("paid_stone_30")).Should().Be(("level_30_stone", 0));
    }
}

using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.Game.Biologist;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quest;
using Xunit;

namespace Game.Tests;

/// <summary>The Biologist (docs/design/biologist.md) with a real queue: a unit the database refuses takes nothing and writes nothing</summary>
public partial class ItemDropPersistenceTests
{
    private const uint BIO_PIECE = 27541, BIO_STONE = 27542, BIO_BOX = 27543, BIO_NPC = 20084;

    private BiologistQuest NewBiologist(int step = 1)
    {
        var service = new BiologistService(NullLogger<BiologistService>.Instance, Substitute.For<IFileProvider>(), _itemManager);
        BiologistFile.TryParse($$"""
            { "npc": {{BIO_NPC}}, "steps": [ { "level": 1, "piece": {{BIO_PIECE}}, "count": 1, "stone": {{BIO_STONE}}, "box": {{BIO_BOX}}, "bonus": [ { "apply": "MOV_SPEED", "value": 10 } ] },
                                            { "level": 1, "piece": 27545, "count": 1 } ] }
            """, out var file, out var error).Should().BeTrue(error);
        service.Set(file);
        _time.SetUtcNow(new DateTimeOffset(2030, 3, 1, 12, 0, 0, TimeSpan.Zero)); // after the epoch of the flags (2026)
        service.Roller = (min, _) => min; // every piece is accepted
        var quest = new BiologistQuest(new QuestState("biologist"), _player) { Source = service };
        quest.State.Changed += changed => _player.SaveQuestState(changed.ToData());
        quest.State.SetName("open");
        quest.State.SetFlag("step", step);
        return quest;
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
        var quest = NewBiologist();
        var piece = await BagAsync(BIO_PIECE);
        await Queue.FlushAsync();
        await FailOnAsync(FAIL_PLAYER_UPDATE);

        var handing = () => quest.GiveAsync(_player, piece, 1);

        await handing.Should().ThrowAsync<DeadLetterException>();
        piece.Count.Should().Be(1);
        (quest.State.GetFlag("got"), quest.State.GetFlag("part"), quest.State.GetFlag("wait")).Should().Be((0, 0, 0), "the flags are back as they were");
        _player.Inventory.Items.Should().Contain(i => ReferenceEquals(i, piece), "the unit was refused: the piece is still his");
        (await SavedQuestsAsync()).Should().NotContain(q => q.Flags.Any(f => f.Key == "part" || f.Key == "got"), "no flag of the refused unit reached the database");
    }

    [Fact]
    public async Task AStone_RefusedByTheDatabase_GivesNoBoxAndNoBonusAsync()
    {
        var quest = NewBiologist();
        quest.State.SetFlag("part", 1);
        var stone = await BagAsync(BIO_STONE);
        await FailOnAsync(FAIL_PLAYER_UPDATE);

        var handing = () => quest.GiveAsync(_player, stone, 1);

        await handing.Should().ThrowAsync<DeadLetterException>();
        _player.Inventory.Items.Should().Contain(i => ReferenceEquals(i, stone));
        _player.Inventory.Items.Should().NotContain(i => i.ItemId == BIO_BOX, "no box");
        (quest.State.GetFlag("step"), quest.State.GetFlag("part")).Should().Be((1, 1), "the step is back as it was");
        (await SavedQuestsAsync()).Should().NotContain(q => q.Flags.Any(f => f.Key == "step" && f.Value == 2), "the step did not move in the database");
    }

    [Fact]
    public async Task AStone_WithNoRoomForTheBox_IsKept_AndTheStepStaysAsync()
    {
        var quest = NewBiologist();
        quest.State.SetFlag("part", 1);
        var stone = await BagAsync(BIO_STONE);
        var filler = new ItemInstance { ItemId = VNUM, Count = 1 };
        while (_player.Bag.TryPlaceFirstFree(filler)) filler = new ItemInstance { ItemId = VNUM, Count = 1 };

        await quest.GiveAsync(_player, stone, 1);

        _player.Inventory.Items.Should().Contain(i => ReferenceEquals(i, stone), "the stone stays: no room for the box");
        (quest.State.GetFlag("step"), quest.State.GetFlag("part")).Should().Be((1, 1));
    }
}

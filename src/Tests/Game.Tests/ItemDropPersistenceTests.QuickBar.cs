using AwesomeAssertions;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.Game.Persistence.Entities;
using Xunit;

namespace Game.Tests;

/// <summary>The shortcut bar takes only what exists: an item of a cell of the bag, a known skill, an emotion</summary>
public partial class ItemDropPersistenceTests
{
    public static TheoryData<byte, byte, bool> Shortcuts() => new()
    {
        { 1, 0, true }, { 1, 179, true }, { 1, 180, false }, { 1, 255, false }, // the bag has 180 cells
        { 2, 1, true }, { 2, 121, true }, { 2, 0, false }, { 2, 250, false },
        { 3, 1, true }, { 3, 18, true }, { 3, 51, true }, { 3, 53, true },
        { 3, 0, false }, { 3, 19, false }, { 3, 50, false }, { 3, 54, false },
        { 0, 1, false }, { 4, 1, false }, { 8, 1, false },
    };

    [Theory]
    [MemberData(nameof(Shortcuts))]
    public async Task QuickBar_Add_TakesOnlyWhatExists(byte type, byte position, bool exists)
    {
        await _player.QuickSlotBar.LoadAsync();
        _player.QuickSlotBar.Add(0, new QuickSlotData { Type = 1, Position = 3 });
        _connection.ClearReceivedCalls();

        _player.QuickSlotBar.Add(0, new QuickSlotData { Type = type, Position = position });

        _player.QuickSlotBar.Slots[0].Should().BeEquivalentTo(exists
            ? new QuickSlotData { Type = type, Position = position }
            : new QuickSlotData { Type = 1, Position = 3 }, "what does not exist changes nothing");
        _connection.ReceivedCalls().Count().Should().Be(exists ? 1 : 0, "and has no answer");
    }

    [Fact]
    public void QuickBar_SwapAndRemove_OutsideTheEightPlaces_DoNothing()
    {
        _connection.ClearReceivedCalls();

        _player.QuickSlotBar.Swap(0, 8);
        _player.QuickSlotBar.Swap(255, 0);
        _player.QuickSlotBar.Remove(8);
        _player.QuickSlotBar.Add(8, new QuickSlotData { Type = 1, Position = 3 });

        _connection.ReceivedCalls().Should().BeEmpty();
        _player.QuickSlotBar.Slots.Should().AllSatisfy(s => s.Should().BeNull());
    }

    [Fact]
    public async Task QuickBar_ASavedShortcutToNothing_IsDroppedAtTheLoad()
    {
        var ct = TestContext.Current.CancellationToken;
        _db.PlayerQuickSlots.AddRange(
            new PlayerQuickSlot { PlayerId = PLAYER_ID, Slot = 0, Type = 1, Value = 200 },
            new PlayerQuickSlot { PlayerId = PLAYER_ID, Slot = 1, Type = 9, Value = 1 },
            new PlayerQuickSlot { PlayerId = PLAYER_ID, Slot = 2, Type = 3, Value = 52 },
            new PlayerQuickSlot { PlayerId = PLAYER_ID, Slot = 200, Type = 1, Value = 1 });
        await _db.SaveChangesAsync(ct);

        await _player.QuickSlotBar.LoadAsync();

        _player.QuickSlotBar.Slots[0].Should().BeNull();
        _player.QuickSlotBar.Slots[1].Should().BeNull();
        _player.QuickSlotBar.Slots[2].Should().BeEquivalentTo(new QuickSlotData { Type = 3, Position = 52 });
    }
}

using AwesomeAssertions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.API.Core.Timekeeping;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.PlayerUtils;
using Xunit;

namespace Game.Tests;

/// <summary>The shortcut bar takes only what exists: an item of a cell of the bag, a known skill, an emotion number</summary>
public partial class ItemDropPersistenceTests
{
    public static TheoryData<byte, byte, bool> Shortcuts() => new()
    {
        { 1, 0, true }, { 1, 179, true }, { 1, 180, false }, { 1, 255, false }, // the bag has 180 cells
        { 2, 1, true }, { 2, 121, true }, { 2, 0, false }, { 2, 250, false }, { 2, 255, false }, // 255 is the end of the list, no skill
        { 3, 1, true }, { 3, 19, true }, { 3, 54, true }, { 3, 255, true }, { 3, 0, false }, // the server never acts on an emotion's number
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
        _connection.ReceivedCalls().Should().ContainSingle("the answer is what the bar holds there, taken or not");
    }

    [Fact]
    public void QuickBar_AChange_OutsideTheFourPages_ChangesNothing()
    {
        _player.QuickSlotBar.Swap(0, 32);
        _player.QuickSlotBar.Swap(255, 0);
        _player.QuickSlotBar.Remove(32);
        _player.QuickSlotBar.Add(32, new QuickSlotData { Type = 1, Position = 3 });

        _player.QuickSlotBar.Slots.Should().AllSatisfy(s => s.Should().BeNull());
    }

    [Fact]
    public async Task QuickBar_TheLaterPages_AreSwappedSavedLoadedAndClearedAsTheFirst()
    {
        await _player.QuickSlotBar.LoadAsync();
        _player.QuickSlotBar.Add(31, new QuickSlotData { Type = 1, Position = 3 });
        _player.QuickSlotBar.Add(9, new QuickSlotData { Type = 3, Position = 5 });
        _player.QuickSlotBar.Swap(9, 16);
        await _player.QuickSlotBar.PersistAsync();
        await _player.QuickSlotBar.LoadAsync();

        _player.QuickSlotBar.Slots.Select((slot, place) => (slot, place)).Where(x => x.slot is not null)
            .Select(x => x.place).Should().Equal(16, 31);

        ((QuickSlotBar)_player.QuickSlotBar).ClearItemAt(3);
        _player.QuickSlotBar.Remove(16);

        _player.QuickSlotBar.Slots.Should().AllSatisfy(s => s.Should().BeNull());
    }

    [Fact]
    public async Task QuickBar_TwoItemsThatChangeCells_KeepBothShortcuts()
    {
        await _player.QuickSlotBar.LoadAsync();
        _player.QuickSlotBar.Add(0, new QuickSlotData { Type = 1, Position = 3 });
        _player.QuickSlotBar.Add(1, new QuickSlotData { Type = 1, Position = 4 });

        ((QuickSlotBar)_player.QuickSlotBar).Follow(cell => (ushort)(cell == 3 ? 4 : 3));

        _player.QuickSlotBar.Slots[0].Should().BeEquivalentTo(new QuickSlotData { Type = 1, Position = 4 });
        _player.QuickSlotBar.Slots[1].Should().BeEquivalentTo(new QuickSlotData { Type = 1, Position = 3 });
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

    /// <summary>The tick's side of the bag's notice: a lost one is silent in the game, the shortcut just stays behind</summary>
    [Fact]
    public async Task QuickBar_TheTickLooks_OnlyAfterAWrite_AndAgainAfterASealOrABusyItemAsync()
    {
        _player.Map = Substitute.For<IMap>();
        await _player.QuickSlotBar.LoadAsync();
        var bag = (Inventory)_player.Inventory;
        var told = bag.Written;
        var other = await GiveStackAsync(1);
        void Update() => _player.Update(new TickContext(_clock, TimeSpan.FromMilliseconds(40), _clock.Now));
        async Task<ItemInstance> ShortcutAsync()
        {
            var item = await GiveStackAsync(1);
            _player.QuickSlotBar.Add(0, new QuickSlotData { Type = QuickSlotBar.ItemType, Position = (byte)item.Position });
            Update();
            return item;
        }

        void RemoveUntold(ItemInstance item)
        {
            bag.Written = null;
            bag.RemoveItem(item);
            bag.Written = told;
        }

        RemoveUntold(await ShortcutAsync());
        Update();
        _player.QuickSlotBar.Slots[0].Should().NotBeNull("a quiet tick does not look at the bag");

        bag.RemoveItem(other);
        Update();
        _player.QuickSlotBar.Slots[0].Should().BeNull("a write is looked at in the next tick");

        other = await GiveStackAsync(1);
        RemoveUntold(await ShortcutAsync());
        Update();
        _player.QuickSlotBar.Slots[0].Should().NotBeNull("one write, one look");

        var gone = await ShortcutAsync();
        bag.Mark(other);
        bag.RemoveItem(gone);
        Update();
        _player.QuickSlotBar.Slots[0].Should().NotBeNull("not while an item is busy");
        bag.Unmark(other);
        Update();
        _player.QuickSlotBar.Slots[0].Should().BeNull("the end of the busy item asks for the look again");

        gone = await ShortcutAsync();
        bag.Sealed = true;
        bag.RemoveItem(gone);
        Update();
        _player.QuickSlotBar.Slots[0].Should().NotBeNull("not while the bag is sealed");
        bag.Sealed = false;
        Update();
        _player.QuickSlotBar.Slots[0].Should().BeNull("the unseal asks for the look again");
    }
}

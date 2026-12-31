using AwesomeAssertions;
using Pallasite.API.Core.Models;
using Pallasite.Game.Persistence;
using Xunit;

#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)

namespace Game.Tests;

/// <summary>The horse's name: a new name and its sugar are one unit, so a database that refuses it leaves the sugar and the old name</summary>
public partial class ItemDropPersistenceTests
{
    [Fact]
    public async Task NameHorse_DatabaseRefuses_TheSugarIsBack_AndTheOldNameAndItsDateAreKeptAsync()
    {
        var oldUntil = new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        _player.GiveHorse(25);
        (_player.Player.HorseName, _player.Player.HorseNameUntil) = ("Old", oldUntil);
        var sugar = new ItemInstance { ItemId = _player.HorseOptions.NameItem, Count = 2 };
        (await _player.Inventory.PlaceItemAsync(sugar)).Should().BeTrue();
        await Queue.FlushAsync();
        await FailOnAsync("UPDATE Items");

        (await _player.NameHorseAsync("New")).Should().Be(Pallasite.Game.Texts.Horse.NameNotSaved);

        sugar.Count.Should().Be(2, "the sugar is back");
        _player.Player.HorseName.Should().Be("Old");
        _player.Player.HorseNameUntil.Should().Be(oldUntil);
    }

    // ---- the Undo of a grant: the hook's change in memory goes back exactly when the unit is known not to be written

    private async Task<(Pallasite.Game.World.Entities.PlayerEntity.Granted? Granted, int Undone, Exception? Error)> GrantWithUndoAsync(Action? inUnit = null)
    {
        var sugar = new ItemInstance { ItemId = VNUM, Count = 3 };
        (await _player.Inventory.PlaceItemAsync(sugar)).Should().BeTrue();
        await Queue.FlushAsync();
        return await RunAsync(sugar, inUnit);
    }

    private async Task<(Pallasite.Game.World.Entities.PlayerEntity.Granted? Granted, int Undone, Exception? Error)> RunAsync(ItemInstance sugar, Action? inUnit, bool undoThrows = false)
    {
        var undone = 0;
        try
        {
            var granted = await _player.GrantAsync(new Pallasite.Game.World.Entities.PlayerEntity.Grant([], Spend: sugar, InUnit: inUnit, Undo: () =>
            {
                undone++;
                if (undoThrows) throw new InvalidOperationException("the undo failed");
            }));
            return (granted, undone, null);
        }
        catch (Exception e)
        {
            return (null, undone, e);
        }
    }

    [Fact]
    public async Task Grant_Done_DoesNotRunTheUndoAsync()
    {
        var (granted, undone, error) = await GrantWithUndoAsync();
        error.Should().BeNull();
        granted!.Value.Done.Should().BeTrue();
        undone.Should().Be(0);
    }

    [Fact]
    public async Task Grant_Refused_RunsTheUndoOnceAsync()
    {
        await FailOnAsync("UPDATE Items");
        var (_, undone, error) = await GrantWithUndoAsync();
        error.Should().BeOfType<DeadLetterException>();
        undone.Should().Be(1);
    }

    [Fact]
    public async Task Grant_TheHookFailsBeforeTheCommit_RunsTheUndoOnceAsync()
    {
        var (_, undone, error) = await GrantWithUndoAsync(() => throw new InvalidOperationException("the hook failed"));
        error.Should().BeOfType<InvalidOperationException>();
        undone.Should().Be(1);
    }

    [Fact]
    public async Task Grant_UnknownOutcome_DoesNotRunTheUndoAsync()
    {
        var sugar = new ItemInstance { ItemId = VNUM, Count = 3 };
        (await _player.Inventory.PlaceItemAsync(sugar)).Should().BeTrue();
        await Queue.FlushAsync();
        LoseTheNextCommit();
        var (_, undone, error) = await RunAsync(sugar, null);
        error.Should().BeOfType<Pallasite.Game.Persistence.WriteOutcomeUnknownException>();
        undone.Should().Be(0, "the row may be stored: nothing is put back");
    }

    [Fact]
    public async Task Grant_RefusedAndTheUndoThrows_StillPutsTheItemBack_AndTheRefusalGoesOnAsync()
    {
        var sugar = new ItemInstance { ItemId = VNUM, Count = 3 };
        (await _player.Inventory.PlaceItemAsync(sugar)).Should().BeTrue();
        await Queue.FlushAsync();
        await FailOnAsync("UPDATE Items");
        var (_, undone, error) = await RunAsync(sugar, null, undoThrows: true);
        error.Should().BeOfType<DeadLetterException>("the refusal is not hidden by the failed undo");
        undone.Should().Be(1);
        sugar.Count.Should().Be(3, "the grant's own restorations come before the undo");
    }
}

using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Fishing;
using Pallasite.Game.Persistence;
using Xunit;

namespace Game.Tests;

/// <summary>Fishing (docs/design/items/fishing.md) with a real queue: the catch and the bait are one unit, and a unit the database refuses leaves the rod as it was</summary>
public partial class ItemDropPersistenceTests
{
    private const uint ROD_ITEM = 27401, BAIT_ITEM = 27410, FISH_ITEM = 27420;

    private async Task<(FishingService Service, ItemInstance Rod, FishingSession Session)> AnglerAsync(int bait = 10)
    {
        var service = new FishingService(NullLogger<FishingService>.Instance, Options.Create(new GameOptions()), Substitute.For<IFileProvider>(), _itemManager, _events);
        FishingFile.TryParse($$"""
            { "rods": [ {{ROD_ITEM}}, 27402 ], "baits": [ { "item": {{BAIT_ITEM}}, "strength": 10 } ],
              "fish": [ { "id": "perch", "item": {{FISH_ITEM}}, "difficulty": 5, "timing": "always" } ], "places": [] }
            """, out var file, out var error).Should().BeTrue(error);
        service.Set(file);
        _itemManager.GetItem(ROD_ITEM).Returns(new ItemData { Id = ROD_ITEM, Size = 1, Type = (byte)EItemType.ROD, WearFlags = (uint)EWearFlags.WEAPON, Values = [0, 0, 0, 0, 0, 0] });
        var rod = new ItemInstance { ItemId = ROD_ITEM, Count = 1 };
        (await _player.Inventory.PlaceItemAsync(rod)).Should().BeTrue();
        await Queue.FlushAsync();
        _player.Bag.RemoveItem(rod);
        rod.Window = WindowType.INVENTORY;
        rod.Position = (uint)(_player.Inventory.Size + (int)EquipmentSlot.WEAPON);
        _player.Inventory.EquipmentWindow.SetItem(rod, (ushort)rod.Position).Should().BeTrue();
        rod.Sockets[FishingService.BaitSocket] = bait;
        var session = new FishingSession
        {
            Rod = rod, RodNumber = 1, Fish = file.FishById("perch"), Draw = new CastDraw(TimeSpan.FromSeconds(1), 0, 0, 0, 0, 1, 1), CastAt = 0, Rotation = 0,
            At = (_player.PositionX, _player.PositionY),
        };
        return (service, rod, session);
    }

    [Fact]
    public async Task Catch_GivesTheFishAndTakesTheBait_InOneOperation()
    {
        var (service, rod, session) = await AnglerAsync();
        _player.Fishing = session;
        await ClearLogAsync();

        await service.CatchAsync(_player, session);

        _player.Inventory.Items.Should().ContainSingle(i => i.ItemId == FISH_ITEM);
        rod.Sockets[FishingService.BaitSocket].Should().Be(0);
        _player.Fishing.Should().BeNull();
        await Queue.FlushAsync();
        var (lines, _) = await LogAsync();
        lines.Should().OnlyContain(l => l.Reason == R(MoveReason.Fished));
        lines.Select(l => l.OperationId).Distinct().Should().ContainSingle();
    }

    [Fact]
    public async Task Catch_RefusedByTheDatabase_LeavesTheRodAsItWas()
    {
        var (service, rod, session) = await AnglerAsync();
        _player.Fishing = session;
        await FailOnAsync(FAIL_INSERT);

        var catching = () => service.CatchAsync(_player, session);

        await catching.Should().ThrowAsync<DeadLetterException>();
        rod.Sockets[FishingService.BaitSocket].Should().Be(10, "the unit was refused: the bait is on the rod");
        _player.Inventory.Items.Should().NotContain(i => i.ItemId == FISH_ITEM);
    }

    [Fact]
    public async Task ABait_RefusedByTheDatabase_LeavesTheRodWithItsOldStrength()
    {
        var (service, rod, _) = await AnglerAsync(bait: 0);
        var bait = new ItemInstance { ItemId = BAIT_ITEM, Count = 3 };
        (await _player.Inventory.PlaceItemAsync(bait)).Should().BeTrue();
        await Queue.FlushAsync();
        await FailOnAsync(FAIL_UPDATE);

        var using_ = () => service.UseBaitAsync(_player, bait, rod);

        await using_.Should().ThrowAsync<DeadLetterException>();
        rod.Sockets[FishingService.BaitSocket].Should().Be(0);
        bait.Count.Should().Be(3);
    }

    [Fact]
    public async Task Catch_WithNoRoomInTheBag_LosesTheFishAndTheBait_AndTellsWhy()
    {
        var (service, rod, session) = await AnglerAsync();
        _player.Fishing = session;
        var filler = new ItemInstance { ItemId = VNUM, Count = 1 };
        while (_player.Bag.TryPlaceFirstFree(filler)) filler = new ItemInstance { ItemId = VNUM, Count = 1 };

        await service.CatchAsync(_player, session);

        _player.Inventory.Items.Should().NotContain(i => i.ItemId == FISH_ITEM);
        rod.Sockets[FishingService.BaitSocket].Should().Be(0);
        _player.Fishing.Should().BeNull();
    }

    private FishingService MarbleService(string extra = "")
    {
        var service = new FishingService(NullLogger<FishingService>.Instance, Options.Create(new GameOptions()), Substitute.For<IFileProvider>(), _itemManager, _events);
        FishingFile.TryParse($$"""{ "marbles": [ { "item": {{MARBLE_ITEM}}, "minutes": 20 } ] {{extra}} }""", out var file, out var error).Should().BeTrue(error);
        service.Set(file);
        return service;
    }

    private const uint MARBLE_ITEM = 27430;

    [Fact]
    public async Task AMarble_RefusedByTheDatabase_GivesTheItemBack_AndLeavesNoAffect()
    {
        var service = MarbleService();
        var marble = new ItemInstance { ItemId = MARBLE_ITEM, Count = 1 };
        (await _player.Inventory.PlaceItemAsync(marble)).Should().BeTrue();
        await Queue.FlushAsync();
        await FailOnAsync(FAIL_DELETE);

        try
        {
            await service.TryUseAsync(_player, marble);
        }
        catch (DeadLetterException)
        {
            // the unit is refused: either way the item and the affect are what is checked
        }

        _player.HasAffect(FishingService.MarbleAffect).Should().BeFalse("the unit was refused: no affect");
        _player.Inventory.Items.Should().Contain(i => ReferenceEquals(i, marble) && i.Count == 1, "the item is back");
    }

    [Fact]
    public async Task AMarble_WhoseUserLeftTheGameBeforeTheUnitEnded_HasItsAffectWrittenWithTheItemSpentAsync()
    {
        var service = MarbleService();
        var marble = new ItemInstance { ItemId = MARBLE_ITEM, Count = 1 };
        (await _player.Inventory.PlaceItemAsync(marble)).Should().BeTrue();
        await Queue.FlushAsync();
        var use = service.TryUseAsync(_player, marble); // it waits for its write unit
        _player.LeftTheGame = true;                       // and he leaves meanwhile
        await use;
        await Queue.FlushAsync();

        _db.ChangeTracker.Clear();
        (await _db.Items.AsNoTracking().AnyAsync(x => x.PlayerId == _player.Player.Id && x.ItemId == MARBLE_ITEM, TestContext.Current.CancellationToken))
            .Should().BeFalse("the Marble is spent");
        (await _db.PlayerAffects.AsNoTracking().AnyAsync(x => x.PlayerId == _player.Player.Id && x.Type == FishingService.MarbleAffect, TestContext.Current.CancellationToken))
            .Should().BeTrue("and the affect is written with it: he never pays for nothing");
    }

    [Fact]
    public async Task AMarble_RefusedByTheDatabase_PutsBackTheMarbleAffectHeHadBeforeAsync()
    {
        var service = MarbleService();
        _player.AddAffect(FishingService.MarbleAffect, EApplyType.NONE, 0, 0, 600, 0, evenIfZero: true);
        var marble = new ItemInstance { ItemId = MARBLE_ITEM, Count = 1 };
        (await _player.Inventory.PlaceItemAsync(marble)).Should().BeTrue();
        await Queue.FlushAsync();
        await FailOnAsync(FAIL_DELETE);

        try
        {
            await service.TryUseAsync(_player, marble);
        }
        catch (DeadLetterException)
        {
            // the unit is refused
        }

        _player.AffectSecondsLeft(FishingService.MarbleAffect, EApplyType.NONE).Should().BeInRange(1, 600, "the one he had is back, not the new one of 1200 s");
    }

    [Fact]
    public async Task AMarble_RefusedAfterItsUserLeft_LeavesTheEarlierOneSavedWithItsTimeLeftAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var service = MarbleService();
        _player.AddAffect(FishingService.MarbleAffect, EApplyType.NONE, 0, 0, 600, 0, evenIfZero: true);
        var marble = new ItemInstance { ItemId = MARBLE_ITEM, Count = 1 };
        (await _player.Inventory.PlaceItemAsync(marble)).Should().BeTrue();
        await Queue.FlushAsync();
        // the row as an older save left it: more time than he has now
        await _db.PlayerAffects.Where(x => x.PlayerId == _player.Player.Id && x.Type == FishingService.MarbleAffect)
            .ExecuteUpdateAsync(x => x.SetProperty(a => a.Duration, 1000), ct);
        await FailOnAsync(FAIL_DELETE);

        var use = service.TryUseAsync(_player, marble);
        _player.LeftTheGame = true;
        try
        {
            await use;
        }
        catch (DeadLetterException)
        {
            // the unit is refused
        }

        await Queue.FlushAsync();
        _db.ChangeTracker.Clear();
        (await _db.PlayerAffects.AsNoTracking().SingleAsync(x => x.PlayerId == _player.Player.Id && x.Type == FishingService.MarbleAffect, ct))
            .Duration.Should().BeInRange(1, 600, "the one he had, with the time it had left");
    }

    [Fact]
    public async Task AMarble_WhoseUnitIsDone_PutsTheAffectOn()
    {
        var service = MarbleService();
        var marble = new ItemInstance { ItemId = MARBLE_ITEM, Count = 1 };
        (await _player.Inventory.PlaceItemAsync(marble)).Should().BeTrue();
        await Queue.FlushAsync();

        await service.TryUseAsync(_player, marble);

        _player.HasAffect(FishingService.MarbleAffect).Should().BeTrue();
        _player.Inventory.Items.Should().NotContain(i => ReferenceEquals(i, marble));
    }

    [Fact]
    public void AGrilledItemThatStacksToLess_ThanItsFish_StopsTheStart()
    {
        const uint fish = FISH_ITEM, grilled = 27421;
        _itemManager.GetItem(fish).Returns(new ItemData { Id = fish, Size = 1, Flags = Pallasite.Game.PlayerUtils.Inventory.StackableFlag });
        _itemManager.GetItem(grilled).Returns(new ItemData { Id = grilled, Size = 1 });
        var service = MarbleService($$""", "grill": [ { "from": {{fish}}, "to": {{grilled}} } ]""");
        _itemManager.GetItem(MARBLE_ITEM).Returns(new ItemData { Id = MARBLE_ITEM, Size = 1 });

        var start = () => service.Validate(Substitute.For<Pallasite.API.Game.World.IWorld>());

        start.Should().Throw<Pallasite.Game.FatalLoadException>().WithMessage($"*{grilled}*stacks*");
    }
}

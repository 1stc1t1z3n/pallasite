using AwesomeAssertions;
using CsCheck;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Packets.Exchange;
using Game.Tests.Extensions;
using Pallasite.API.Game.World;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Tests;
using Xunit;

#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)

namespace Game.Tests;

/// <summary>
/// The movement log (docs/design/items/item-history.md): one test per flow that moves an item or yang, each checking
/// the reason, who gave and who got, the operation that joins the lines, and that no line has no reason.
/// </summary>
public partial class ItemDropPersistenceTests
{
    private async Task ClearLogAsync()
    {
        await Queue.FlushAsync();
        await _db.ItemMovements.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        await _db.YangMovements.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        // the seeded character has yang in the database that the entity in memory does not: the same from here on
        await _db.Players.Where(x => x.Id == PLAYER_ID).ExecuteUpdateAsync(
            x => x.SetProperty(p => p.Gold, _player.Player.Gold), TestContext.Current.CancellationToken);
    }

    /// <summary>The log as it is now; every line has a reason (a flow that did not say why would write a 0)</summary>
    private async Task<(ItemMovement[] Items, YangMovement[] Yang)> LogAsync()
    {
        await Queue.FlushAsync();
        var items = await _db.ItemMovements.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync(TestContext.Current.CancellationToken);
        var yang = await _db.YangMovements.AsNoTracking().OrderBy(x => x.Id).ToArrayAsync(TestContext.Current.CancellationToken);
        items.Should().OnlyContain(x => x.Reason != (short)MoveReason.Unspecified, "every item movement has a reason");
        yang.Should().OnlyContain(x => x.Reason != (short)MoveReason.Unspecified, "every yang movement has a reason");
        return (items, yang);
    }

    private static short R(MoveReason reason) => (short)reason;

    [Fact]
    public async Task Drop_ThenPickupByAnother_TheTrailOfTheItemHasBothStepsAsync()
    {
        var item = await GiveStackAsync(5);
        await AddPlayerRowAsync(OTHER_PLAYER, "Other");
        var map = Substitute.For<IMap>();
        _player.Map = map;
        using var other = OtherPlayer(OTHER_PLAYER, "Other", NewMap());
        await ClearLogAsync();

        await _player.DropItemAsync(item, 5);
        await other.PickupAsync(Ground(item, 5));

        var (lines, _) = await LogAsync();
        lines.Select(x => (x.Reason, x.ItemId, x.FromPlayerId, x.ToPlayerId, x.Count)).Should().Equal(
            (R(MoveReason.Dropped), item.Id, (uint?)PLAYER_ID, (uint?)null, 5),
            (R(MoveReason.PickedUp), item.Id, (uint?)null, (uint?)OTHER_PLAYER, 5));
        using var scope = _services.CreateScope();
        var trail = await scope.ServiceProvider.GetRequiredService<IMovementRepository>().GetItemTrailAsync(item.Id,
            token: TestContext.Current.CancellationToken);
        trail.Select(x => x.Id).Should().Equal(lines.Select(x => x.Id));
    }

    /// <summary>
    /// A member of the owner's party picks an owned item up: the log says it came to the owner (from the ground, picked up). The log has
    /// no column for who bent down for it: only the player it came to is recorded.
    /// </summary>
    [Fact]
    public async Task AnItemHandedToItsOwner_IsLoggedAsPickedUpByTheOwner()
    {
        var item = await GiveStackAsync(5);
        await AddPlayerRowAsync(OTHER_PLAYER, "Other");
        var map = NewMap();
        _player.Map = map;
        using var owner = OtherPlayer(OTHER_PLAYER, "Other", map);
        var party = new Pallasite.API.Game.Party.PartyData
        {
            LeaderId = PLAYER_ID, Members = [new Pallasite.API.Game.Party.PartyMember(PLAYER_ID, _player.Name), new Pallasite.API.Game.Party.PartyMember(OTHER_PLAYER, owner.Name)],
        };
        _player.SetParty(party);
        owner.SetParty(party);
        _world.GetPlayer(owner.Name).Returns(owner);
        await _player.DropItemAsync(item, 5);
        await ClearLogAsync();

        await _player.PickupAsync(Ground(item, 5, owner: owner.Name));

        var (lines, _) = await LogAsync();
        lines.Select(x => (x.Reason, x.FromPlayerId, x.ToPlayerId, x.Count)).Should().Equal(
            (R(MoveReason.PickedUp), (uint?)null, (uint?)OTHER_PLAYER, 5));
        owner.Inventory.Items.Should().ContainSingle();
        _player.Inventory.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task PartialDrop_IsTheCountThatLeftAsync()
    {
        var item = await GiveStackAsync(5);
        _player.Map = NewMap();
        await ClearLogAsync();

        await _player.DropItemAsync(item, 2);

        var (lines, _) = await LogAsync();
        var line = lines.Should().ContainSingle().Subject;
        (line.Reason, line.ItemId, line.FromPlayerId, line.ToPlayerId, line.Count)
            .Should().Be((R(MoveReason.Dropped), item.Id, (uint?)PLAYER_ID, (uint?)null, 2));
    }

    [Fact]
    public async Task PartialDrop_ThePartPickedUpByAnotherPointsToTheStackItCameFromAsync()
    {
        var item = await GiveStackAsync(5);
        await AddPlayerRowAsync(OTHER_PLAYER, "Other");
        var map = NewMap();
        _player.Map = map;
        using var other = OtherPlayer(OTHER_PLAYER, "Other", map);
        await ClearLogAsync();

        await _player.DropItemAsync(item, 2);
        Tick(map, TimeSpan.Zero);
        var onGround = GroundItems(map).Should().ContainSingle().Subject;
        await other.PickupAsync(onGround);

        var (lines, _) = await LogAsync();
        lines.Select(x => (x.Reason, x.ItemId == item.Id, x.ToPlayerId, x.Count, x.RelatedItemId)).Should().Equal(
            (R(MoveReason.Dropped), true, (uint?)null, 2, (Guid?)null),
            (R(MoveReason.PickedUp), false, (uint?)OTHER_PLAYER, 2, (Guid?)item.Id));
    }

    [Fact]
    public async Task ShopBuy_ItemAndYangShareAnOperationAsync()
    {
        var (shop, _) = OpenShopAtNpc();
        _player.SetPoint(EPoint.GOLD, 100);
        await ClearLogAsync();

        await shop.BuyAsync(_player, 0, 1);

        var (items, yang) = await LogAsync();
        var bought = items.Should().ContainSingle().Subject;
        (bought.Reason, bought.FromPlayerId, bought.ToPlayerId, bought.Vnum).Should()
            .Be((R(MoveReason.ShopBought), (uint?)null, (uint?)PLAYER_ID, VNUM));
        var paid = yang.Should().ContainSingle().Subject;
        (paid.Reason, paid.PlayerId, paid.Delta, paid.BalanceAfter).Should()
            .Be((R(MoveReason.ShopBought), PLAYER_ID, -10L, 90L));
        paid.OperationId.Should().Be(bought.OperationId).And.NotBe(Guid.Empty);
    }

    [Fact]
    public async Task ShopSell_ItemAndYangShareAnOperationAsync()
    {
        _itemManager.GetItem(SELLABLE).Returns(new ItemData { Id = SELLABLE, Size = 1, SellPrice = 1_000_000 });
        var item = await HeldItemAsync(SELLABLE);
        var (shop, _) = OpenShopAtNpc();
        await ClearLogAsync();
        var before = _player.GetPoint(EPoint.GOLD);

        await shop.SellAsync(_player, (byte)item.Position);

        var (items, yang) = await LogAsync();
        var sold = items.Should().ContainSingle().Subject;
        (sold.Reason, sold.ItemId, sold.FromPlayerId, sold.ToPlayerId).Should()
            .Be((R(MoveReason.ShopSold), item.Id, (uint?)PLAYER_ID, (uint?)null));
        var paid = yang.Should().ContainSingle().Subject;
        (paid.Reason, paid.Delta).Should().Be((R(MoveReason.ShopSold), (long)(_player.GetPoint(EPoint.GOLD) - before)));
        paid.Delta.Should().BePositive();
        paid.OperationId.Should().Be(sold.OperationId);
    }

    [Fact]
    public async Task Trade_ItemsAndYangOfBothSidesShareOneOperationAsync()
    {
        await GetReadyToTradeAsync(1_000, 500);
        var mine = await HoldAsync(_player, WEAPON_A);
        var theirs = await HoldAsync(_other, WEAPON_B);
        await ClearLogAsync();
        await StartTradeAsync();
        await OfferAsync(_player, mine, 0);
        await OfferAsync(_other, theirs, 0);
        await SendAsync(_player, ExchangeAction.GoldAdd, 300);
        await SendAsync(_other, ExchangeAction.GoldAdd, 50);

        await BothAcceptAsync();

        var (items, yang) = await LogAsync();
        items.Select(x => (x.Reason, x.ItemId, x.FromPlayerId, x.ToPlayerId)).Should().BeEquivalentTo(
        [
            (R(MoveReason.Trade), mine.Id, (uint?)PLAYER_ID, (uint?)SECOND_PLAYER),
            (R(MoveReason.Trade), theirs.Id, (uint?)SECOND_PLAYER, (uint?)PLAYER_ID),
        ]);
        yang.Select(x => (x.PlayerId, x.Delta, x.BalanceAfter)).Should().BeEquivalentTo(
        [
            (PLAYER_ID, -250L, 750L),
            (SECOND_PLAYER, 250L, 750L),
        ]);
        items.Select(x => x.OperationId).Concat(yang.Select(x => x.OperationId)).Distinct().Should().ContainSingle()
            .Which.Should().NotBe(Guid.Empty);
    }

    [Fact]
    public async Task Upgrade_StoneAndTargetAreOneOperationAsync()
    {
        var target = await GiveAsync(WEAPON_A);
        var stone = await GiveAsync(STONE);
        await ClearLogAsync();

        await _player.InsertStoneAsync(stone, target, 0);

        var (items, _) = await LogAsync();
        items.Should().OnlyContain(x => x.Reason == R(MoveReason.UpgradeSuccess));
        items.Should().Contain(x => x.ItemId == stone.Id && x.FromPlayerId == PLAYER_ID && x.ToPlayerId == null,
            "the stone is used up");
        items.Should().Contain(x => x.ItemId == target.Id && x.FromPlayerId == PLAYER_ID && x.ToPlayerId == PLAYER_ID,
            "the weapon stays with its owner, improved");
        items.Select(x => x.OperationId).Distinct().Should().ContainSingle();
    }

    [Fact]
    public async Task RefineThatDestroys_IsUpgradeFailedAsync()
    {
        var target = await GiveAsync(WEAPON_A);
        var material = await GiveAsync(STONE);
        await ClearLogAsync();

        await _player.RefineAsync([(material, 1)], target, 0, destroy: true, gold: 0);

        var (items, _) = await LogAsync();
        items.Should().OnlyContain(x => x.Reason == R(MoveReason.UpgradeFailed) && x.ToPlayerId == null);
        items.Select(x => x.ItemId).Should().BeEquivalentTo([target.Id, material.Id]);
    }

    [Fact]
    public async Task RefineThatFailsAndKeepsTheItem_IsUpgradeKeptAsync()
    {
        var target = await GiveAsync(WEAPON_A);
        var material = await GiveAsync(STONE);
        await ClearLogAsync();

        await _player.RefineAsync([(material, 1)], target, 0, destroy: false, gold: 0, failed: true);

        var (items, _) = await LogAsync();
        items.Should().OnlyContain(x => x.Reason == R(MoveReason.UpgradeKept));
        items.Select(x => x.ItemId).Should().BeEquivalentTo([material.Id], "only what was used up; the item has no line");
    }

    [Fact]
    public async Task RefineThatFailsAndLowersTheItem_IsUpgradeKeptAsync()
    {
        var target = await GiveAsync(WEAPON_B);
        var material = await GiveAsync(STONE);
        await ClearLogAsync();

        await _player.RefineAsync([(material, 1)], target, WEAPON_A, destroy: false, gold: 0, failed: true);

        var (items, _) = await LogAsync();
        items.Should().OnlyContain(x => x.Reason == R(MoveReason.UpgradeKept));
        items.Should().Contain(x => x.ItemId == target.Id && x.PreviousVnum == WEAPON_B && x.Vnum == WEAPON_A);
    }

    [Fact]
    public async Task Refine_ChangesTheVnum_TheLineHasTheOldOneAsync()
    {
        var target = await GiveAsync(WEAPON_A);
        var material = await GiveAsync(STONE);
        await ClearLogAsync();

        await _player.RefineAsync([(material, 1)], target, WEAPON_B, destroy: false, gold: 0);

        var (items, _) = await LogAsync();
        items.Should().Contain(x => x.ItemId == target.Id && x.PreviousVnum == WEAPON_A && x.Vnum == WEAPON_B &&
                                    x.Reason == R(MoveReason.UpgradeSuccess));
    }

    [Fact]
    public async Task Used_IsATotalPerPlayer_NotALinePerPotionAsync()
    {
        var stack = await GiveStackAsync(9);
        await ClearLogAsync();
        Queue.AggregateWindow = TimeSpan.FromHours(1); // nothing is written until the queue stops

        for (var i = 0; i < 3; i++) await _player.UseOneAsync(stack);
        await Queue.FlushAsync();
        (await _db.ItemMovements.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0, "the window is not over");
        await Queue.StopAsync(TestContext.Current.CancellationToken);

        var (items, _) = await LogAsync();
        var total = items.Should().ContainSingle().Subject;
        (total.Reason, total.ItemId, total.FromPlayerId, total.Count, total.Events, total.Vnum)
            .Should().Be((R(MoveReason.Used), Guid.Empty, (uint?)PLAYER_ID, 3, 3, VNUM));
    }

    /// <summary>An item with bonuses, sockets or of a kind that matters (stone, book) keeps a line with its id; only plain consumables are totals</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Used_ItemsThatMatterKeepALineWithTheirIdAsync(bool byKind)
    {
        var stack = await GiveStackAsync(3);
        if (byKind) _itemManager.GetItem(VNUM).Returns(new ItemData { Id = VNUM, Size = 1, Type = (byte)EItemType.METIN });
        else stack.Attributes[0] = new ItemAttribute(1, 5);
        await ClearLogAsync();
        Queue.AggregateWindow = TimeSpan.FromHours(1);

        await _player.UseOneAsync(stack);

        var (items, _) = await LogAsync(); // nothing waits for the window
        var line = items.Should().ContainSingle().Subject;
        (line.Reason, line.ItemId, line.FromPlayerId, line.ToPlayerId, line.Count, line.Events)
            .Should().Be((R(MoveReason.Used), stack.Id, (uint?)PLAYER_ID, (uint?)null, 1, 1));
    }

    /// <summary>Arrows shot are consumables too: one total, the last arrow included</summary>
    [Fact]
    public async Task ArrowsShot_AreATotal_TheLastOneTooAsync()
    {
        var arrows = await GiveStackAsync(2);
        await ClearLogAsync();
        Queue.AggregateWindow = TimeSpan.FromHours(1);

        _player.UseArrow(arrows);
        _player.UseArrow(arrows);
        await Queue.StopAsync(TestContext.Current.CancellationToken);

        var (items, _) = await LogAsync();
        var total = items.Should().ContainSingle().Subject;
        (total.Reason, total.Count, total.Events, total.FromPlayerId).Should()
            .Be((R(MoveReason.Used), 2, 2, (uint?)PLAYER_ID));
    }

    /// <summary>The queue dies with the item in the transaction and its line not yet written: neither is there</summary>
    [Fact]
    public async Task KilledBetweenTheItemAndItsLine_NeitherIsThereAsync()
    {
        await ClearLogAsync();
        var hold = HoldWrites("INSERT", "ItemMovements");
        var item = new ItemInstance { ItemId = VNUM, Count = 3, PlayerId = PLAYER_ID };
        using (MoveScope.Begin(MoveReason.GmCommand)) Queue.SaveItem(item, null);
        await ReachedAsync(hold);

        Queue.Dispose();
        hold.Gate.Set();
#pragma warning disable VSTHRD003 // the loop of the queue of this test
        await Task.WhenAny(Queue.Loop, Task.Delay(WaitLimit, TestContext.Current.CancellationToken));
#pragma warning restore VSTHRD003

        (await _db.Items.AsNoTracking().AnyAsync(x => x.Id == item.Id, TestContext.Current.CancellationToken)).Should().BeFalse();
        (await _db.ItemMovements.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    [Fact]
    public async Task QuestReward_AndATakenItem_AreQuestMovementsAsync()
    {
        var quest = NewRewardQuest();
        var taken = await GiveStackAsync(3);
        await ClearLogAsync();
        var before = (long)_player.Player.Gold;

        (await quest.CompleteStepAsync("open", "done", Reward(1_000, 1))).Should().Be(QuestRewardResult.Granted);
        (await _player.TakeItemAsync(taken, 3)).Should().BeTrue();

        var (items, yang) = await LogAsync();
        items.Should().OnlyContain(x => x.Reason == R(MoveReason.Quest));
        items.Should().Contain(x => x.ToPlayerId == PLAYER_ID && x.FromPlayerId == null, "the reward");
        items.Should().Contain(x => x.ItemId == taken.Id && x.FromPlayerId == PLAYER_ID && x.ToPlayerId == null, "the item taken");
        var gold = yang.Should().ContainSingle().Subject;
        (gold.Reason, gold.Delta, gold.BalanceAfter).Should().Be((R(MoveReason.Quest), 1_000L, before + 1_000));
    }

    [Fact]
    public async Task DestroyedByThePlayer_IsDestroyedAsync()
    {
        var item = await GiveAsync(WEAPON_A);
        await ClearLogAsync();

        await _player.DestroyItemAsync(item);

        var (items, _) = await LogAsync();
        var line = items.Should().ContainSingle().Subject;
        (line.Reason, line.ItemId, line.FromPlayerId, line.ToPlayerId).Should()
            .Be((R(MoveReason.Destroyed), item.Id, (uint?)PLAYER_ID, (uint?)null));
    }

    [Fact]
    public async Task ExpiredItem_IsExpiredAsync()
    {
        var map = Spawned();
        var costume = await GiveAsync(TIMED_COSTUME);
        await UseAsync(costume);
        Tick(map, TimeSpan.FromSeconds(1));
        Tick(map, TimeSpan.FromSeconds(60));
        await ClearLogAsync();
        Tick(map, TimeSpan.FromSeconds(1));
        await ExpiryAsync();

        var (items, _) = await LogAsync();
        var line = items.Should().ContainSingle().Subject;
        (line.Reason, line.ItemId, line.FromPlayerId, line.ToPlayerId).Should()
            .Be((R(MoveReason.Expired), costume.Id, (uint?)PLAYER_ID, (uint?)null));
    }

    [Fact]
    public async Task GoldDropped_ThenPickedUp_AreYangMovementsAsync()
    {
        _player.Map = NewMap();
        _player.SetPoint(EPoint.GOLD, 1_000);
        await ClearLogAsync();

        await _player.DropGoldAsync(300);
        await _player.PickupAsync(Ground(new ItemInstance { ItemId = 1 }, 300));

        var (_, yang) = await LogAsync();
        yang.Select(x => (x.Reason, x.Delta, x.BalanceAfter)).Should().Equal(
            (R(MoveReason.YangDropped), -300L, 700L),
            (R(MoveReason.YangPickedUp), 300L, 1_000L));
    }

    [Fact]
    public async Task DeletedCharacter_LeavesTheTrailOfItsItemsAndYangAsync()
    {
        await AddPlayerRowAsync(OTHER_PLAYER, "Doomed");
        var item = new ItemInstance { ItemId = VNUM, Count = 4, PlayerId = OTHER_PLAYER };
        using (MoveScope.Begin(MoveReason.GmCommand)) Queue.SaveItem(item, null);
        await _db.Players.Where(x => x.Id == OTHER_PLAYER)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.Gold, 777u), TestContext.Current.CancellationToken);
        await ClearLogAsync();

        using (var scope = _services.CreateScope())
        {
            var players = scope.ServiceProvider.GetRequiredService<IDbPlayerRepository>();
            (await players.DeletePlayerAsync(new PlayerData { Id = OTHER_PLAYER })).Should().BeTrue();
        }

        var (items, yang) = await LogAsync();
        var line = items.Should().ContainSingle().Subject;
        (line.Reason, line.ItemId, line.FromPlayerId, line.ToPlayerId, line.Count).Should()
            .Be((R(MoveReason.CharacterDeleted), item.Id, (uint?)OTHER_PLAYER, (uint?)null, 4));
        var gold = yang.Should().ContainSingle().Subject;
        (gold.PlayerId, gold.Delta, gold.BalanceAfter).Should().Be((OTHER_PLAYER, -777L, 0L));
        (await _db.Players.AnyAsync(x => x.Id == OTHER_PLAYER, TestContext.Current.CancellationToken)).Should().BeFalse();
        (await _db.ItemMovements.CountAsync(TestContext.Current.CancellationToken)).Should().Be(1, "the lines stay");
    }

    /// <summary>A change that did not say why is not lost: it is written with reason 0 (and counted)</summary>
    [Fact]
    public async Task ChangeWithoutReason_IsWrittenAsUnspecifiedAsync()
    {
        await ClearLogAsync();
        var item = new ItemInstance { ItemId = VNUM, Count = 1, PlayerId = PLAYER_ID };

        Queue.SaveItem(item, null);
        await Queue.FlushAsync();

        var line = (await _db.ItemMovements.AsNoTracking().ToArrayAsync(TestContext.Current.CancellationToken))
            .Should().ContainSingle().Subject;
        line.Reason.Should().Be(R(MoveReason.Unspecified));
        line.ItemId.Should().Be(item.Id);
    }

    /// <summary>A bag slot, a window or a shortcut is not a movement: no line, whatever the reason</summary>
    [Fact]
    public async Task MovingInsideTheBag_WritesNoLineAsync()
    {
        var item = await GiveAsync(WEAPON_A);
        await ClearLogAsync();

        item.Position += 7;
        using (MoveScope.Begin(MoveReason.Trade)) Queue.SaveItem(item, null);
        await Queue.FlushAsync();

        (await _db.ItemMovements.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    /// <summary>The purge reads the oldest lines by id (no date index) and stops at the first one that is not old; the size warning reads the span of the ids</summary>
    [Fact]
    public async Task Retention_DeletesTheOldPrefixInBatches_AndSizeIsTheSpanOfTheIdsAsync()
    {
        await ClearLogAsync();
        var old = DateTime.UtcNow.AddDays(-10);
        for (var i = 0; i < 5; i++)
        {
            _db.ItemMovements.Add(new ItemMovement { At = i < 3 ? old : DateTime.UtcNow, Reason = R(MoveReason.Dropped), Count = 1 });
            _db.YangMovements.Add(new YangMovement { At = i < 3 ? old : DateTime.UtcNow, Reason = R(MoveReason.YangDropped), PlayerId = PLAYER_ID });
        }

        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        using var service = new MovementRetentionService(_services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(new MovementOptions { RetentionDays = 5, BatchSize = 2, Pause = TimeSpan.Zero, WarnRows = 4 }),
            TimeProvider.System, NullLogger<MovementRetentionService>.Instance);

        var kept = await _db.ItemMovements.AsNoTracking().Where(x => x.At > old.AddDays(1)).OrderBy(x => x.Id).ToListAsync(TestContext.Current.CancellationToken);
        (await service.WarnWhenBigAsync(TestContext.Current.CancellationToken)).Should().Be(5);
        (await service.PurgeAsync(TestContext.Current.CancellationToken)).Should().Be(6, "3 item and 3 yang lines, two at a time");

        _db.ChangeTracker.Clear();
        (await _db.ItemMovements.AsNoTracking().OrderBy(x => x.Id).ToListAsync(TestContext.Current.CancellationToken))
            .Should().BeEquivalentTo(kept, "the lines that stay are not touched");
        (await _db.YangMovements.CountAsync(TestContext.Current.CancellationToken)).Should().Be(2);
    }

    /// <summary>The pages the management API reads (S2-63), on each database: newest first by date then id, no line twice or lost</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task ThePagesOfTheHistory_AreNewestFirst_AndACursorOfAnotherGivesNothingOfHisAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await ClearLogAsync();
        const uint me = 900_001, other = 900_002;
        var day = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        (long Id, int Days, uint? From, uint? To)[] lines = [(1001, 0, me, null), (1002, 2, null, me), (1003, 1, me, other), (1004, 1, other, me), (1005, 3, me, me), (1006, 3, other, null)];
        _db.ItemMovements.AddRange(lines.Select(x => new ItemMovement { Id = x.Id, At = day.AddDays(x.Days), Reason = R(MoveReason.Trade), ItemId = Guid.NewGuid(), Count = 1, FromPlayerId = x.From, ToPlayerId = x.To }));
        _db.YangMovements.AddRange(Enumerable.Range(0, 5).Select(i => new YangMovement { Id = 2001 + i, At = day.AddDays(i / 2), Reason = R(MoveReason.ShopSold), PlayerId = me }));
        var moves = Enumerable.Range(0, 5).Select(i => new GuildMoneyMove { Id = Guid.NewGuid(), GuildId = 77, PlayerId = me, Amount = i, At = day.AddDays(i / 2) }).ToList();
        _db.GuildMoneyMoves.AddRange(moves);
        await _db.SaveChangesAsync(ct);
        var log = new MovementRepository(_db);

        var items = new List<long>();
        for (var page = await log.GetPlayerItemMovementsAsync([me], new MovementPage(2), ct); page.Count > 0;
             page = await log.GetPlayerItemMovementsAsync([me], new MovementPage(2, items[^1]), ct))
            items.AddRange(page.Select(x => x.Id));
        items.Should().Equal(1005, 1002, 1004, 1003, 1001);

        var yang = new List<long>();
        for (var page = await log.GetYangMovementsAsync([me], new MovementPage(2), ct); page.Count > 0;
             page = await log.GetYangMovementsAsync([me], new MovementPage(2, yang[^1]), ct))
            yang.AddRange(page.Select(x => x.Id));
        yang.Should().Equal(2005, 2004, 2003, 2002, 2001);

        var guild = new List<GuildMoneyMove>();
        for (var page = await log.GetGuildMoneyMovesAsync(77, new MovementPage(2), token: ct); page.Count > 0;
             page = await log.GetGuildMoneyMovesAsync(77, new MovementPage(2), guild[^1].Id, ct))
            guild.AddRange(page);
        guild.Select(x => x.Id).Should().BeEquivalentTo(moves.Select(x => x.Id)).And.OnlyHaveUniqueItems();
        guild.Select(x => x.Amount / 2).Should().BeInDescendingOrder("newest first: two moves of a day");

        // a line of somebody else as the cursor: his date, never his lines
        (await log.GetPlayerItemMovementsAsync([me], new MovementPage(BeforeId: 1006), ct)).Select(x => x.Id).Should().Equal(1005, 1002, 1004, 1003, 1001);
    }

    /// <summary>The copy an operator runs before the retention (docs/design/items/item-history.md), as the page has it, on each database</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task TheArchiveCopyOfThePage_TakesALineThatArrivesLate_AndNeverTwiceAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await ClearLogAsync();
        var page = new DirectoryInfo(AppContext.BaseDirectory);
        while (page is not null && !File.Exists(Path.Combine(page.FullName, "docs", "design", "items", "item-history.md"))) page = page.Parent;
        var name = provider switch { DatabaseProvider.MYSQL => "MySQL", DatabaseProvider.POSTGRESQL => "PostgreSQL", _ => "SQLite" };
        var block = (await File.ReadAllTextAsync(Path.Combine(page!.FullName, "docs", "design", "items", "item-history.md"), ct)).ReplaceLineEndings("\n")
            .Split("```sql\n").Single(x => x.StartsWith($"-- {name}\n", StringComparison.Ordinal)).Split("```")[0];
        var statements = block[block.IndexOf('\n', StringComparison.Ordinal)..].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var copy = statements[^1];
        foreach (var create in statements[..^1]) await _db.Database.ExecuteSqlRawAsync(create, ct);

        async Task WriteAsync(long id, double daysAgo)
        {
            _db.ItemMovements.Add(new ItemMovement { Id = id, At = DateTime.UtcNow.AddDays(-daysAgo), Reason = R(MoveReason.Dropped), Count = 1 });
            await _db.SaveChangesAsync(ct);
        }

        await WriteAsync(500_010, 3);
        await WriteAsync(500_012, 3);
        (await _db.Database.ExecuteSqlRawAsync(copy, ct)).Should().Be(2);

        await WriteAsync(500_011, 3); // a lower id, committed late
        await WriteAsync(500_013, 0); // of today: the next day's copy takes it
        (await _db.Database.ExecuteSqlRawAsync(copy, ct)).Should().Be(1);
        (await _db.Database.ExecuteSqlRawAsync(copy, ct)).Should().Be(0, "a rerun copies nothing twice");
    }

    /// <summary>Stopped in the middle of a year of lines: what is deleted stays deleted, a pause does not hold the stop, and the next run goes on</summary>
    [Fact]
    public async Task Retention_StoppedInTheMiddle_GoesOnAtTheNextRunAsync()
    {
        await ClearLogAsync();
        for (var i = 0; i < 10; i++) _db.ItemMovements.Add(new ItemMovement { At = DateTime.UtcNow.AddDays(-10), Reason = R(MoveReason.Dropped), Count = 1 });
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        MovementRetentionService Service(TimeSpan pause) => new(_services.GetRequiredService<IServiceScopeFactory>(),
            Microsoft.Extensions.Options.Options.Create(new MovementOptions { RetentionDays = 5, BatchSize = 2, Pause = pause }), TimeProvider.System, NullLogger<MovementRetentionService>.Instance);

        using var stop = new CancellationTokenSource();
        using var slow = Service(TimeSpan.FromMinutes(5));
        var purge = slow.PurgeAsync(stop.Token);
        for (var i = 0; i < 100 && await _db.ItemMovements.CountAsync(TestContext.Current.CancellationToken) == 10; i++) await Task.Delay(50, TestContext.Current.CancellationToken);
        await stop.CancelAsync();
        var stopped = false;
        try
        {
            await purge;
        }
        catch (OperationCanceledException)
        {
            stopped = true;
        }

        stopped.Should().BeTrue();
        (await _db.ItemMovements.CountAsync(TestContext.Current.CancellationToken)).Should().Be(8, "one statement of two, and then the pause");

        using var next = Service(TimeSpan.Zero);
        (await next.PurgeAsync(TestContext.Current.CancellationToken)).Should().Be(8);
    }

    /// <summary>From the bag to the equipment window (and back), saved with no scope: no line and no movement without a reason</summary>
    [Fact]
    public async Task MovingBetweenWindows_LeavesNoLineAndNoUnspecifiedReasonAsync()
    {
        var item = await GiveAsync(WEAPON_A);
        await ClearLogAsync();

        item.Window = WindowType.EQUIPMENT;
        item.Position = 4;
        Queue.SaveItem(item, null);
        item.Window = WindowType.INVENTORY;
        item.Position = 9;
        Queue.SaveItem(item, null);

        var (lines, yang) = await LogAsync(); // also asserts that no line has reason 0
        lines.Should().BeEmpty();
        yang.Should().BeEmpty();
    }

    /// <summary>The change and its line are one transaction: if the line is refused, so is the item (and the other way round)</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task LineRefused_TheChangeIsNotWrittenEitherAsync(DatabaseProvider provider)
    {
        var item = await GiveStackAsync(5);
        _player.Map = NewMap();
        await ClearLogAsync();
        _writeFailures.On("INSERT", "ItemMovements");

        // a drop of 2 of the 5 would write the stack count and its line: both refused, a dead letter
        var drop = () => _player.DropItemAsync(item, 2);
        await drop.Should().ThrowAsync<DeadLetterException>();
        _writeFailures.Stop();
        await Queue.FlushAsync();

        (await _db.Items.AsNoTracking().SingleAsync(x => x.Id == item.Id, TestContext.Current.CancellationToken)).Count
            .Should().Be(5, "the database still has the whole stack");
        (await _db.ItemMovements.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    /// <summary>
    /// A failed attempt of a batch (and its retry) writes each line once, and totals are not counted twice
    /// </summary>
    [Fact]
    public async Task RetriedBatch_WritesEachLineOnce_AndTheTotalOnceAsync()
    {
        var stack = await GiveStackAsync(9);
        await ClearLogAsync();
        var failed = 0;
        _writeFailures.When(command =>
        {
            if (failed > 0 || !WriteFailures.Matches("INSERT", "ItemMovements")(command)) return false;
            failed++;
            return true;
        });

        await _player.UseOneAsync(stack); // a total line
        using (MoveScope.Begin(MoveReason.Quest)) Queue.SaveItem(new ItemInstance { ItemId = WEAPON_A, Count = 1, PlayerId = PLAYER_ID }, null);
        await Queue.FlushAsync();

        failed.Should().Be(1, "the first attempt was refused");
        var (items, _) = await LogAsync();
        items.Select(x => (x.Reason, x.Count)).Should().BeEquivalentTo(
            [(R(MoveReason.Used), 1), (R(MoveReason.Quest), 1)]);
    }

    /// <summary>
    /// Measures (run by hand: <c>-explicit only</c>) the write-behind queue with and without the log, alternating short
    /// runs. Worst case: every change is a movement (the count of an item changes each time), and a player row each tenth.
    /// </summary>
    [Theory(Explicit = true)]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Measure_TheQueueWithAndWithoutTheLogAsync(DatabaseProvider provider)
    {
        const int ops = 3000, items = 300, rounds = 6;
        var ids = Enumerable.Range(0, items).Select(_ => Guid.NewGuid()).ToArray();
        MoveReason[] reasons = [MoveReason.PickedUp, MoveReason.Dropped, MoveReason.Quest];

        async Task<(double EnqueueUs, double CommitMs)> RunAsync(bool log, int round)
        {
            Queue.LogMovements = log;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < ops; i++)
            {
                using (MoveScope.Begin(reasons[i % 3]))
                {
                    Queue.SaveItem(new ItemInstance
                    {
                        Id = ids[i % items], ItemId = VNUM, Count = (byte)((i + round) % 7 + 1), PlayerId = PLAYER_ID,
                        Position = (uint)(i % items),
                    }, null);
                    if (i % 10 == 0)
                    {
                        _player.Player.Gold += 5;
                        Queue.SavePlayer(_player.Player, null);
                    }
                }
            }

            var enqueued = watch.Elapsed;
            await Queue.FlushAsync();
            return (enqueued.TotalMicroseconds / ops, watch.Elapsed.TotalMilliseconds);
        }

        await RunAsync(false, 0); // warm up
        await RunAsync(true, 1);
        List<(double, double)> off = [], on = [];
        for (var round = 2; round < 2 + rounds; round++)
        {
            off.Add(await RunAsync(false, round));
            on.Add(await RunAsync(true, round));
        }

        static double Median(IEnumerable<double> values) => values.Order().ElementAt(values.Count() / 2);
        var lines = new List<string>();
        void output_WriteLine(string s) { lines.Add(s); TestContext.Current.TestOutputHelper!.WriteLine(s); }
        output_WriteLine($"{TestDatabases.CurrentProvider}: {ops} item saves and {ops / 10} player saves per run, {rounds} runs of each, alternating; {Environment.ProcessorCount} cores");
        output_WriteLine($"log off: enqueue {Median(off.Select(x => x.Item1)):F2} us per op, until committed {Median(off.Select(x => x.Item2)):F0} ms");
        output_WriteLine($"log on : enqueue {Median(on.Select(x => x.Item1)):F2} us per op, until committed {Median(on.Select(x => x.Item2)):F0} ms");
        output_WriteLine($"lines written: {await _db.ItemMovements.CountAsync(TestContext.Current.CancellationToken)} item, {await _db.YangMovements.CountAsync(TestContext.Current.CancellationToken)} yang");
        await File.WriteAllLinesAsync(Path.Combine(Path.GetTempPath(), $"movement-measure-{TestDatabases.CurrentProvider}.txt"), lines, TestContext.Current.CancellationToken);
    }

    private sealed record Step(int Kind, int Item, int Player, int Count, int Gold, bool InUnit);

    /// <summary>
    /// The movements add up: for each item and player, what came in minus what went out is what the database holds;
    /// for the yang of a player, the start plus the changes is the database's. Random changes with random reasons, some
    /// in units, and a first attempt of the first write refused now and then.
    /// </summary>
    [Fact]
    public async Task RandomChanges_TheMovementsAddUpToTheDatabaseAsync()
    {
        await AddPlayerRowAsync(OTHER_PLAYER, "Other");
        uint[] players = [PLAYER_ID, OTHER_PLAYER];
        MoveReason[] reasons = [MoveReason.PickedUp, MoveReason.Dropped, MoveReason.Trade, MoveReason.Quest, MoveReason.GmCommand];
        MoveReason[] yangReasons = [MoveReason.ShopSold, MoveReason.YangPickedUp, MoveReason.Quest, MoveReason.GmCommand];
        var step = Gen.Select(Gen.Int[0, 2], Gen.Int[0, 3], Gen.Int[0, 1], Gen.Int[1, 9], Gen.Int[0, 100_000], Gen.Bool,
            (kind, item, player, count, gold, unit) => new Step(kind, item, player, count, gold, unit));
        var run = 0;

        await Gen.Select(step.Array[1, 25], Gen.Bool).SampleAsync(async sample =>
        {
            var (steps, refuseOnce) = sample;
            run++;
            var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
            var startGold = await DbGoldAsync();
            var firstYang = await _db.YangMovements.MaxAsync(x => (long?)x.Id) ?? 0;
            var failed = !refuseOnce;
            _writeFailures.When(command =>
            {
                if (failed || !WriteFailures.Matches("INSERT", "ItemMovements")(command)) return false;
                failed = true;
                return true;
            });

            foreach (var s in steps)
            {
                using var unit = s.InUnit ? Queue.BeginUnit() : default;
                switch (s.Kind)
                {
                    case 0: // an item arrives or changes count
                        using (MoveScope.Begin(reasons[(s.Item + s.Player) % reasons.Length]))
                        {
                            Queue.SaveItem(new ItemInstance
                            {
                                Id = ids[s.Item], ItemId = VNUM, Count = (byte)s.Count, PlayerId = players[s.Player],
                                Position = (uint)s.Item,
                            }, null);
                        }

                        break;
                    case 1: // an item leaves
                        using (MoveScope.Begin(reasons[(s.Item + s.Count) % reasons.Length]))
                        {
                            Queue.DeleteItem(ids[s.Item], players[s.Player], null);
                        }

                        break;
                    default: // yang
                        using (MoveScope.Begin(yangReasons[s.Count % yangReasons.Length]))
                        {
                            _player.Player.Gold = (uint)s.Gold;
                            Queue.SavePlayer(_player.Player, null);
                        }

                        break;
                }
            }

            await Queue.FlushAsync();
            _writeFailures.Stop();

            var rows = await _db.Items.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync();
            var lines = await _db.ItemMovements.AsNoTracking().Where(x => ids.Contains(x.ItemId)).ToListAsync();
            foreach (var id in ids)
            {
                foreach (var player in players)
                {
                    var came = lines.Where(x => x.ItemId == id && x.ToPlayerId == player).Sum(x => x.Count);
                    var went = lines.Where(x => x.ItemId == id && x.FromPlayerId == player).Sum(x => x.Count);
                    var held = rows.Where(x => x.Id == id && x.PlayerId == player).Sum(x => x.Count);
                    (came - went).Should().Be(held, $"item {id} of player {player} in run {run}");
                }
            }

            var change = await _db.YangMovements.AsNoTracking().Where(x => x.PlayerId == PLAYER_ID && x.Id > firstYang)
                .SumAsync(x => x.Delta);
            (await DbGoldNowAsync()).Should().Be((uint)(startGold + change), $"yang in run {run}");
        }, iter: 60, threads: 1, writeLine: TestContext.Current.TestOutputHelper!.WriteLine);
    }


    [Theory]
    [InlineData(0, true)]
    [InlineData(36500, true)]
    [InlineData(36501, false)]
    [InlineData(-1, false)]
    [InlineData(int.MaxValue, false)]
    public void Movements_RetentionDays_AreFromZeroTo36500(int days, bool valid) =>
        new MovementOptions { RetentionDays = days }.IsValid.Should().Be(valid);
}

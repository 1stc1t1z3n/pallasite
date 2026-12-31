#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Extensions;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Game.Tests.Extensions;
using Pallasite.Game;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Extensions;
using Pallasite.Game.Market;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Core.Persistence;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>ME2 of the player market: listing, taking back, ending, collecting items. One test per rule of the document.</summary>
public partial class ItemDropPersistenceTests
{
    private const uint MARKET_FORBIDDEN = 27040, MARKET_TIMED = 27041, MARKET_OK = 27042;
    private MarketService _market = null!;

    private async Task MarketSceneAsync(uint gold = 50_000)
    {
        StorageScene();
        _itemManager.GetItem(MARKET_OK).Returns(new ItemData { Id = MARKET_OK, Size = 1 });
        _itemManager.GetItem(MARKET_FORBIDDEN).Returns(new ItemData { Id = MARKET_FORBIDDEN, Size = 1, AntiFlags = (uint)EAntiFlags.MYSHOP });
        _itemManager.GetItem(MARKET_TIMED).Returns(new ItemData
        {
            Id = MARKET_TIMED, Size = 1, Limits = [new ItemLimitData { Type = (byte)ELimitType.REAL_TIME, Value = 3600 }],
        });
        _player.Player.Level = 25;
        _player.Player.Gold = gold;
        await _db.Players.Where(x => x.Id == PLAYER_ID)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.Gold, gold), TestContext.Current.CancellationToken);
#pragma warning disable CA2000
        _market = new MarketService(Options.Create(new GameOptions { Market = { Enabled = true, AttemptWaitMilliseconds = 0 } }), _itemManager, _world, _time, new MarketIndex(_itemManager, _time),
            NullLogger<MarketService>.Instance);
#pragma warning restore CA2000
    }

    private readonly ContextSpy _contexts = new();

    /// <summary>The database contexts that ran a command on the market's table</summary>
    private sealed class ContextSpy : DbCommandInterceptor
    {
        private readonly List<object> _seen = [];

        public int Distinct { get { lock (_seen) return _seen.Distinct().Count(); } }

        public void Clear()
        {
            lock (_seen)
            {
                _seen.Clear();
                Guilds.Clear();
            }
        }

        /// <summary>The commands on the guilds' table that touch its money or take its row, in order</summary>
        public List<string> Guilds { get; } = [];

        /// <summary>How many claims of a listing (the UPDATE that holds it) the database still refuses as busy, and how many it refused</summary>
        public int RefuseHolds;
        public int Refused;

        private void Note(DbCommand command, CommandEventData data)
        {
            var sql = command.CommandText;
            if (sql.Contains("Guilds", StringComparison.Ordinal) &&
                (sql.Contains("Gold", StringComparison.Ordinal) || sql.Contains("LadderPoints", StringComparison.Ordinal)))
                lock (_seen) Guilds.Add(sql);
            if (data.Context is { } context && command.CommandText.Contains("MarketListings", StringComparison.Ordinal))
                lock (_seen) _seen.Add(context);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Note(command, eventData);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Note(command, eventData);
            if (command.CommandText.Contains("MarketListings", StringComparison.Ordinal) && command.CommandText.Contains("HeldBy", StringComparison.Ordinal) &&
                command.CommandText.StartsWith("UPDATE", StringComparison.Ordinal) && Interlocked.Decrement(ref RefuseHolds) >= 0)
            {
                Interlocked.Increment(ref Refused);
                throw new Microsoft.Data.Sqlite.SqliteException("database is locked", 5);
            }

            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }
    }

    [Fact]
    public async Task EachMarketRequest_HasADatabaseContextOfItsOwn()
    {
        await MarketSceneAsync();
        _contexts.Clear();

        await _market.SalesAsync(_player);
        await _market.SalesAsync(_player);
        await _market.BoxAsync(_player);

        _contexts.Distinct.Should().Be(3); // the player's scope is shared with the storage and guild handlers: never the market's
    }

    [Fact]
    public async Task TheYangSpentWhileTheWithdrawalWaits_IsNotTakenFromAgainWhenItIsRefused()
    {
        await MarketSceneAsync();
        var item = await BagItemAsync(MARKET_OK);
        await SellAsync(item, 1_000_000); // fee 10_000, given back within the first minute
        var number = (await ListingsAsync()).Single().Number;
        _player.Player.Gold = 2_000;
        var spent = false;
        _writeFailures.When(c =>
        {
            if (!WriteFailures.Matches("DELETE", "MarketListings")(c)) return false;
            if (!spent) _player.Player.Gold = 500; // the yang is spent while the database decides
            spent = true;
            return true;
        });

        await _market.WithdrawAsync(_player, number);

        spent.Should().BeTrue();
        _player.Player.Gold.Should().Be(500); // not 500 - 10_000 wrapped
        (await ListingsAsync()).Should().ContainSingle().Which.State.Should().Be(MarketState.Open);
    }

    [Fact]
    public async Task TheRefundOfAWithdrawal_IsWrittenWithTheUnit_AndInMemoryWhenItIsKnown()
    {
        await MarketSceneAsync();
        var item = await BagItemAsync(MARKET_OK);
        await SellAsync(item, 1_000_000); // fee 10_000, given back within the first minute
        var number = (await ListingsAsync()).Single().Number;
        var gold = _player.Player.Gold;

        await _market.WithdrawAsync(_player, number);

        _player.Player.Gold.Should().Be(gold + 10_000);
        (await GoldInDatabaseAsync()).Should().Be(gold + 10_000);
    }

    [Theory] // on the three providers: the claim of a listing, the box and the sales table are what differs
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task TheListingsOfTheDay_AreCountedAndLimited_WithTheInMemoryCacheToo(DatabaseProvider provider)
    {
        await MarketSceneAsync();
        var first = await BagItemAsync(MARKET_OK);
        var second = await BagItemAsync(MARKET_OK);
        var third = await BagItemAsync(MARKET_OK);
#pragma warning disable CA2000
        _market = new MarketService(Options.Create(new GameOptions { Market = { Enabled = true, AttemptWaitMilliseconds = 0, MaxListingsPerDay = 2 } }), _itemManager, _world,
            _time, new MarketIndex(_itemManager, _time), NullLogger<MarketService>.Instance);
#pragma warning restore CA2000

        await SellAsync(first, 1_000);
        await SellAsync(second, 1_000);
        await SellAsync(third, 1_000);

        (await ListingsAsync()).Should().HaveCount(2);
        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == Told(_player, Texts.Market.Day));
    }

    [Fact]
    public async Task TheErasureOfTheAccount_TakesItsMarketRows_WithLines_AndBlanksTheNameInAnotherBox()
    {
        await MarketSceneAsync();
        var other = Guid.NewGuid();
        var token = TestContext.Current.CancellationToken;
        MarketListing Row(Guid seller, MarketState state, Guid? owner, uint number) => new()
        {
            ItemId = Guid.NewGuid(), Vnum = MARKET_OK, Count = 1, Price = 1_000, SellerAccountId = seller, SellerPlayerId = PLAYER_ID, SellerName = "Seller",
            State = state, OwnerAccountId = owner, EndsAt = DateTime.UtcNow.AddHours(5), VisibleAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
            Socket0 = 0, Socket1 = 0, Socket2 = 0,
        };
        var open = Row(STORAGE_ACCOUNT, MarketState.Open, null, 1);
        var mine = Row(STORAGE_ACCOUNT, MarketState.Box, STORAGE_ACCOUNT, 2);
        var bought = Row(STORAGE_ACCOUNT, MarketState.Box, other, 3); // the box of a buyer: stays, without the seller's name
        var held = Row(STORAGE_ACCOUNT, MarketState.Held, null, 4);
        held.HeldBy = Guid.NewGuid();
        held.HeldUntil = DateTime.UtcNow.AddMinutes(5);
        _db.MarketListings.AddRange(open, mine, bought, held);
        _db.MarketBalances.Add(new MarketBalance { AccountId = STORAGE_ACCOUNT, Yang = 7_000, UpdatedAt = DateTime.UtcNow });
        _db.MarketTakes.Add(new MarketTake { Id = Guid.NewGuid(), AccountId = STORAGE_ACCOUNT, Yang = 3_000, EndsAt = DateTime.UtcNow.AddMinutes(5) });
        await _db.SaveChangesAsync(token);
        await _db.Players.Where(x => x.Id == PLAYER_ID).ExecuteUpdateAsync(x => x.SetProperty(p => p.AccountId, STORAGE_ACCOUNT), token);
        _time.SetUtcNow(DateTimeOffset.UtcNow);
        await _db.PermissionUsers.Where(x => x.PlayerId == PLAYER_ID).ExecuteDeleteAsync(token); // the seed player is staff: not erased
        var eraser = new GameAccountEraser(_db, _time);

        (await eraser.EraseAsync(STORAGE_ACCOUNT, token)).Should().Be(GameErasure.Waiting);
        (await _db.MarketListings.CountAsync(token)).Should().Be(4); // nothing changed while a row is held
        // the holds the erasure took on the free rows are let go again
        var after = await _db.MarketListings.AsNoTracking().ToDictionaryAsync(x => x.ItemId, token);
        (after[open.ItemId].State, after[open.ItemId].HeldBy).Should().Be((MarketState.Open, (Guid?)null));
        (after[mine.ItemId].State, after[mine.ItemId].HeldBy).Should().Be((MarketState.Box, (Guid?)null));

        await _db.MarketListings.Where(x => x.ItemId == held.ItemId).ExecuteUpdateAsync(x => x.SetProperty(l => l.HeldUntil, DateTime.UtcNow.AddMinutes(-1)), token);
        await _db.MarketTakes.ExecuteUpdateAsync(x => x.SetProperty(k => k.EndsAt, DateTime.UtcNow.AddMinutes(-1)), token); // the take ran out
        (await eraser.EraseAsync(STORAGE_ACCOUNT, token)).Should().Be(GameErasure.Done);

        (await _db.MarketListings.AsNoTracking().ToListAsync(token)).Should().ContainSingle().Which.Should()
            .Match<MarketListing>(x => x.ItemId == bought.ItemId && x.SellerName == "");
        (await _db.MarketBalances.CountAsync(token)).Should().Be(0);
        (await _db.MarketTakes.CountAsync(token)).Should().Be(0);
        (await _db.ItemMovements.AsNoTracking().Where(x => x.Reason == (short)MoveReason.AccountDeleted && x.Vnum == MARKET_OK).CountAsync(token)).Should().BeGreaterThanOrEqualTo(3);
        (await _db.YangMovements.AsNoTracking().Where(x => x.Reason == (short)MoveReason.AccountDeleted && x.Delta == -10_000).CountAsync(token)).Should().Be(1);
    }

    [Fact]
    public async Task TheErasure_DeletesOnlyTheRowsStillHeldByItself_AndFailsWhenTheCountDiffers()
    {
        await MarketSceneAsync();
        var token = TestContext.Current.CancellationToken;
        foreach (var n in new[] { 1, 2 })
            _db.MarketListings.Add(new MarketListing
            {
                ItemId = Guid.NewGuid(), Vnum = MARKET_OK, Count = 1, Price = 1_000, SellerAccountId = STORAGE_ACCOUNT, SellerPlayerId = PLAYER_ID,
                SellerName = "Seller", State = MarketState.Open, EndsAt = DateTime.UtcNow.AddHours(5), VisibleAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow,
            });
        await _db.SaveChangesAsync(token);
        await _db.Players.Where(x => x.Id == PLAYER_ID).ExecuteUpdateAsync(x => x.SetProperty(p => p.AccountId, STORAGE_ACCOUNT), token);
        await _db.PermissionUsers.Where(x => x.PlayerId == PLAYER_ID).ExecuteDeleteAsync(token);
        var stolen = false;
        // the hold of one row runs out and somebody takes it, between the hold of the erasure and its delete (inside its transaction)
        _writeFailures.When(c =>
        {
            if (stolen || !WriteFailures.Matches("DELETE", "MarketListings")(c)) return false;
            stolen = true;
            using var steal = c.Connection!.CreateCommand();
            steal.Transaction = c.Transaction;
            steal.CommandText = "UPDATE MarketListings SET HeldBy = NULL WHERE Number = (SELECT MIN(Number) FROM MarketListings)";
            steal.ExecuteNonQuery();
            return false;
        });

        (await new GameAccountEraser(_db, _time).EraseAsync(STORAGE_ACCOUNT, token)).Should().Be(GameErasure.Waiting);

        stolen.Should().BeTrue();
        _writeFailures.Stop();
        (await _db.MarketListings.AsNoTracking().ToListAsync(token)).Should().HaveCount(2).And.OnlyContain(x => x.HeldBy == null && x.State == MarketState.Open);
        (await _db.Players.CountAsync(x => x.Id == PLAYER_ID, token)).Should().Be(1); // nothing of the erasure was kept
        (await _db.ItemMovements.CountAsync(x => x.Reason == (short)MoveReason.AccountDeleted, token)).Should().Be(0);
    }

    /// <summary>An exception between the market hold and the commit lets go of the hold, so the rows are not held for the whole hold time</summary>
    [Fact]
    public async Task TheErasure_LetsGoOfTheMarketHold_WhenSomethingThrowsBeforeTheCommit()
    {
        await MarketSceneAsync();
        var account = Guid.NewGuid();
        var open = new MarketListing
        {
            ItemId = Guid.NewGuid(), Vnum = MARKET_OK, Count = 1, Price = 1_000, SellerAccountId = account, SellerPlayerId = PLAYER_ID, SellerName = "Seller",
            State = MarketState.Open, EndsAt = DateTime.UtcNow.AddHours(5), VisibleAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, Socket0 = 0, Socket1 = 0, Socket2 = 0,
        };
        _db.MarketListings.Add(open);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var eraser = new GameAccountEraser(_db, _time) { Proceed = _ => throw new InvalidOperationException("the check threw") };

        await Assert.ThrowsAsync<InvalidOperationException>(() => eraser.EraseAsync(account, TestContext.Current.CancellationToken));

        var row = await _db.MarketListings.AsNoTracking().SingleAsync(x => x.ItemId == open.ItemId, TestContext.Current.CancellationToken);
        (row.State, row.HeldBy, row.HeldUntil).Should().Be((MarketState.Open, (Guid?)null, (DateTime?)null));
    }

    [Fact]
    public async Task TheErasureOfAnAccountWithNoCharacterLeft_StillWritesTheLineOfTheBalance()
    {
        await MarketSceneAsync();
        var gone = Guid.NewGuid(); // an account whose characters were deleted already
        _db.MarketBalances.Add(new MarketBalance { AccountId = gone, Yang = 4_000, UpdatedAt = DateTime.UtcNow });
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        (await new GameAccountEraser(_db, _time).EraseAsync(gone, TestContext.Current.CancellationToken)).Should().Be(GameErasure.Done);

        (await _db.YangMovements.AsNoTracking().SingleAsync(x => x.Reason == (short)MoveReason.AccountDeleted && x.Delta == -4_000,
            TestContext.Current.CancellationToken)).PlayerId.Should().Be(0);
        (await _db.MarketBalances.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    [Fact]
    public async Task TheRefund_WhatFitsUnderTheYangLimitAtTheMomentOfTheCredit_GoesToThePlayer_TheRestToTheBalance()
    {
        await MarketSceneAsync();
        var item = await BagItemAsync(MARKET_OK);
        await SellAsync(item, 1_000_000); // fee 10_000
        var number = (await ListingsAsync()).Single().Number;
        var done = false;
        _writeFailures.When(c =>
        {
            if (!done && WriteFailures.Matches("DELETE", "MarketListings")(c))
            {
                done = true;
                _player.Player.Gold = (uint)(YangLimit.Max - 1 - 3_000); // yang came in meanwhile: only 3_000 fit
            }

            return false;
        });

        await _market.WithdrawAsync(_player, number);

        _player.Player.Gold.Should().Be((uint)(YangLimit.Max - 1));
        await Queue.FlushAsync();
        (await _db.MarketBalances.AsNoTracking().SingleAsync(TestContext.Current.CancellationToken)).Yang.Should().Be(7_000);
        (await GoldInDatabaseAsync()).Should().Be(YangLimit.Max - 1);
    }

    [Fact]
    public async Task AListingThatWasNotWritten_DoesNotCountForTheDay()
    {
        await MarketSceneAsync();
        var item = await BagItemAsync(MARKET_OK);
        _writeFailures.On("INSERT", "MarketListings");

        await SellAsync(item, 1_000);

        _writeFailures.Stop();
        (await _sharedCache.KeysAsync("market:listed:*")).Should().BeEmpty();
    }

    [Fact]
    public async Task TheEndOfTimeTexts_AreNotSentFromTheThreadOfTheJob()
    {
        await MarketSceneAsync();
        var item = await BagItemAsync(MARKET_OK);
        await SellAsync(item, 1_000);
        _world.GetPlayerByPid(PLAYER_ID).Returns(_player);
        _world.ClearReceivedCalls();
        var simulation = new SimulationThread();
        var tick = new Thread(simulation.Enter); // another thread is the tick
        tick.Start();
        tick.Join();
        using var job = new MarketEndJob(_services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new GameOptions { Market = { Enabled = true, AttemptWaitMilliseconds = 0 } }), _world, _itemManager, _time,
            NullLogger<MarketEndJob>.Instance, simulation);
        _time.Advance(TimeSpan.FromHours(25));
        var before = SentTo<ChatOutcoming>(_player).Length;

        (await job.RunOnceAsync(TestContext.Current.CancellationToken)).Should().Be(1);

        _world.DidNotReceive().GetPlayerByPid(Arg.Any<uint>()); // the world is asked on the tick, not here
        SentTo<ChatOutcoming>(_player).Length.Should().Be(before);
        simulation.Posted.Should().ContainSingle();
        simulation.Posted.TryDequeue(out var post).Should().BeTrue();
        post!();
        SentTo<ChatOutcoming>(_player).Length.Should().Be(before + 1);
    }

    private Task SellAsync(ItemInstance item, long price, int days = 1, PlayerEntity? who = null) =>
        _market.SellAsync(who ?? _player, (int)item.Position, price, days);

    private async Task<MarketListing[]> ListingsAsync()
    {
        await Queue.FlushAsync();
        return await _db.MarketListings.AsNoTracking().OrderBy(x => x.Number).ToArrayAsync(TestContext.Current.CancellationToken);
    }

    private async Task<long> GoldInDatabaseAsync()
    {
        await Queue.FlushAsync();
        return await _db.Players.AsNoTracking().Where(x => x.Id == PLAYER_ID).Select(x => (long)x.Gold)
            .SingleAsync(TestContext.Current.CancellationToken);
    }

    private async Task AddListingRowsAsync(int listings, int boxed, Guid? account = null)
    {
        var rows = new List<MarketListing>();
        for (var i = 0; i < listings + boxed; i++)
        {
            var open = i < listings;
            rows.Add(new MarketListing
            {
                ItemId = Guid.NewGuid(), Vnum = MARKET_OK, Count = 1, Price = 1000, ListingFee = 10, SellerAccountId = account ?? STORAGE_ACCOUNT,
                SellerPlayerId = 77, SellerName = "Filler", VisibleAt = _time.GetUtcNow().UtcDateTime,
                EndsAt = _time.GetUtcNow().UtcDateTime.AddDays(1), State = open ? MarketState.Open : MarketState.Box,
                OwnerAccountId = open ? null : account ?? STORAGE_ACCOUNT, BoxReason = open ? MarketBoxReason.None : MarketBoxReason.Expired,
                CreatedAt = _time.GetUtcNow().UtcDateTime,
            });
        }

        _db.MarketListings.AddRange(rows);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);
        _db.ChangeTracker.Clear();
    }

    // ---- listing

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Sell_TakesTheItemOutOfTheBag_ChargesTheFee_AndKeepsTheItemId(DatabaseProvider provider)
    {
        await MarketSceneAsync();
        _time.SetUtcNow(DateTimeOffset.UtcNow); // MySQL and PostgreSQL stamp the listing with their own clock
        var item = await BagItemAsync(MARKET_OK);

        await SellAsync(item, 1_000_000);

        var listing = (await ListingsAsync()).Should().ContainSingle().Subject;
        (listing.ItemId, listing.Vnum, listing.Price, listing.ListingFee).Should().Be((item.Id, MARKET_OK, 1_000_000L, 10_000L));
        (listing.SellerAccountId, listing.SellerPlayerId, listing.State).Should().Be((STORAGE_ACCOUNT, PLAYER_ID, MarketState.Open));
        (listing.VisibleAt - _time.GetUtcNow().UtcDateTime).Should().BeCloseTo(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(2));
        (listing.EndsAt - _time.GetUtcNow().UtcDateTime).Should().BeCloseTo(TimeSpan.FromHours(24), TimeSpan.FromSeconds(2));
        (await BagRowsAsync()).Should().NotContain(x => x.Id == item.Id);
        _player.Inventory.Items.Should().NotContain(item);
        _player.Player.Gold.Should().Be(40_000);
        (await GoldInDatabaseAsync()).Should().Be(40_000);
        (await _scope.ServiceProvider.GetRequiredService<IMarketRepository>().NumberOfAsync(item.Id)).Should().Be(listing.Number);
    }

    [Fact]
    public async Task Sell_WritesItsLinesInTheItemHistory()
    {
        await MarketSceneAsync();
        var item = await BagItemAsync(MARKET_OK);
        await SellAsync(item, 1_000);

        await Queue.FlushAsync();
        var lines = await _db.ItemMovements.AsNoTracking().Where(x => x.ItemId == item.Id && x.Reason == (short)MoveReason.MarketListed)
            .ToArrayAsync(TestContext.Current.CancellationToken);
        lines.Should().Contain(x => x.FromPlayerId == PLAYER_ID && x.ToPlayerId == null);
        lines.Should().Contain(x => x.FromPlayerId == null && x.ToPlayerId == WriteBehindQueue.MarketOwner);
    }

    [Theory]
    [InlineData(50, true)]
    [InlineData(70, false)]
    public async Task Withdraw_GivesTheFeeBack_OnlyInTheFirstMinute(int seconds, bool feeBack)
    {
        await MarketSceneAsync();
        var item = await BagItemAsync(MARKET_OK);
        await SellAsync(item, 1_000_000);
        var number = (await ListingsAsync()).Single().Number;

        _time.Advance(TimeSpan.FromSeconds(seconds));
        await _market.WithdrawAsync(_player, number);

        (await ListingsAsync()).Should().BeEmpty();
        (await BagRowsAsync()).Should().ContainSingle(x => x.Id == item.Id);
        _player.Inventory.Items.Should().ContainSingle(x => x.Id == item.Id);
        var expected = feeBack ? 50_000 : 40_000;
        _player.Player.Gold.Should().Be((uint)expected);
        (await GoldInDatabaseAsync()).Should().Be(expected);
    }

    [Fact]
    public async Task Withdraw_OfAListingOfAnotherAccount_ChangesNothing()
    {
        await MarketSceneAsync();
        await AddListingRowsAsync(1, 0, Guid.NewGuid());
        var number = (await ListingsAsync()).Single().Number;

        await _market.WithdrawAsync(_player, number);

        var row = (await ListingsAsync()).Should().ContainSingle().Subject;
        (row.State, row.HeldBy).Should().Be((MarketState.Open, (Guid?)null));
        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message == Told(_player, Texts.Market.NotYours));
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Withdraw_WithAFullBag_SendsTheItemToTheBox(DatabaseProvider provider)
    {
        await MarketSceneAsync();
        var item = await BagItemAsync(MARKET_OK);
        await SellAsync(item, 1_000);
        var number = (await ListingsAsync()).Single().Number;
        while (await _player.Inventory.PlaceItemAsync(new ItemInstance { ItemId = MARKET_OK, Count = 1 })) { }

        await _market.WithdrawAsync(_player, number);

        var row = (await ListingsAsync()).Should().ContainSingle().Subject;
        (row.State, row.OwnerAccountId, row.BoxReason, row.HeldBy).Should()
            .Be((MarketState.Box, (Guid?)STORAGE_ACCOUNT, MarketBoxReason.Withdrawn, (Guid?)null));
        (await BagRowsAsync()).Should().NotContain(x => x.Id == item.Id);
    }

    [Fact]
    public async Task TheTimeEnding_MovesTheListingToTheBox_OnceAndTellsTheSeller()
    {
        await MarketSceneAsync();
        var item = await BagItemAsync(MARKET_OK);
        await SellAsync(item, 1_000);
        _world.GetPlayerByPid(PLAYER_ID).Returns(_player);
        using var job = new MarketEndJob(_services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new GameOptions { Market = { Enabled = true, AttemptWaitMilliseconds = 0 } }), _world, _itemManager, _time,
            NullLogger<MarketEndJob>.Instance);

        _time.Advance(TimeSpan.FromHours(23));
        (await job.RunOnceAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        _time.Advance(TimeSpan.FromHours(2));
        (await job.RunOnceAsync(TestContext.Current.CancellationToken)).Should().Be(1);
        (await job.RunOnceAsync(TestContext.Current.CancellationToken)).Should().Be(0); // idempotent

        var row = (await ListingsAsync()).Should().ContainSingle().Subject;
        (row.State, row.OwnerAccountId, row.BoxReason).Should().Be((MarketState.Box, (Guid?)STORAGE_ACCOUNT, MarketBoxReason.Expired));
        var told = Told(_player, Texts.Market.Ended);
        SentTo<ChatOutcoming>(_player).Count(x => x.Message.StartsWith(told.Split('{')[0], StringComparison.Ordinal)).Should().Be(1);
    }

    [Fact]
    public async Task Sell_Refusals_ChargeNothingAndLeaveTheBagAlone()
    {
        await MarketSceneAsync();
        var plain = await BagItemAsync(MARKET_OK);
        var forbidden = await BagItemAsync(MARKET_FORBIDDEN);
        var timed = await BagItemAsync(MARKET_TIMED);
        var held = await BagItemAsync(MARKET_OK);
        _player.Bag.Mark(held);

        await SellAsync(forbidden, 1_000);
        await SellAsync(timed, 1_000);
        await SellAsync(held, 1_000);
        await SellAsync(plain, 99);
        await SellAsync(plain, 1_000, days: 2);
        await _market.SellAsync(_player, 150, 1_000, 1); // an empty cell
        _player.Bag.Unmark(held);

        (await ListingsAsync()).Should().BeEmpty();
        _player.Player.Gold.Should().Be(50_000);
        (await BagRowsAsync()).Should().HaveCount(4);
    }

    [Fact]
    public async Task Sell_StopsAtTwentyListings_AndAtFortyThingsWithTheBox()
    {
        await MarketSceneAsync();
        await AddListingRowsAsync(20, 0);
        var item = await BagItemAsync(MARKET_OK);
        await SellAsync(item, 1_000);
        (await ListingsAsync()).Should().HaveCount(20);
        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message.StartsWith("Já tens 20 anúncios", StringComparison.Ordinal));

        await _db.MarketListings.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        await AddListingRowsAsync(15, 25);
        await SellAsync(item, 1_000);
        (await ListingsAsync()).Should().HaveCount(40);
        SentTo<ChatOutcoming>(_player).Should().Contain(x => x.Message.StartsWith("Já tens 40 itens", StringComparison.Ordinal));
        _player.Player.Gold.Should().Be(50_000);
        (await BagRowsAsync()).Should().ContainSingle(x => x.Id == item.Id);
    }

    [Fact]
    public async Task Sell_WhenTheDatabaseRefusesTheUnit_LeavesTheItemAndTheYangAsTheyWere()
    {
        await MarketSceneAsync();
        var item = await BagItemAsync(MARKET_OK);
        Queue.RetryBaseDelay = TimeSpan.FromMilliseconds(1);
        _writeFailures.When(WriteFailures.Matches("INSERT", "MarketListings"));

        await SellAsync(item, 1_000_000);

        _writeFailures.When(_ => false);
        (await ListingsAsync()).Should().BeEmpty();
        (await BagRowsAsync()).Should().ContainSingle(x => x.Id == item.Id);
        _player.Inventory.Items.Should().Contain(item);
        _player.Player.Gold.Should().Be(50_000);
        (await GoldInDatabaseAsync()).Should().Be(50_000);
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Collect_ByTwoCharactersOfTheAccount_GivesTheRowToOne(DatabaseProvider provider)
    {
        await MarketSceneAsync();
        await AddPlayerRowAsync(OTHER_PLAYER, "Other");
#pragma warning disable CA2000
        var second = SecondCharacter();
#pragma warning restore CA2000
        second.Player.Level = 25;
        await AddListingRowsAsync(0, 1);
        var number = (await ListingsAsync()).Single().Number;

        await Task.WhenAll(_market.CollectAsync(_player), _market.CollectAsync(second));

        (await ListingsAsync()).Should().BeEmpty();
        (_player.Inventory.Items.Count + second.Inventory.Items.Count).Should().Be(1);
        number.Should().BeGreaterThan(0);
    }

    // ---- the hold and the database

    [Fact]
    public async Task TheHold_GoesToOneOfTwoProcessesAtTheSameMoment()
    {
        await MarketSceneAsync();
        await AddListingRowsAsync(1, 0);
        var number = (await ListingsAsync()).Single().Number;
        using var other = CreateServices(_provider, _connectionString);
        var mine = _scope.ServiceProvider.GetRequiredService<IMarketRepository>();
        await using var scopeB = other.CreateAsyncScope();
        var theirs = scopeB.ServiceProvider.GetRequiredService<IMarketRepository>();

        var results = await Task.WhenAll(
            mine.TryHoldAsync(number, Guid.NewGuid(), MarketHoldKind.Withdraw, STORAGE_ACCOUNT, 60),
            theirs.TryHoldAsync(number, Guid.NewGuid(), MarketHoldKind.Withdraw, STORAGE_ACCOUNT, 60));

        results.Count(x => x is not null).Should().Be(1);
        (await ListingsAsync()).Single().State.Should().Be(MarketState.Held);
    }

    [Fact]
    public async Task AHold_WhoseProcessDies_OpensByItself_AndOtherHoldsAreNotLetGoByAStranger()
    {
        await MarketSceneAsync();
        await AddListingRowsAsync(1, 0);
        var number = (await ListingsAsync()).Single().Number;
        var repo = _scope.ServiceProvider.GetRequiredService<IMarketRepository>();
        var dead = Guid.NewGuid();
        (await repo.TryHoldAsync(number, dead, MarketHoldKind.Withdraw, STORAGE_ACCOUNT, 60)).Should().NotBeNull();

        (await repo.TryHoldAsync(number, Guid.NewGuid(), MarketHoldKind.Withdraw, STORAGE_ACCOUNT, 60)).Should().BeNull();
        await repo.ReleaseAsync(number, Guid.NewGuid()); // not the holder: nothing happens
        (await ListingsAsync()).Single().HeldBy.Should().Be(dead);

        _time.Advance(TimeSpan.FromSeconds(61)); // nobody sealed it, nobody let it go
        (await repo.TryHoldAsync(number, Guid.NewGuid(), MarketHoldKind.Withdraw, STORAGE_ACCOUNT, 60)).Should().NotBeNull();
    }

    [Fact]
    public async Task ASeal_ThatLandsAfterItsHoldEnded_IsRefused_ByTheClockOfTheDatabase()
    {
        await MarketSceneAsync();
        await AddListingRowsAsync(1, 0);
        var row = (await ListingsAsync()).Single();
        var repo = _scope.ServiceProvider.GetRequiredService<IMarketRepository>();
        var holder = Guid.NewGuid();
        (await repo.TryHoldAsync(row.Number, holder, MarketHoldKind.Withdraw, STORAGE_ACCOUNT, 10)).Should().NotBeNull();
        _time.Advance(TimeSpan.FromSeconds(30)); // the hold is over

        var act = async () =>
        {
            using var unit = Queue.BeginCommitUnit();
            Queue.ExpectMarketHold(PLAYER_ID, row.Number, holder, null);
            Queue.SealMarketListing(PLAYER_ID, row, holder, WriteBehindQueue.MarketSeal.Delete, null);
            Queue.AddMarketBalance(PLAYER_ID, STORAGE_ACCOUNT, 500, null);
            await unit.CommitAsync();
        };

        (await act.Should().ThrowAsync<StorageConflictException>()).Which.Market.Should().BeTrue("it was the hold of the listing");
        (await ListingsAsync()).Should().ContainSingle();
    }

    private async Task SeedBalanceAsync(long yang)
    {
        Queue.AddMarketBalance(PLAYER_ID, STORAGE_ACCOUNT, yang, null);
        await Queue.FlushAsync();
    }

    [Fact]
    public async Task WhileAYangUnitIsInFlight_NoSnapshotIsWrittenOnItsOwn_OneIsWrittenWhenTheOutcomeIsKnown()
    {
        await MarketSceneAsync();
        var gold = _player.Player.Gold;

        _player.BeginYang();
        _player.AddPoint(EPoint.GOLD, 100); // memory changes meanwhile (a drop): its snapshot waits
        _player.SavePlayerSnapshot();
        (await GoldInDatabaseAsync()).Should().Be(gold);

        _player.EndYang();
        (await GoldInDatabaseAsync()).Should().Be(gold + 100, "the snapshot that was due is written when the outcome is known");
        _player.YangInFlight.Should().Be(0);
    }

    [Fact]
    public async Task AfterAnUnknownOutcome_NothingOfThePlayerIsWrittenAgain_AndTheLogoutSaveDoesNotWait()
    {
        await MarketSceneAsync();
        var gold = _player.Player.Gold;
        _player.BeginYang();
        var logout = _player.YangSettledAsync();
        logout.IsCompleted.Should().BeFalse("the logout waits for the outcome");

        _player.EndYang(unknown: true);

        await logout.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        _player.AddPoint(EPoint.GOLD, 100);
        _player.SavePlayerSnapshot();
        (await GoldInDatabaseAsync()).Should().Be(gold, "the database may have the unit: memory is not put over it");
    }

    [Fact]
    public async Task OnceTheOutcomeIsTakenAsUnknown_NothingWaitsForItAgain()
    {
        await MarketSceneAsync();
        _player.YangWaitSeconds = 1;
        _player.BeginYang();
        await _player.YangSettledAsync(); // gives up after the second

        _player.YangSettledAsync().IsCompleted.Should().BeTrue("the logout that follows does not wait a second time");
    }

    [Fact]
    public async Task ASnapshotThatThrows_WhenTheOutcomeIsKnown_DoesNotHoldTheLogoutUp_AndTheNextSaveWritesIt()
    {
        await MarketSceneAsync();
        _player.BeginYang();
        _player.SavePlayerSnapshot(); // due
        var logout = _player.YangSettledAsync();
        _player.AddPoint(EPoint.GOLD, 100);
        MakeSnapshotsThrow();

        _player.EndYang();

        _player.YangInFlight.Should().Be(0);
        await logout.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        (await GoldInDatabaseAsync()).Should().Be(50_000);
        _player.Map = Substitute.For<IMap>(); // one that answers
        _player.SavePlayerSnapshot();
        (await GoldInDatabaseAsync()).Should().Be(50_100);
    }

    /// <summary>What a caller does after its unit ended is done, whatever the snapshot does</summary>
    [Fact]
    public async Task ASnapshotThatThrows_AfterAListing_LeavesTheItemAndTheMarketFree()
    {
        await MarketSceneAsync();
        var item = await BagItemAsync(MARKET_OK);
        var hold = HoldWrites("INSERT", "MarketListings");

        var sell = SellAsync(item, 1_000);
        await ReachedAsync(hold);
        _player.Bag.AnyBusy.Should().BeTrue();
        MakeSnapshotsThrow();
        _player.SavePlayerSnapshot(); // waits for the unit
        hold.Gate.Set();
        await ((Task)sell).ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);

        (_player.Bag.AnyBusy, _player.MarketBusy, _player.YangInFlight).Should().Be((false, false, 0));
        sell.IsCompletedSuccessfully.Should().BeTrue();
        (await ListingsAsync()).Should().ContainSingle();
    }

    /// <summary>He is dead with no restart on the spot, so a snapshot asks the map for the town, which it cannot say</summary>
    private void MakeSnapshotsThrow()
    {
        _player.Die();
        _player.Restart = default;
        _player.Map!.TownCoordinates.Returns(_ => throw new InvalidOperationException("no town"));
    }

    [Fact]
    public async Task AUnitThatIsRefused_LeavesNothingInFlight()
    {
        await MarketSceneAsync();
        await SeedBalanceAsync(5_000);
        var gold = _player.Player.Gold;
        _writeFailures.When(WriteFailures.Matches("DELETE", "MarketTakes"));

        await _market.CollectAsync(_player);

        _player.YangInFlight.Should().Be(0);
        _player.Player.Gold.Should().Be(gold);
    }

    [Fact]
    public async Task ARefusedPurchase_GivesBackWhatFitsUnderTheLimit_TheSurplusGoesToTheBalance()
    {
        await MarketSceneAsync();
        using var buyer = await BuyerAsync(5_000_000);
        var listing = await ListedAsync(1_000_000);
        var done = false;
        var updates = 0;
        _writeFailures.When(c =>
        {
            if (!WriteFailures.Matches("UPDATE", "MarketListings")(c) || ++updates != 2) return false; // the first is the hold of the purchase, the second the check of its unit
            buyer.Player.Gold = (uint)(YangLimit.Max - 1 - 300_000); // yang came in meanwhile: only 300_000 fit
            done = true;
            using var steal = c.Connection!.CreateCommand(); // and somebody else holds the listing now: the unit is refused, the session goes on
            steal.Transaction = c.Transaction;
            steal.CommandText = "UPDATE MarketListings SET HeldBy = NULL";
            steal.ExecuteNonQuery();
            return false;
        });

        await _market.BuyAsync(buyer, listing.Number, 1_000_000);

        done.Should().BeTrue();
        buyer.Player.Gold.Should().Be((uint)(YangLimit.Max - 1));
        await Queue.FlushAsync();
        (await BalanceOfAsync(BUYER_ACCOUNT)).Should().Be(700_000, "the surplus that does not fit goes to the balance, as a write of its own");
    }

    [Fact]
    public async Task ASeal_ByWhoDoesNotHoldTheListing_IsRefused_AndNothingOfItIsWritten()
    {
        await MarketSceneAsync();
        await AddListingRowsAsync(1, 0);
        var row = (await ListingsAsync()).Single();
        var repo = _scope.ServiceProvider.GetRequiredService<IMarketRepository>();
        (await repo.TryHoldAsync(row.Number, Guid.NewGuid(), MarketHoldKind.Withdraw, STORAGE_ACCOUNT, 60)).Should().NotBeNull();

        var stale = Guid.NewGuid();
        var act = async () =>
        {
            using var unit = Queue.BeginCommitUnit();
            Queue.ExpectMarketHold(PLAYER_ID, row.Number, stale, null);
            Queue.SealMarketListing(PLAYER_ID, row, stale, WriteBehindQueue.MarketSeal.Delete, null);
            Queue.AddMarketBalance(PLAYER_ID, STORAGE_ACCOUNT, 500, null);
            await unit.CommitAsync();
        };

        await act.Should().ThrowAsync<StorageConflictException>();
        (await ListingsAsync()).Should().ContainSingle();
        (await _db.MarketBalances.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
    }

    [Fact]
    public async Task TheBalance_IsOnlyAddedTo_AndTheNumberOfAListingIsNeverUsedAgain()
    {
        await MarketSceneAsync();
        Queue.AddMarketBalance(PLAYER_ID, STORAGE_ACCOUNT, 300, null);
        Queue.AddMarketBalance(PLAYER_ID, STORAGE_ACCOUNT, 200, null);
        await Queue.FlushAsync();
        (await _scope.ServiceProvider.GetRequiredService<IMarketRepository>().BalanceAsync(STORAGE_ACCOUNT)).Should().Be(500);

        await AddListingRowsAsync(2, 0);
        var numbers = (await ListingsAsync()).Select(x => x.Number).ToArray();
        await _db.MarketListings.ExecuteDeleteAsync(TestContext.Current.CancellationToken);
        await AddListingRowsAsync(1, 0);
        (await ListingsAsync()).Single().Number.Should().BeGreaterThan(numbers.Max());
    }
}

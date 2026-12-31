using System.Data.Common;
using AwesomeAssertions;
using Core.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Persistence.Extensions;

namespace Game.Tests;

/// <summary>A claim that won and then meets a busy database: the update is never run twice, and a claim that cannot be confirmed is let go of</summary>
public class MarketHoldRetryTests
{
    [Theory]
    [InlineData(2, true)] // the check after the claim is refused twice: it is tried again by itself and the claim stands
    [InlineData(100, false)] // it keeps being refused: the claim is let go of at once and the failure is told
    public async Task AFailureRightAfterTheClaim_NeverRunsTheUpdateTwice_AndNeverLeavesTheListingHeldAsync(int refusals, bool stands)
    {
        var token = TestContext.Current.CancellationToken;
        var spy = new AfterUpdateSpy { Refusals = refusals };
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().Build())
            .AddSingleton<IInterceptor>(spy)
            .AddGameDatabase()
            .Configure<DatabaseOptions>(HostingOptions.MODE_GAME, opts =>
            {
                opts.ConnectionString = $"Data Source={Guid.NewGuid():N}.testdb;";
                opts.Provider = DatabaseProvider.SQLITE;
            })
            .BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await db.Database.EnsureCreatedAsync(token);
        var now = DateTime.UtcNow;
        var listing = MarketListing.Of(new ItemInstance { Id = Guid.NewGuid(), ItemId = 1, Count = 1 });
        (listing.Number, listing.Price, listing.SellerAccountId, listing.SellerName) = (1, 1000, Guid.NewGuid(), "s");
        (listing.VisibleAt, listing.EndsAt, listing.CreatedAt, listing.State) = (now.AddMinutes(-1), now.AddDays(1), now, MarketState.Open);
        db.MarketListings.Add(listing);
        await db.SaveChangesAsync(token);
        var repo = new MarketRepository(db, null!, TimeProvider.System);
        var holder = Guid.NewGuid();

        var claim = async () => await repo.TryHoldAsync(1, holder, MarketHoldKind.Buy, Guid.NewGuid(), 30, 1000);

        if (stands)
        {
            (await claim()).Should().NotBeNull("the claim won and its check was tried again by itself");
        }
        else
        {
            await claim.Should().ThrowAsync<SqliteException>();
        }

        spy.Claims.Should().Be(1, "the update that won is never run a second time");
        var row = await db.MarketListings.AsNoTracking().SingleAsync(token);
        if (stands) row.HeldBy.Should().Be(holder);
        else
        {
            row.HeldBy.Should().BeNull("a claim that cannot be confirmed does not stay held until its time runs out");
            row.State.Should().Be(MarketState.Open);
        }
    }

    private sealed class AfterUpdateSpy : DbCommandInterceptor
    {
        public int Refusals;
        public int Claims;
        private volatile bool _claimed;

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.StartsWith("UPDATE", StringComparison.Ordinal) && command.CommandText.Contains("HeldBy", StringComparison.Ordinal) &&
                command.CommandText.Contains("\"HeldUntil\" = @", StringComparison.Ordinal) is var claim && claim)
            {
                Interlocked.Increment(ref Claims);
                _claimed = true;
            }

            return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (_claimed && command.CommandText.Contains("MarketBalances", StringComparison.Ordinal) && Interlocked.Decrement(ref Refusals) >= 0)
                throw new SqliteException("database is locked", 5);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
}

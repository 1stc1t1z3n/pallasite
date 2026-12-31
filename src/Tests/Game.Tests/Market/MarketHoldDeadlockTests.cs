#pragma warning disable VSTHRD003, CA5394 // the starting gate of the test, and a random pause to vary the timing
using AwesomeAssertions;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NSubstitute;
using Pallasite;
using Pallasite.API;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Persistence.Extensions;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// A buyer claims a listing while the unit of a sale (the listing row first, then the first balance row of an account) commits:
/// the claim reads the balance of the buyer to see whether staff hold it, and that read must not lock the gap of the
/// balances table, or the two wait for each other and the database kills one (a deadlock, seen on MySQL)
/// </summary>
public class MarketHoldDeadlockTests(TestDatabases databases)
{
    private const int Pairs = 100;

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task AClaimWhileASaleCommits_NeverDeadlocksAsync(DatabaseProvider provider)
    {
        var token = TestContext.Current.CancellationToken;
        var connectionString = await databases.CreateAsync(provider);
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().Build())
            .AddGameDatabase()
            .Configure<DatabaseOptions>(HostingOptions.MODE_GAME, opts =>
            {
                opts.ConnectionString = connectionString;
                opts.Provider = provider;
            })
            .BuildServiceProvider();
        await using (var setup = services.CreateAsyncScope())
        {
            var db = setup.ServiceProvider.GetRequiredService<GameDbContext>();
            await db.Database.EnsureCreatedAsync(token);
            var now = DateTime.UtcNow;
            for (uint n = 1; n <= Pairs; n++)
            {
                var item = new Pallasite.API.Core.Models.ItemInstance { Id = Guid.NewGuid(), ItemId = 1, Count = 1 };
                var listing = MarketListing.Of(item);
                listing.Number = n;
                listing.Price = 1000;
                listing.SellerAccountId = Guid.NewGuid();
                listing.SellerName = "s";
                listing.VisibleAt = now.AddMinutes(-1);
                listing.EndsAt = now.AddDays(1);
                listing.CreatedAt = now;
                listing.State = MarketState.Open;
                db.MarketListings.Add(listing);
            }

            await db.SaveChangesAsync(token);
        }

        var failures = new List<string>();
        var winners = 0;
        for (uint n = 1; n <= Pairs; n++)
        {
            var number = n;
            var go = new TaskCompletionSource();
            async Task<bool> ClaimAsync(Guid account)
            {
                await Task.Yield();
                try
                {
                    await using var scope = services.CreateAsyncScope();
                    await go.Task;
                    var repo = new MarketRepository(scope.ServiceProvider.GetRequiredService<GameDbContext>(), null!, TimeProvider.System);
                    return await repo.TryHoldAsync(number, Guid.NewGuid(), MarketHoldKind.Buy, account, 30, 1000) is not null;
                }
                catch (Exception e)
                {
                    lock (failures) failures.Add($"{number}: {e.GetType().Name}: {e.Message}");
                    return false;
                }
            }

            async Task<bool> SaleUnitAsync()
            {
                await Task.Yield();
                try
                {
                    await using var scope = services.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
                    await go.Task;
                    await using var tx = await db.Database.BeginTransactionAsync(token);
                    await db.MarketListings.Where(x => x.Number == number).ExecuteUpdateAsync(x => x.SetProperty(l => l.Announced, true), token);
                    await Task.Delay(Random.Shared.Next(0, 4), token);
                    var seller = Guid.NewGuid();
                    if (await db.MarketBalances.Where(x => x.AccountId == seller).ExecuteUpdateAsync(x => x.SetProperty(m => m.Yang, 1), token) == 0)
                    {
                        db.MarketBalances.Add(new MarketBalance { AccountId = seller, Yang = 1, UpdatedAt = DateTime.UtcNow });
                        await db.SaveChangesAsync(token);
                    }

                    await tx.CommitAsync(token);
                    return false;
                }
                catch (Exception e)
                {
                    lock (failures) failures.Add($"unit {number}: {e.GetType().Name}: {e.Message}");
                    return false;
                }
            }

            var first = ClaimAsync(Guid.NewGuid());
            var second = SaleUnitAsync();
            go.SetResult();
            winners += await first ? 1 : 0;
            await second;
        }

        failures.Should().BeEmpty("a lost race is an ordinary answer (taken), not a database error");
        winners.Should().Be(Pairs, "every claim wins: the sale unit only touched the row");
    }
}

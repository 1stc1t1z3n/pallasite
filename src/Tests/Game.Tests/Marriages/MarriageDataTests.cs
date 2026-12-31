using AwesomeAssertions;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Persistence.Extensions;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

/// <summary>CG-10, part M1: the table of the pairs, on each provider the migrations are written for (docs/design/social/marriage.md)</summary>
public class MarriageDataTests(TestDatabases databases)
{
    private static readonly DateTime Now = new(2026, 12, 26, 12, 0, 0, DateTimeKind.Utc);

    private static Player NewPlayer(uint id, string name) => new()
    {
        Id = id, AccountId = Guid.NewGuid(), Slot = (byte)(id % 4), Name = name, Empire = EEmpire.SHINSOO, CreatedAt = default, UpdatedAt = default,
        PlayerClass = 0, SkillGroup = 0, PlayTime = 0, Level = 30, Experience = 0, Gold = 0, St = 0, Ht = 0, Dx = 0,
        Iq = 0, PositionX = 0, PositionY = 0, Health = 1, Mana = 1, Stamina = 0, BodyPart = 0, HairPart = 0, GivenStatusPoints = 0,
        AvailableStatusPoints = 0, AvailableSkillPoints = 0
    };

    private async Task<ServiceProvider> OpenAsync(DatabaseProvider provider)
    {
        var connectionString = await databases.CreateAsync(provider);
        var services = new ServiceCollection()
            .AddLogging(x => x.ClearProviders().SetMinimumLevel(LogLevel.Warning))
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().Build())
            .AddGameDatabase()
            .Configure<DatabaseOptions>(HostingOptions.MODE_GAME, opts =>
            {
                opts.ConnectionString = connectionString;
                opts.Provider = provider;
            })
            .BuildServiceProvider();
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
            db.Players.AddRange(NewPlayer(9001, "Anna"), NewPlayer(9002, "Bruno"), NewPlayer(9003, "Carla"));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        return services;
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task TwoThatLoseTheSameCeremonyAtOnce_NoteWhatIsOwedOnceAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = await OpenAsync(provider);
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            var row = Marriage.Engage(9001, 9002, Now);
            (row.CeremonyUntil, row.AskerId, row.PaidYang) = (Now.AddHours(1), 9002u, 100);
            db.Marriages.Add(row);
            await db.SaveChangesAsync(ct);
        }

        // both have read the row before either removes it: the order that must not note it twice
        await using var first = services.CreateAsyncScope();
        await using var second = services.CreateAsyncScope();
        var contexts = new[] { first, second }.Select(x => x.ServiceProvider.GetRequiredService<GameDbContext>()).ToList();
        var read = new List<Marriage>();
        foreach (var db in contexts) read.Add(await db.Marriages.AsNoTracking().SingleAsync(ct));

        await Task.WhenAll(contexts.Zip(read).Select(x => Task.Run(async () =>
        {
            var (db, lost) = x;
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            await MarriageRefund.RemoveAndOweAsync(db, lost, [9002], fromDeletion: false, ct);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }, ct)));

        await using var after = services.CreateAsyncScope();
        var owed = await after.ServiceProvider.GetRequiredService<GameDbContext>().MarriageRefunds.AsNoTracking().ToListAsync(ct);
        owed.Select(x => (x.PlayerId, x.Ring, x.Yang)).Should().BeEquivalentTo([(9002u, true, 0L), (9002u, false, 100L)]);
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task ARow_IsSavedWithEveryColumn_AndEachCharacterIsInOneRowAtMostAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = await OpenAsync(provider);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var row = Marriage.Engage(9002, 9001, Now);
        row.MarriedAt = Now.AddHours(1);
        row.CeremonyUntil = Now.AddHours(2);
        row.FightUnits = Marriage.MaxFightUnits;
        row.State = MarriageState.Married;
        db.Marriages.Add(row);
        await db.SaveChangesAsync(ct);

        var read = await db.Marriages.AsNoTracking().SingleAsync(ct);
        (read.LowPlayerId, read.HighPlayerId, read.State).Should().Be((9001u, 9002u, MarriageState.Married));
        (read.EngagedAt, read.MarriedAt, read.CeremonyUntil, read.FightUnits).Should().Be((Now, Now.AddHours(1), Now.AddHours(2), Marriage.MaxFightUnits));

        db.Marriages.Add(Marriage.Engage(9001, 9003, Now));
        var second = async () => await db.SaveChangesAsync(ct);
        await second.Should().ThrowAsync<DbUpdateException>("9001 is already the lower one of a row");
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task DeletingACharacter_DeletesItsPair_AndOnlyItsPairAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = await OpenAsync(provider);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        db.Marriages.Add(Marriage.Engage(9001, 9002, Now));
        await db.SaveChangesAsync(ct);

        await db.Players.Where(x => x.Id == 9003).ExecuteDeleteAsync(ct);
        (await db.Marriages.CountAsync(ct)).Should().Be(1, "a stranger's deletion changes nothing");
        await db.Players.Where(x => x.Id == 9002).ExecuteDeleteAsync(ct);

        (await db.Marriages.CountAsync(ct)).Should().Be(0, "the pair goes with either of its characters");
        (await db.Players.CountAsync(x => x.Id == 9001, ct)).Should().Be(1, "the other character stays");
    }
}

using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Pallasite;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.Persistence.Extensions;
using Serilog;
using Pallasite.Tests;

namespace Game.Tests;

/// <param name="databases">MySQL and PostgreSQL databases on the containers of the test process</param>
public class MigrateTests(TestDatabases databases)
{
    [Fact]
    public async Task MysqlAsync()
    {
        await ExecuteMigrateAsync(DatabaseProvider.MYSQL, await databases.CreateAsync(DatabaseProvider.MYSQL));
        Assert.True(true);
    }

    [Fact]
    public async Task PostgresqlAsync()
    {
        await ExecuteMigrateAsync(DatabaseProvider.POSTGRESQL, await databases.CreateAsync(DatabaseProvider.POSTGRESQL));
        Assert.True(true);
    }

    [Fact]
    public async Task SqliteAsync()
    {
        var fileName = $"{Guid.NewGuid()}.testdb";
        await ExecuteMigrateAsync(DatabaseProvider.SQLITE, $"Data Source={fileName};");
        Assert.True(true);
    }

    /// <summary>
    /// S2-56: a database of the previous release (0.1.0, the last migration it had) with a played character and an item
    /// gets every migration since, on each provider, and keeps its data. The model of the code must also match the
    /// migrations of the provider (a migration forgotten for one provider shows here, with the provider named).
    /// Rollback plan: the Down of each migration is tested with its own test; a failed upgrade is undone by restoring
    /// the backup taken before it.
    /// </summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task FromThePreviousRelease_WithData_EveryMigrationAppliesAndKeepsItAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var migrations = db.Database.GetMigrations().ToList();
        var release = migrations.Single(x => x.EndsWith("_AlterPlayerQuickSlotValueByte", StringComparison.Ordinal));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(release, ct);

        var q = provider == DatabaseProvider.MYSQL ? '`' : '"';
        var id = Guid.NewGuid();
        await db.Players.Where(x => x.Id == 1).ExecuteUpdateAsync(x => x.SetProperty(p => p.Gold, 777u), ct);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO 'Items' ('Id', 'PlayerId', 'ItemId', 'Window', 'Position', 'Count') VALUES ({0}, 1, 10, 1, 3, 1)"
                .Replace('\'', q), [id], ct);

        await migrator.MigrateAsync(null, ct); // a failing migration names itself in the exception and the log

        Assert.Empty(await db.Database.GetPendingMigrationsAsync(ct));
        Assert.False(db.Database.HasPendingModelChanges(), $"the {provider} migrations do not match the model");
        Assert.Equal(777u, await db.Players.Where(x => x.Id == 1).Select(x => x.Gold).SingleAsync(ct));
        var item = await db.Items.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.ItemId, x.Position, x.Count })
            .SingleAsync(ct);
        Assert.Equal((10u, 3u, (byte)1), (item.ItemId, item.Position, item.Count));
    }

    /// <summary>
    /// F2-01: adding the socket and bonus columns keeps the items there were (with no bonuses), and going back
    /// down and up again keeps them too.
    /// </summary>
    [Fact]
    public async Task SqliteItemSocketsAndBonuses_UpAndDown_KeepsTheItemsAsync()
    {
        const string before = "20261220000316_AddPlayerRandomHpSp";
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(DatabaseProvider.SQLITE, $"Data Source={Guid.NewGuid()}.testdb;");
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(before, ct);
        var id = Guid.NewGuid();
        var text = id.ToString().ToUpperInvariant(); // how EF keeps a Guid in SQLite
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO Items (Id, PlayerId, ItemId, Window, Position, Count) VALUES ({text}, 1, 10, 1, 3, 1)", ct);

        await migrator.MigrateAsync(null, ct);
        var item = await db.Items.AsNoTracking().Where(x => x.Id == id).SelectInstance().SingleAsync(ct);
        Assert.Equal((10u, 3u, (byte)1), (item.ItemId, item.Position, item.Count));
        Assert.Equal([0, 0, 0], item.Sockets);
        Assert.All(item.Attributes, x => Assert.Equal(default, x));
        await db.Items.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(i => i.AttrType0, (byte)1), ct);

        await migrator.MigrateAsync(before, ct);
        await migrator.MigrateAsync(null, ct);
        Assert.Equal(10u, await db.Items.Where(x => x.Id == id).Select(x => x.ItemId).SingleAsync(ct));
    }

    /// <summary>
    /// The session number column joins a database with characters: they keep their data and start at 0 (a character
    /// never selected, whose writes carry 0), and the migration goes down and up again. Rollback plan: the Down of
    /// the migration drops the column; no application code of an older version reads it.
    /// </summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task SessionNumber_JoinsExistingCharacters_UpAndDown_KeepsThemAsync(DatabaseProvider provider)
    {
        var before = provider switch
        {
            DatabaseProvider.SQLITE => "20261220160000_AddGrandMasterReads",
            DatabaseProvider.MYSQL => "20261220160002_AddGrandMasterReads",
            _ => "20261220160004_AddGrandMasterReads",
        };
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(before, ct);
        // the seeded character, with data of a played one (the column does not exist yet: only Gold is touched)
        await db.Players.Where(x => x.Id == 1).ExecuteUpdateAsync(x => x.SetProperty(p => p.Gold, 12345u), ct);

        await migrator.MigrateAsync(null, ct);
        var row = await db.Players.AsNoTracking().Where(x => x.Id == 1).Select(x => new { x.Gold, x.SessionNumber })
            .SingleAsync(ct);
        Assert.Equal((12345u, 0L), (row.Gold, row.SessionNumber));
        await db.Players.Where(x => x.Id == 1).ExecuteUpdateAsync(x => x.SetProperty(p => p.SessionNumber, 7L), ct);

        await migrator.MigrateAsync(before, ct);
        Assert.Equal(12345u, await db.Players.Where(x => x.Id == 1).Select(x => x.Gold).SingleAsync(ct));
        await migrator.MigrateAsync(null, ct);
        row = await db.Players.AsNoTracking().Where(x => x.Id == 1).Select(x => new { x.Gold, x.SessionNumber })
            .SingleAsync(ct);
        Assert.Equal((12345u, 0L), (row.Gold, row.SessionNumber));
    }

    /// <summary>
    /// The GM command log table joins a database with data: nothing else changes, and the migration goes down and up
    /// again. Rollback plan: the Down drops the table (the log is lost, nothing else reads it).
    /// </summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task GmCommandLog_UpAndDown_KeepsTheRestAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var migrations = db.Database.GetMigrations().ToList();
        var before = migrations[migrations.FindIndex(x => x.EndsWith("_AddGmCommandLog", StringComparison.Ordinal)) - 1];
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(before, ct);
        await db.Players.Where(x => x.Id == 1).ExecuteUpdateAsync(x => x.SetProperty(p => p.Gold, 4321u), ct);

        await migrator.MigrateAsync(null, ct);
        Assert.Equal(0, await db.GmCommandLog.CountAsync(ct));
        db.GmCommandLog.Add(new GmCommandLogEntry
        {
            OccurredAt = DateTime.UtcNow, AccountId = Guid.NewGuid(), PlayerId = 1, PlayerName = "Admin",
            Command = "kick", Arguments = "x", Result = GmCommandResult.EXECUTED,
        });
        await db.SaveChangesAsync(ct);
        Assert.Equal(1, await db.GmCommandLog.CountAsync(ct));

        await migrator.MigrateAsync(before, ct);
        Assert.Equal(4321u, await db.Players.Where(x => x.Id == 1).Select(x => x.Gold).SingleAsync(ct));
        await migrator.MigrateAsync(null, ct);
        Assert.Equal(0, await db.GmCommandLog.CountAsync(ct));
    }

    /// <summary>
    /// The guild wars table and then its kill counts join a database with guilds: nothing else changes, and both
    /// migrations go down (the Down of the first drops the table and the ladder columns, the second the counts) and up
    /// again. Rollback plan: the wars and their counts are lost, the guilds keep their name and members.
    /// </summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task GuildWars_UpAndDown_KeepTheGuildsAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var migrations = db.Database.GetMigrations().ToList();
        var wars = migrations.FindIndex(x => x.EndsWith("_AddGuildWars", StringComparison.Ordinal));
        var kills = migrations.FindIndex(x => x.EndsWith("_AddGuildWarKills", StringComparison.Ordinal));
        Assert.True(wars >= 0 && kills > wars);
        var migrator = db.GetService<IMigrator>();

        await migrator.MigrateAsync(null, ct);
        var now = DateTime.UtcNow;
        db.Guilds.AddRange(
            new Guild { Name = "Alpha", OwnerId = 1, MaxMemberCount = 10, CreatedAt = now, UpdatedAt = now },
            new Guild { Name = "Bravo", OwnerId = 1, MaxMemberCount = 10, CreatedAt = now, UpdatedAt = now });
        await db.SaveChangesAsync(ct);
        var a = await db.Guilds.Where(x => x.Name == "Alpha").Select(x => x.Id).SingleAsync(ct);
        var b = await db.Guilds.Where(x => x.Name == "Bravo").Select(x => x.Id).SingleAsync(ct);
        db.GuildWars.Add(new GuildWar
        {
            GuildAId = a, GuildBId = b, DeclaredBy = a, Status = GuildWarStatus.Ended, DeclaredAt = now, ExpiresAt = now,
            ScoreA = 9, ScoreB = 3, KillsA = 5, KillsB = 2,
        });
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        await migrator.MigrateAsync(migrations[kills - 1], ct); // the counts go, the war stays
        Assert.Equal(9, await db.GuildWars.Select(x => x.ScoreA).SingleAsync(ct));

        await migrator.MigrateAsync(migrations[wars - 1], ct); // the table and the ladder columns go
        Assert.Equal(["Alpha", "Bravo"], await db.Guilds.OrderBy(x => x.Name).Select(x => x.Name).ToArrayAsync(ct));

        await migrator.MigrateAsync(null, ct);
        Assert.Equal(0, await db.GuildWars.CountAsync(ct));
        Assert.Equal(1000, await db.Guilds.Where(x => x.Name == "Alpha").Select(x => x.LadderPoints).SingleAsync(ct));
        Assert.False(db.Database.HasPendingModelChanges(), $"the {provider} migrations do not match the model");
    }

    /// <summary>
    /// The guild skill levels and the spirit join a database with guilds, on each provider: an old guild reads as full (no spirit saved) with
    /// every skill at 0 and keeps its name and level, and the migration goes down and up again. Rollback plan: the levels and the spirit are
    /// lost (the guild is full again and has all its points free), nothing else reads them.
    /// </summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task GuildSkills_OldGuildReadsFullWithNoSkill_UpAndDownAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var migrations = db.Database.GetMigrations().ToList();
        var skills = migrations.FindIndex(x => x.EndsWith("_AddGuildSkills", StringComparison.Ordinal));
        Assert.True(skills > 0);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(migrations[skills - 1], ct);
        var q = provider == DatabaseProvider.MYSQL ? '`' : '"';
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO 'Guilds' ('Name', 'OwnerId', 'Level', 'Experience', 'MaxMemberCount', 'Gold', 'LadderPoints', 'Wins', 'Draws', 'Losses') VALUES ({0}, 1, 6, 0, 10, 0, 1000, 0, 0, 0)"
                .Replace('\'', q), ["Old"], ct);

        await migrator.MigrateAsync(null, ct);
        var row = await db.Guilds.AsNoTracking().Where(x => x.Name == "Old")
            .Select(x => new { x.Level, x.Spirit, x.SkillBlood, x.SkillBenediction, x.SkillArmour, x.SkillAcceleration, x.SkillWrath, x.SkillCasting })
            .SingleAsync(ct);
        Assert.Equal((byte)6, row.Level);
        Assert.Null(row.Spirit); // full: the maximum of its level
        Assert.Equal(0, row.SkillBlood + row.SkillBenediction + row.SkillArmour + row.SkillAcceleration + row.SkillWrath + row.SkillCasting);
        await db.Guilds.Where(x => x.Name == "Old").ExecuteUpdateAsync(x => x.SetProperty(g => g.Spirit, 250).SetProperty(g => g.SkillBlood, (byte)3), ct);

        await migrator.MigrateAsync(migrations[skills - 1], ct);
        Assert.Equal((byte)6, await db.Guilds.Where(x => x.Name == "Old").Select(x => x.Level).SingleAsync(ct));
        await migrator.MigrateAsync(null, ct);
        Assert.Null(await db.Guilds.Where(x => x.Name == "Old").Select(x => x.Spirit).SingleAsync(ct));
        Assert.False(db.Database.HasPendingModelChanges(), $"the {provider} migrations do not match the model");
    }

    /// <summary>
    /// The scores of the features (AR-04) join a database with characters, on each provider: nothing else changes, a score goes with its
    /// character, and the migration goes down and up again. Rollback plan: the scores are lost, nothing else reads them.
    /// </summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task PlayerScores_UpAndDown_KeepTheCharactersAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var migrations = db.Database.GetMigrations().ToList();
        var scores = migrations.FindIndex(x => x.EndsWith("_AddPlayerScores", StringComparison.Ordinal));
        Assert.EndsWith("_AddMarketSales", migrations[scores - 1], StringComparison.Ordinal);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(migrations[scores - 1], ct);
        await db.Players.Where(x => x.Id == 1).ExecuteUpdateAsync(x => x.SetProperty(p => p.Gold, 4321u), ct);

        await migrator.MigrateAsync(null, ct);
        db.PlayerScores.Add(new PlayerScore { Feature = "arena", List = "points", PlayerId = 1, Value = 1016 });
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        await migrator.MigrateAsync(migrations[scores - 1], ct);
        Assert.Equal(4321u, await db.Players.Where(x => x.Id == 1).Select(x => x.Gold).SingleAsync(ct));
        await migrator.MigrateAsync(null, ct);
        Assert.Equal(0, await db.PlayerScores.CountAsync(ct));
        Assert.False(db.Database.HasPendingModelChanges(), $"the {provider} migrations do not match the model");

        db.PlayerScores.Add(new PlayerScore { Feature = "arena", List = "points", PlayerId = 1, Value = 1000 });
        await db.SaveChangesAsync(ct);
        await db.PermissionUsers.Where(x => x.PlayerId == 1).ExecuteDeleteAsync(ct);
        await db.Players.Where(x => x.Id == 1).ExecuteDeleteAsync(ct);
        Assert.Equal(0, await db.PlayerScores.CountAsync(ct));
    }

    /// <summary>
    /// The recent entries of the features (the arena's last matches) join a database that has characters and scores, on each provider: nothing else
    /// changes, an entry goes with its character, and the migration goes down and up again. Rollback plan: the entries are lost (the table is dropped), the
    /// scores and everything else stay; nothing else reads them.
    /// </summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task PlayerScoreEntries_UpAndDown_KeepTheCharactersAndTheScoresAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var migrations = db.Database.GetMigrations().ToList();
        var entries = migrations.FindIndex(x => x.EndsWith("_AddPlayerScoreEntries", StringComparison.Ordinal));
        var before = migrations[entries - 1];
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(before, ct);
        await db.Players.Where(x => x.Id == 1).ExecuteUpdateAsync(x => x.SetProperty(p => p.Gold, 4321u), ct);
        db.PlayerScores.Add(new PlayerScore { Feature = "arena", List = "points-50-1", PlayerId = 1, Value = 1016 });
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        await migrator.MigrateAsync(null, ct);
        Assert.Equal(1016, await db.PlayerScores.Select(x => x.Value).SingleAsync(ct));
        db.PlayerScoreEntries.Add(new PlayerScoreEntry { Feature = "arena", List = "last-50-1", PlayerId = 1, OtherId = 99, At = DateTime.UtcNow, Points = 16, Outcome = 0 });
        await db.SaveChangesAsync(ct); // the other character (99) does not exist: an entry outlives it
        db.ChangeTracker.Clear();

        await migrator.MigrateAsync(before, ct);
        Assert.Equal(4321u, await db.Players.Where(x => x.Id == 1).Select(x => x.Gold).SingleAsync(ct));
        Assert.Equal(1016, await db.PlayerScores.Select(x => x.Value).SingleAsync(ct));
        await migrator.MigrateAsync(null, ct);
        Assert.Equal(0, await db.PlayerScoreEntries.CountAsync(ct));
        Assert.False(db.Database.HasPendingModelChanges(), $"the {provider} migrations do not match the model");

        db.PlayerScoreEntries.Add(new PlayerScoreEntry { Feature = "arena", List = "last-50-1", PlayerId = 1, OtherId = 2, At = DateTime.UtcNow, Points = -16, Outcome = 1 });
        await db.SaveChangesAsync(ct);
        await db.PermissionUsers.Where(x => x.PlayerId == 1).ExecuteDeleteAsync(ct);
        await db.Players.Where(x => x.Id == 1).ExecuteDeleteAsync(ct);
        Assert.Equal(0, await db.PlayerScoreEntries.CountAsync(ct));
    }

    /// <summary>
    /// The cells of a storage become unique. A database that already has two items in one cell is not refused: the older keeps the cell, the
    /// other is parked outside the grid (nothing is deleted), on each provider. The index then refuses a double cell, and the migration
    /// goes down and up again.
    /// </summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task StorageCellIndex_ParksDuplicates_ThenRefusesNewOnes_UpAndDownAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var migrations = db.Database.GetMigrations().ToList();
        var before = migrations[migrations.FindIndex(x => x.EndsWith("_AddStorageCellIndex", StringComparison.Ordinal)) - 1];
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(before, ct);

        var account = Guid.NewGuid();
        var (oldest, newer, alone) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var q = provider == DatabaseProvider.MYSQL ? '`' : '"';
        async Task InsertAsync(Guid id, uint position, int minute) => await db.Database.ExecuteSqlRawAsync(
            ("INSERT INTO 'StorageItems' ('Id', 'AccountId', 'Position', 'ItemId', 'Count', 'Socket0', 'Socket1', 'Socket2', " +
             "'AttrType0', 'AttrValue0', 'AttrType1', 'AttrValue1', 'AttrType2', 'AttrValue2', 'AttrType3', 'AttrValue3', " +
             "'AttrType4', 'AttrValue4', 'AttrType5', 'AttrValue5', 'AttrType6', 'AttrValue6', 'CreatedAt', 'UpdatedAt') VALUES " +
             "({0}, {1}, {2}, 10, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, {3}, {3})").Replace('\'', q),
            [id, account, position, new DateTime(2026, 1, 1, 0, minute, 0, DateTimeKind.Utc)], ct);
        await InsertAsync(newer, 5, 2);
        await InsertAsync(oldest, 5, 1);
        await InsertAsync(alone, 6, 3);

        await migrator.MigrateAsync(null, ct);
        Assert.False(db.Database.HasPendingModelChanges(), $"the {provider} migrations do not match the model");
        var rows = await db.StorageItems.AsNoTracking().Where(x => x.AccountId == account).ToDictionaryAsync(x => x.Id, x => x.Position, ct);
        Assert.Equal(3, rows.Count);
        Assert.Equal(5u, rows[oldest]);
        Assert.Equal(6u, rows[alone]);
        Assert.True(rows[newer] > 135, "the duplicate is parked outside the grid");

        db.StorageItems.Add(new StorageItem
        {
            Id = Guid.NewGuid(), AccountId = account, Position = 5, ItemId = 10, Count = 1, CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        db.ChangeTracker.Clear();

        await migrator.MigrateAsync(before, ct);
        await migrator.MigrateAsync(null, ct);
        Assert.Equal(3, await db.StorageItems.CountAsync(x => x.AccountId == account, ct));
    }


    /// <summary>
    /// The market tables join a database with data and go away again (the rest is kept), and the number of a listing is never used
    /// again, even when the newest listing is deleted: on SQLite that needs AUTOINCREMENT, which EF asks for with an annotation.
    /// </summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Market_UpAndDown_KeepsTheRest_AndNumbersAreNeverReusedAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var migrations = db.Database.GetMigrations().ToList();
        var before = migrations[migrations.FindIndex(x => x.EndsWith("_AddMarket", StringComparison.Ordinal)) - 1];
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(before, ct);
        await db.Players.Where(x => x.Id == 1).ExecuteUpdateAsync(x => x.SetProperty(p => p.Gold, 4321u), ct);

        await migrator.MigrateAsync(null, ct);
        var now = DateTime.UtcNow;
        MarketListing NewListing() => new()
        {
            ItemId = Guid.NewGuid(), Vnum = 10, Count = 1, Price = 1000, ListingFee = 10, SellerAccountId = Guid.NewGuid(),
            SellerPlayerId = 1, SellerName = "Seller", VisibleAt = now, EndsAt = now.AddDays(1), CreatedAt = now,
        };

        var first = NewListing();
        var second = NewListing();
        db.MarketListings.AddRange(first, second);
        await db.SaveChangesAsync(ct);
        Assert.True(first.Number > 0 && second.Number > first.Number);

        await db.MarketListings.ExecuteDeleteAsync(ct); // the newest row goes too: its number still must not come back
        var third = NewListing();
        db.MarketListings.Add(third);
        await db.SaveChangesAsync(ct);
        Assert.True(third.Number > second.Number, $"{provider} reused the number {third.Number}");
        Assert.False(db.Database.HasPendingModelChanges(), $"the {provider} migrations do not match the model");

        await migrator.MigrateAsync(before, ct);
        Assert.Equal(4321u, await db.Players.Where(x => x.Id == 1).Select(x => x.Gold).SingleAsync(ct));
        await migrator.MigrateAsync(null, ct);
        Assert.Equal(0, await db.MarketListings.CountAsync(ct));
    }

    /// <summary>
    /// The mark of a new name and the table of the changes (S2-136) join a database with data and go away again. The unique index of
    /// the names is SQL, not in the model: SQLite loses it if Down rebuilds the table
    /// </summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task NameChange_UpAndDown_KeepsThePlayersAndTheNameIndexAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var migrations = db.Database.GetMigrations().ToList();
        var before = migrations[migrations.FindIndex(x => x.EndsWith("_AddNameChange", StringComparison.Ordinal)) - 1];
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(before, ct);
        await db.Players.Where(x => x.Id == 1).ExecuteUpdateAsync(x => x.SetProperty(p => p.Gold, 4321u), ct);

        var sql = db.GetService<ISqlGenerationHelper>();
        var type = db.Model.FindEntityType(typeof(Player))!;
        var table = sql.DelimitIdentifier(type.GetTableName()!);
        string Column(string property) => sql.DelimitIdentifier(type.FindProperty(property)!.GetColumnName());
        // a second character, the columns of before the migration: a copy of the seeded one
        var columns = type.GetProperties().Where(p => p.Name is not (nameof(Player.MustChangeName) or nameof(Player.NameChangedAt)))
            .Select(p => p.Name).ToArray();
        var values = columns.Select(c => c switch
        {
            nameof(Player.Id) => "2",
            nameof(Player.Name) => "'Dois'",
            nameof(Player.Slot) => "1",
            _ => Column(c),
        });
        var insert = $"INSERT INTO {table} ({string.Join(", ", columns.Select(Column))}) SELECT {string.Join(", ", values)} FROM {table} WHERE {Column(nameof(Player.Id))} = 1";
        await db.Database.ExecuteSqlRawAsync(insert, ct);
        var twin = $"UPDATE {table} SET {Column(nameof(Player.Name))} = 'ADMIN' WHERE {Column(nameof(Player.Id))} = 2";

        await migrator.MigrateAsync(null, ct);
        db.PlayerNameChanges.Add(new PlayerNameChange
        {
            PlayerId = 1, AccountId = Guid.NewGuid(), OldName = "Antes", NewName = "Admin", At = DateTime.UtcNow, ReservedUntil = DateTime.UtcNow,
        });
        await db.SaveChangesAsync(ct);
        Assert.Equal("antes", await db.PlayerNameChanges.Select(x => x.OldNameKey).SingleAsync(ct));
        await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(twin, ct));
        Assert.False(db.Database.HasPendingModelChanges(), $"the {provider} migrations do not match the model");

        await migrator.MigrateAsync(before, ct);
        await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(twin, ct)); // the name index is still there
        await migrator.MigrateAsync(null, ct);
        Assert.Equal(4321u, await db.Players.Where(x => x.Id == 1).Select(x => x.Gold).SingleAsync(ct));
        Assert.False((await db.Players.AsNoTracking().SingleAsync(x => x.Id == 1, ct)).MustChangeName);
        await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(twin, ct));
    }

    /// <summary>The table of names waiting to leave the staff logs joins a database with data and goes away again, and the rest is kept</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task NameScrubs_UpAndDown_KeepsTheRestAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var migrations = db.Database.GetMigrations().ToList();
        var before = migrations[migrations.FindIndex(x => x.EndsWith("_AddNameScrubs", StringComparison.Ordinal)) - 1];
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(before, ct);
        await db.Players.Where(x => x.Id == 1).ExecuteUpdateAsync(x => x.SetProperty(p => p.Gold, 4321u), ct);

        await migrator.MigrateAsync(null, ct);
        db.PendingNameScrubs.Add(new PendingNameScrub { Id = Guid.NewGuid(), Name = "Gone1", CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        Assert.Equal(1, await db.PendingNameScrubs.CountAsync(ct));
        Assert.False(db.Database.HasPendingModelChanges(), $"the {provider} migrations do not match the model");

        await migrator.MigrateAsync(before, ct);
        Assert.Equal(4321u, await db.Players.Where(x => x.Id == 1).Select(x => x.Gold).SingleAsync(ct));
        await migrator.MigrateAsync(null, ct);
        Assert.Equal(0, await db.PendingNameScrubs.CountAsync(ct));
    }

    /// <summary>The hold of a market listing on each provider: the database's clock, one winner, and a hold that is not let go opens by itself</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task MarketHold_OneWinner_AndItExpires_OnEveryProviderAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await db.Database.MigrateAsync(ct);
        var repo = new MarketRepository(db, null!, TimeProvider.System);
        var now = await repo.NowAsync();
        Assert.True(Math.Abs((now - DateTime.UtcNow).TotalMinutes) < 5, $"the database clock of {provider} is far from UTC: {now:o}");

        var seller = Guid.NewGuid();
        var listing = new MarketListing
        {
            ItemId = Guid.NewGuid(), Vnum = 10, Count = 1, Price = 1000, ListingFee = 10, SellerAccountId = seller, SellerPlayerId = 1,
            SellerName = "Seller", VisibleAt = now, EndsAt = now.AddDays(1), CreatedAt = now,
        };
        db.MarketListings.Add(listing);
        await db.SaveChangesAsync(ct);

        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        // a long hold: a slow machine cannot let it end between the two refusals
        Assert.NotNull(await repo.TryHoldAsync(listing.Number, a, MarketHoldKind.Withdraw, seller, 60));
        Assert.Null(await repo.TryHoldAsync(listing.Number, b, MarketHoldKind.Withdraw, seller, 60));
        Assert.Null(await repo.TryHoldAsync(listing.Number, b, MarketHoldKind.Withdraw, Guid.NewGuid(), 60)); // not the seller
        // the hold ends: its end is put in the past by the clock of the database, instead of waiting for it
        var past = (await repo.NowAsync()).AddSeconds(-1);
        await db.MarketListings.Where(x => x.Number == listing.Number).ExecuteUpdateAsync(x => x.SetProperty(l => l.HeldUntil, (DateTime?)past), ct);
        Assert.NotNull(await repo.TryHoldAsync(listing.Number, b, MarketHoldKind.Withdraw, seller, 60));
    }

    /// <summary>The sales table and the takes (ME3) join a database that has the market and go away again, on each provider</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task MarketSalesAndTakes_UpAndDown_KeepTheMarketAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var migrations = db.Database.GetMigrations().ToList();
        var before = migrations[migrations.FindIndex(x => x.EndsWith("_AddMarketSales", StringComparison.Ordinal)) - 1];
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(before, ct);
        var seller = Guid.NewGuid();
        // by SQL: the model has columns (the staff hold) that this old schema does not have yet
        var q = provider == DatabaseProvider.MYSQL ? "`" : "\"";
#pragma warning disable EF1003 // only the quote character differs by provider; the values are parameters
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO " + q + "MarketBalances" + q + " (" + q + "AccountId" + q + ", " + q + "Yang" + q + ", " + q + "UpdatedAt" + q + ") VALUES ({0}, {1}, {2})", [seller, 5_000_000_000, DateTime.UtcNow], ct);
#pragma warning restore EF1003
        db.ChangeTracker.Clear();

        await migrator.MigrateAsync(null, ct);
        db.MarketSales.Add(new MarketSale { At = DateTime.UtcNow, Vnum = 1, Count = 1, Price = 100, SellerAccountId = seller, BuyerAccountId = Guid.NewGuid() });
        db.MarketTakes.Add(new MarketTake { Id = Guid.NewGuid(), AccountId = seller, Yang = 10, EndsAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        Assert.Equal(5_000_000_000, await db.MarketBalances.Where(x => x.AccountId == seller).Select(x => x.Yang).SingleAsync(ct));
        db.ChangeTracker.Clear();

        await migrator.MigrateAsync(before, ct);
        Assert.Equal(5_000_000_000, await db.MarketBalances.Where(x => x.AccountId == seller).Select(x => x.Yang).SingleAsync(ct));
    }

    /// <summary>The notice flag of the box (ME4) goes and comes back on each provider, with the listings kept</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task MarketLimits_UpAndDown_KeepTheListingsAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var migrations = db.Database.GetMigrations().ToList();
        var before = migrations[migrations.FindIndex(x => x.EndsWith("_AddMarketLimits", StringComparison.Ordinal)) - 1];
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(null, ct);
        db.MarketListings.Add(new MarketListing
        {
            ItemId = Guid.NewGuid(), Vnum = 1, Count = 1, Price = 100, SellerAccountId = Guid.NewGuid(), SellerName = "S", State = MarketState.Box,
            EndsAt = DateTime.UtcNow, VisibleAt = DateTime.UtcNow, CreatedAt = DateTime.UtcNow, Announced = true,
        });
        db.MarketBalances.Add(new MarketBalance { AccountId = Guid.NewGuid(), Yang = 5, UpdatedAt = DateTime.UtcNow, Frozen = true, HeldBy = Guid.NewGuid(), HeldAt = DateTime.UtcNow, HeldReason = "r" });
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        await migrator.MigrateAsync(before, ct);
        await migrator.MigrateAsync(null, ct);

        Assert.Equal(1, await db.MarketListings.CountAsync(ct));
        Assert.Equal(1, await db.MarketBalances.CountAsync(ct));
    }

    /// <summary>The columns of the horse go and come back on each provider, with the player kept; a horse written before the way back is gone, as a column is</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task PlayerHorse_UpAndDown_KeepThePlayersAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var migrations = db.Database.GetMigrations().ToList();
        var before = migrations[migrations.FindIndex(x => x.EndsWith("_AddPlayerHorse", StringComparison.Ordinal)) - 1];
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(null, ct);
        var players = await db.Players.CountAsync(ct);
        await db.Players.ExecuteUpdateAsync(x => x.SetProperty(p => p.HorseLevel, (byte)7).SetProperty(p => p.HorseHealth, 10), ct);

        await migrator.MigrateAsync(before, ct);
        await migrator.MigrateAsync(null, ct);

        Assert.Equal(players, await db.Players.CountAsync(ct));
        Assert.All(await db.Players.Select(p => p.HorseLevel).ToListAsync(ct), level => Assert.Equal(0, level));

        // the way down rebuilt the table on SQLite once and lost the index of the names: it must be there, and refuse a name that differs in case
        var first = await db.Players.AsNoTracking().OrderBy(p => p.Id).FirstAsync(ct);
        var twin = await db.Players.AsNoTracking().OrderBy(p => p.Id).FirstAsync(ct);
        twin.Id = first.Id + 1000;
        twin.Slot = (byte)(first.Slot + 1); // another slot of the account: only the name may be refused
        twin.Name = string.Equals(first.Name, first.Name.ToUpperInvariant(), StringComparison.Ordinal) ? first.Name.ToLowerInvariant() : first.Name.ToUpperInvariant();
        db.ChangeTracker.Clear();
        db.Players.Add(twin);
        var refused = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
        Assert.True(UniqueNames.Violates(refused, UniqueNames.PLAYER_INDEX));
    }

    [Theory]
    [InlineData("Production", true, 1)]
    [InlineData("Production", false, 0)] // the owner set a password of his own: he stays a GM
    [InlineData("Development", true, 0)]
    public async Task RevokeSeedOperatorOutsideDevelopmentAsync(string environment, bool nobodysPassword, int removed)
    {
        var fileName = $"{Guid.NewGuid()}.testdb";
        var hostEnvironment = Substitute.For<IHostEnvironment>();
        hostEnvironment.EnvironmentName.Returns(environment);
        await using var services = BuildServices(DatabaseProvider.SQLITE, $"Data Source={fileName};", hostEnvironment);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await db.Database.MigrateAsync(TestContext.Current.CancellationToken);
        var seedGrant = db.PermissionUsers.Where(x =>
            x.PlayerId == PermUser.SeedOperatorPlayerId && x.GroupId == PermGroup.OperatorGroup);
        Assert.Equal(1, await seedGrant.CountAsync(TestContext.Current.CancellationToken));

        var ct = TestContext.Current.CancellationToken;
        Assert.Equal(removed, await db.RevokeSeedOperatorOutsideDevelopmentAsync(nobodysPassword, ct));
        Assert.Equal(1 - removed, await seedGrant.CountAsync(ct));
        Assert.Equal(0, await db.RevokeSeedOperatorOutsideDevelopmentAsync(nobodysPassword, ct)); // the next start
    }

    /// <summary>
    /// The slot joins a database with characters: those of an account are numbered by id, as they were shown, and the
    /// migration goes down and up again. The unique index of the names (written by hand, lost if SQLite rebuilds the
    /// table) is there after each step, and the slot's index refuses a second character in a slot
    /// </summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task CharacterSlots_NumbersTheCharactersByAccount_UpAndDown_KeepsTheNameIndexAsync(DatabaseProvider provider)
    {
        var before = provider switch
        {
            DatabaseProvider.SQLITE => "20261223085233_AddPlayerHorse",
            DatabaseProvider.MYSQL => "20261223085400_AddPlayerHorse",
            _ => "20261223085306_AddPlayerHorse",
        };
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(before, ct);

        // two more characters of the seeded one's account and two of another account with ids in between, copies of it (every column but
        // the slot and the shape, which are not there yet)
        var sql = db.GetService<ISqlGenerationHelper>();
        var type = db.Model.FindEntityType(typeof(Player))!;
        var table = sql.DelimitIdentifier(type.GetTableName()!);
        string Column(string property) => sql.DelimitIdentifier(type.FindProperty(property)!.GetColumnName());
        var columns = type.GetProperties().Where(p => p.Name is not (nameof(Player.Slot) or nameof(Player.Shape) or nameof(Player.MustChangeName) or nameof(Player.NameChangedAt))).Select(p => p.Name).ToArray();
        const string other = "'0000000b-0000-0000-0000-0000000000b2'";
        foreach (var (id, name, account) in new[] { (7, "Sete", (string?)null), (3, "Tres", null), (2, "Dois", other), (5, "Cinco", other) })
        {
            var values = columns.Select(c => c switch
            {
                nameof(Player.Id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                nameof(Player.Name) => $"'{name}'",
                nameof(Player.AccountId) when account is not null => account,
                _ => Column(c),
            });
            var insert = $"INSERT INTO {table} ({string.Join(", ", columns.Select(Column))}) SELECT {string.Join(", ", values)} FROM {table} WHERE {Column(nameof(Player.Id))} = 1";
            await db.Database.ExecuteSqlRawAsync(insert, ct);
        }

        // the second chose the other shape at its create and wears no armour: the body column holds the shape
        await db.Players.Where(x => x.Id == 3).ExecuteUpdateAsync(x => x.SetProperty(p => p.BodyPart, 1u), ct);

        async Task SlotsAndIndexesAsync()
        {
            var slots = await db.Players.AsNoTracking().OrderBy(x => x.Id).Select(x => new { x.Id, x.Slot }).ToListAsync(ct);
            Assert.Equal([(1u, (byte)0), (2u, (byte)0), (3u, (byte)1), (5u, (byte)1), (7u, (byte)2)], slots.Select(x => (x.Id, x.Slot)));
            var shapes = await db.Players.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Shape).ToListAsync(ct);
            Assert.Equal([(byte)0, (byte)0, (byte)1, (byte)0, (byte)0], shapes);
            await Assert.ThrowsAnyAsync<Exception>(() =>
                db.Players.Where(x => x.Id == 3).ExecuteUpdateAsync(x => x.SetProperty(p => p.Name, "ADMIN"), ct));
            await Assert.ThrowsAnyAsync<Exception>(() =>
                db.Players.Where(x => x.Id == 3).ExecuteUpdateAsync(x => x.SetProperty(p => p.Slot, (byte)0), ct));
        }

        await migrator.MigrateAsync(null, ct);
        await SlotsAndIndexesAsync();

        await migrator.MigrateAsync(before, ct);
        var rename = $"UPDATE {table} SET {Column(nameof(Player.Name))} = 'ADMIN' WHERE {Column(nameof(Player.Id))} = 3";
        await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlRawAsync(rename, ct)); // the name index came back down
        await migrator.MigrateAsync(null, ct);
        await SlotsAndIndexesAsync();
    }

    /// <summary>
    /// QM-09: the table of the server's flags comes with a database that has data, takes rows and goes down again without touching
    /// the rest (rollback plan: <c>Down</c> drops only this table, so a release that does not know it runs on the database as it was)
    /// </summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task GameFlags_TakeRows_UpAndDown_KeepTheRestAsync(DatabaseProvider provider)
    {
        var before = provider switch
        {
            DatabaseProvider.SQLITE => "20261223115014_CharacterSlots",
            DatabaseProvider.MYSQL => "20261223115030_CharacterSlots",
            _ => "20261223115045_CharacterSlots",
        };
        var ct = TestContext.Current.CancellationToken;
        await using var services = BuildServices(provider, await databases.CreateAsync(provider));
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(before, ct);
        await db.Players.Where(x => x.Id == 1).ExecuteUpdateAsync(x => x.SetProperty(p => p.Gold, 321u), ct);

        await migrator.MigrateAsync(null, ct);
        db.GameFlags.Add(new GameFlag { Name = "sino_tocado_1", Value = 3_000_000_000 });
        await db.SaveChangesAsync(ct);
        Assert.Equal(3_000_000_000, await db.GameFlags.AsNoTracking().Select(x => x.Value).SingleAsync(ct));

        db.ChangeTracker.Clear();
        await migrator.MigrateAsync(before, ct);
        Assert.Equal(321u, await db.Players.Where(x => x.Id == 1).Select(x => x.Gold).SingleAsync(ct));
        await Assert.ThrowsAnyAsync<Exception>(() => db.GameFlags.CountAsync(ct)); // the table is gone

        await migrator.MigrateAsync(null, ct);
        Assert.Equal(0, await db.GameFlags.CountAsync(ct));
        Assert.False(db.Database.HasPendingModelChanges(), $"the {provider} migrations do not match the model");
    }

    private static async Task ExecuteMigrateAsync(DatabaseProvider provider, string connectionString)
    {
        await using var services = BuildServices(provider, connectionString);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await db.Database.MigrateAsync();
        Assert.False(db.Database.HasPendingModelChanges(), $"the {provider} migrations do not match the model");
    }

    private static ServiceProvider BuildServices(DatabaseProvider provider, string connectionString,
        IHostEnvironment? hostEnvironment = null)
    {
        return new ServiceCollection()
            .AddLogging(cfg =>
            {
                cfg.ClearProviders();
                cfg.AddSerilog(new LoggerConfiguration()
                    .WriteTo.Console()
                    .MinimumLevel.Override("Microsoft.EntityFrameworkCore.Database.Command", Serilog.Events.LogEventLevel.Warning)
                    .CreateLogger());
            })
            .AddSingleton(hostEnvironment ?? Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(_ => new ConfigurationBuilder().Build())
            .AddGameDatabase()
            .Configure<DatabaseOptions>(HostingOptions.MODE_GAME, opts =>
            {
                opts.ConnectionString = connectionString;
                opts.Provider = provider;
            })
            .BuildServiceProvider();
    }
}
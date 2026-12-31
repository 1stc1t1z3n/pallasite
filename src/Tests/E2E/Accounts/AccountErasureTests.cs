#pragma warning disable CA2000, xUnit1051 // tests: the scopes live as long as the test; the calls are short
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types;
using Pallasite.Auth;
using Pallasite.Auth.Persistence;
using Pallasite.Auth.Persistence.Entities;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Xunit;

namespace E2E;

/// <summary>S2-64: the real deletion of an account once its 30 days are over, on both databases</summary>
public sealed class AccountErasureTests : IAsyncLifetime
{
    private TestServer _server = null!;

    public async ValueTask InitializeAsync()
    {
        _server = new TestServer();
        await _server.InitializeAsync();
        // the worker makes its first run when the server starts, beside the test: it could erase the accounts while they are being seeded
        await Worker.StopAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync() => await _server.DisposeAsync();

    private AccountErasureWorker Worker => _server.Services.GetServices<IHostedService>().OfType<AccountErasureWorker>().Single();

    private static Player NewPlayer(uint id, Guid account, string name, uint gold = 0) => new()
    {
        Id = id, AccountId = account, Slot = (byte)(id % 4), Name = name, Empire = EEmpire.SHINSOO, CreatedAt = default, UpdatedAt = default,
        PlayerClass = 0, SkillGroup = 0, PlayTime = 0, Level = 5, Experience = 0, Gold = gold, St = 0, Ht = 0, Dx = 0,
        Iq = 0, PositionX = 0, PositionY = 0, Health = 1, Mana = 1, Stamina = 0, BodyPart = 0, HairPart = 0, GivenStatusPoints = 0,
        AvailableStatusPoints = 0, AvailableSkillPoints = 0
    };

    private async Task<Guid> AccountAsync(string name, bool due = true)
    {
        await _server.CreateAccountAsync(name);
        await using var scope = _server.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        var id = (await db.Accounts.AsNoTracking().SingleAsync(x => x.Username == name)).Id;
        if (due) await db.Accounts.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(a => a.DeletionDueAt, DateTime.UtcNow.AddMinutes(-1)));
        return id;
    }

    private async Task<Account> RowAsync(Guid id)
    {
        await using var scope = _server.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AuthDbContext>().Accounts.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == id);
    }

    /// <summary>The account owns Gone1 (leader of Lobos) and Gone2; Heir (another account) is in Lobos; Lone leads Sozinha with nobody else</summary>
    private async Task<(Guid Gone, Guid Other)> SeedAsync()
    {
        var gone = await AccountAsync("apagar");
        var other = await AccountAsync("fica", due: false);
        await using var scope = _server.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        db.Players.AddRange(NewPlayer(7001, gone, "Gone1", 500), NewPlayer(7002, gone, "Gone2"), NewPlayer(7003, other, "Heir"));
        await db.SaveChangesAsync();
        var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
        var lobos = await guilds.CreateGuildAsync("Lobos", 7001);
        await guilds.AddMemberAsync(lobos.Id, 7003, 5);
        var sozinha = await guilds.CreateGuildAsync("Sozinha", 7002);
        db.GuildWars.Add(new Pallasite.Game.Persistence.Entities.Guilds.GuildWar
        {
            GuildAId = Math.Min(lobos.Id, sozinha.Id), GuildBId = Math.Max(lobos.Id, sozinha.Id), DeclaredBy = 7002,
            Status = Pallasite.Game.Persistence.Entities.Guilds.GuildWarStatus.Waiting, DeclaredAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow.AddDays(1),
        });
        db.Items.Add(new Item { Id = Guid.NewGuid(), PlayerId = 7001, ItemId = 19, Window = 1, Position = 0, Count = 1, CreatedAt = default, UpdatedAt = default });
        db.Items.Add(new Item { Id = Guid.NewGuid(), PlayerId = 7003, ItemId = 19, Window = 1, Position = 0, Count = 1, CreatedAt = default, UpdatedAt = default });
        db.StorageItems.Add(new StorageItem { Id = Guid.NewGuid(), AccountId = gone, Position = 0, ItemId = 20, Count = 2 });
        db.AccountStorages.Add(new AccountStorage { AccountId = gone, Pages = 2, UpdatedAt = default });
        db.PlayerFriends.AddRange(new PlayerFriend { PlayerId = 7001, FriendId = 7003 }, new PlayerFriend { PlayerId = 7003, FriendId = 7001 });
        db.Marriages.Add(Marriage.Engage(7003, 7001, DateTime.UtcNow));
        db.PlayerNameChanges.Add(new PlayerNameChange { PlayerId = 7001, AccountId = gone, OldName = "Before1", NewName = "Gone1", At = DateTime.UtcNow, ReservedUntil = DateTime.UtcNow.AddDays(15) });
        db.GuildNews.Add(new Pallasite.Game.Persistence.Entities.Guilds.GuildNews { PlayerId = 7001, GuildId = lobos.Id, Message = "oi" });
        await db.SaveChangesAsync();
        return (gone, other);
    }

    // the guild that ends with its last member takes its money out of the game, and says how much
    [Fact]
    public async Task AGuildThatEndsWithTheAccount_HasItsMoneyCountedAsGoneAsync()
    {
        var (gone, _) = await SeedAsync();
        await using var scope = _server.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await db.Guilds.Where(x => x.Name == "Sozinha").ExecuteUpdateAsync(x => x.SetProperty(g => g.Gold, 7_001u));
        var before = EconomyMeter.Total(yang: true, created: false, MoveReason.GuildRemoved);

        (await scope.ServiceProvider.GetRequiredService<GameAccountEraser>().EraseAsync(gone)).Should().Be(GameErasure.Done);

        (await db.GuildMoneyMoves.AsNoTracking().Select(x => new { x.PlayerId, x.Amount }).ToListAsync())
            .Should().ContainSingle().Which.Should().Be(new { PlayerId = 7002u, Amount = -7_001L });
        (EconomyMeter.Total(yang: true, created: false, MoveReason.GuildRemoved) - before).Should().BeGreaterThanOrEqualTo(7_001);
    }

    [Fact]
    public async Task WhenTheDaysAreOver_TheAccountAndWhatItOwnedAreGone_AndWhatTheAuditNeedsStaysWithNoNameAsync()
    {
        var (gone, other) = await SeedAsync();
        await using (var seed = _server.Services.CreateAsyncScope())
        {
            var auth = seed.ServiceProvider.GetRequiredService<AuthDbContext>();
            auth.AccountLogins.AddRange(new AccountLogin { Id = Guid.NewGuid(), AccountId = gone, At = DateTime.UtcNow, Succeeded = true },
                new AccountLogin { Id = Guid.NewGuid(), AccountId = other, At = DateTime.UtcNow, Succeeded = true });
            await auth.SaveChangesAsync();
        }
        (await Worker.RunOnceAsync(CancellationToken.None)).Should().Be(1);

        var row = await RowAsync(gone);
        row.DeletedAt.Should().NotBeNull();
        row.Username.Should().StartWith("del-").And.NotContain("apagar");
        row.Email.Should().EndWith("@erased.invalid");
        row.EmailConfirmed.Should().BeFalse();
        row.DeleteCode.Should().BeEmpty();
        (await RowAsync(other)).DeletedAt.Should().BeNull();
        await using (var logins = _server.Services.CreateAsyncScope())
            (await logins.ServiceProvider.GetRequiredService<AuthDbContext>().AccountLogins.AsNoTracking().Select(x => x.AccountId).ToListAsync()).Should().Equal([other]);

        await using var scope = _server.Services.CreateAsyncScope();
        var game = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        (await game.Players.AsNoTracking().Select(x => x.Id).Where(x => x >= 7000).ToListAsync()).Should().Equal(7003u);
        (await game.Items.AsNoTracking().Where(x => x.PlayerId >= 7000).Select(x => x.PlayerId).ToListAsync()).Should().Equal(7003u);
        (await game.StorageItems.AnyAsync(x => x.AccountId == gone)).Should().BeFalse();
        (await game.PlayerNameChanges.AnyAsync(x => x.AccountId == gone)).Should().BeFalse("the names it had before go too");
        (await game.AccountStorages.AnyAsync(x => x.AccountId == gone)).Should().BeFalse();
        (await game.PlayerFriends.AnyAsync(x => x.PlayerId == 7001 || x.FriendId == 7001)).Should().BeFalse();
        (await game.Marriages.AnyAsync(x => x.LowPlayerId == 7001 || x.HighPlayerId == 7001)).Should().BeFalse("the pair goes with either of its characters");
        (await game.GuildNews.AnyAsync(x => x.PlayerId == 7001)).Should().BeFalse();

        // the leadership went to the member that is left; the guild with nobody else went with its leader
        var lobos = await game.Guilds.AsNoTracking().SingleAsync(x => x.Name == "Lobos");
        lobos.OwnerId.Should().Be(7003u);
        (await game.GuildMembers.AsNoTracking().SingleAsync(x => x.GuildId == lobos.Id)).Should().Match<Pallasite.Game.Persistence.Entities.Guilds.GuildMember>(m => m.PlayerId == 7003 && m.IsLeader && m.RankPosition == 1);
        (await game.Guilds.AnyAsync(x => x.Name == "Sozinha")).Should().BeFalse();
        (await game.GuildWars.AnyAsync()).Should().BeFalse("the war of a guild that ended goes with it, as when a leader disbands");

        // one line per thing that went, with ids and items only
        var lines = await game.ItemMovements.AsNoTracking().Where(x => x.Reason == (short)MoveReason.AccountDeleted).ToListAsync();
        lines.Select(x => (x.Vnum, x.FromPlayerId)).Should().BeEquivalentTo([(19u, (uint?)7001), (20u, (uint?)null)]);
        (await game.YangMovements.AsNoTracking().SingleAsync(x => x.Reason == (short)MoveReason.AccountDeleted)).Delta.Should().Be(-500);

        (await Worker.RunOnceAsync(CancellationToken.None)).Should().Be(0, "nothing is due any more");
    }

    /// <summary>The leadership went to an heir: the guild is announced on the channel of the game's guild sync, so every process refreshes its online members</summary>
    [Fact]
    public async Task WhenTheLeadershipPasses_TheGuildIsAnnouncedAsync()
    {
        await SeedAsync();
        var told = new TaskCompletionSource<(uint GuildId, uint PlayerId)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var subscriber = _server.Services.GetRequiredService<ICacheManager>().Shared.Subscribe();
        subscriber.Register<GuildChangedMessage>(GuildChangedMessage.Channel, m => told.TrySetResult((m.GuildId, m.PlayerId)));
        subscriber.Listen();

        (await Worker.RunOnceAsync(CancellationToken.None)).Should().Be(1);

        await using var check = _server.Services.CreateAsyncScope();
        var lobos = await check.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.AsNoTracking().SingleAsync(x => x.Name == "Lobos");
        (await told.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken)).Should().Be((lobos.Id, 0u), "all the members of the guild are refreshed");
    }

    /// <summary>The name of an erased character is gone from the text of the staff logs too, not only from the target</summary>
    [Fact]
    public async Task TheNameOfTheCharacter_IsGoneFromTheTextOfTheStaffLogsTooAsync()
    {
        await SeedAsync();
        await using (var scope = _server.Services.CreateAsyncScope())
        {
            var game = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            game.GmCommandLog.Add(new GmCommandLogEntry { OccurredAt = DateTime.UtcNow, PlayerName = "gm", Command = "kick", Arguments = "Gone1 spam", Target = "Gone1", Detail = "Gone1 was offline" });
            game.GmCommandLog.Add(new GmCommandLogEntry { OccurredAt = DateTime.UtcNow, PlayerName = "gm", Command = "say", Arguments = "hello Heir" });
            game.ManagementCommands.Add(new ManagementCommandEntry
            {
                Id = Guid.NewGuid(), ContentHash = "h", Type = "kick", AuthorId = "a", AuthorName = "staff", Permission = "p", Reason = "cheating: Gone2 and Gone1",
                AuditHash = "x", Owner = "o", Detail = "Gone1 not found", CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow, ExpiresAt = DateTime.UtcNow,
            });
            await game.SaveChangesAsync();
        }

        (await Worker.RunOnceAsync(CancellationToken.None)).Should().Be(1);

        await using var check = _server.Services.CreateAsyncScope();
        var db = check.ServiceProvider.GetRequiredService<GameDbContext>();
        var log = await db.GmCommandLog.AsNoTracking().OrderBy(x => x.Id).ToListAsync();
        log[0].Arguments.Should().Be("(erased) spam");
        log[0].Detail.Should().Be("(erased) was offline");
        log[0].Target.Should().Be("(erased)");
        log[1].Arguments.Should().Be("hello Heir", "the name of a character that stays is not touched");
        var command = await db.ManagementCommands.AsNoTracking().SingleAsync();
        command.Reason.Should().Be("cheating: (erased) and (erased)");
        command.Detail.Should().Be("(erased) not found");
    }

    /// <summary>Whole names only and no matter the case: Gone10 and Banana stay when Gone1 and Ana go; 450 rows go through more than one batch; a repeat changes nothing more</summary>
    [Fact]
    public async Task TheNames_AreReplacedWholeAndInBatches_AndARepeatIsHarmlessAsync()
    {
        await SeedAsync();
        await using (var scope = _server.Services.CreateAsyncScope())
        {
            var game = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            game.GmCommandLog.Add(new GmCommandLogEntry { OccurredAt = DateTime.UtcNow, PlayerName = "gm", Command = "kick", Arguments = "gone1 and Gone10, GONE1.", Target = "Gone10", Detail = "Banana" });
            for (var i = 0; i < 450; i++)
                game.GmCommandLog.Add(new GmCommandLogEntry { OccurredAt = DateTime.UtcNow, PlayerName = "gm", Command = "say", Arguments = "x Gone1 y" });
            await game.SaveChangesAsync();
        }

        (await Worker.RunOnceAsync(CancellationToken.None)).Should().Be(1);

        await using var check = _server.Services.CreateAsyncScope();
        var db = check.ServiceProvider.GetRequiredService<GameDbContext>();
        var first = await db.GmCommandLog.AsNoTracking().OrderBy(x => x.Id).FirstAsync();
        first.Arguments.Should().Be("(erased) and Gone10, (erased).", "Gone10 is another name, whatever the case of the one that went");
        first.Target.Should().Be("Gone10");
        first.Detail.Should().Be("Banana");
        (await db.GmCommandLog.AsNoTracking().CountAsync(x => x.Arguments == "x (erased) y")).Should().Be(450);

        db.PendingNameScrubs.AddRange(new PendingNameScrub { Id = Guid.NewGuid(), Name = "Gone1", CreatedAt = DateTime.UtcNow }, new PendingNameScrub { Id = Guid.NewGuid(), Name = "Gone2", CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        await check.ServiceProvider.GetRequiredService<GameAccountEraser>().ScrubPendingAsync();
        (await db.PendingNameScrubs.CountAsync()).Should().Be(0, "an entry goes when its name is done");
        (await db.GmCommandLog.AsNoTracking().OrderBy(x => x.Id).FirstAsync()).Arguments.Should().Be("(erased) and Gone10, (erased).");
    }

    /// <summary>The cancel is one conditional update: a claim taken after the account was read is not overridden, and a second cancel finds nothing to cancel</summary>
    [Fact]
    public async Task ACancel_NeverOverridesAClaim_AndNeverCancelsTwiceAsync()
    {
        var (gone, other) = await SeedAsync();
        await using var scope = _server.Services.CreateAsyncScope();
        var auth = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await auth.Accounts.Where(x => x.Id == gone).ExecuteUpdateAsync(x => x.SetProperty(a => a.DeletionClaimedUntil, DateTime.UtcNow.AddMinutes(10)));

        (await Pallasite.Auth.AuthSiteAccountsModule.TryCancelAsync(auth, gone, CancellationToken.None)).Should().Be(Pallasite.Auth.AuthSiteAccountsModule.CancelResult.Claimed);
        (await auth.Accounts.AsNoTracking().SingleAsync(x => x.Id == gone)).DeletionDueAt.Should().NotBeNull("the claim wins");

        await auth.Accounts.Where(x => x.Id == gone).ExecuteUpdateAsync(x => x.SetProperty(a => a.DeletionClaimedUntil, (DateTime?)null));
        (await Pallasite.Auth.AuthSiteAccountsModule.TryCancelAsync(auth, gone, CancellationToken.None)).Should().Be(Pallasite.Auth.AuthSiteAccountsModule.CancelResult.Cancelled);
        (await Pallasite.Auth.AuthSiteAccountsModule.TryCancelAsync(auth, gone, CancellationToken.None)).Should().Be(Pallasite.Auth.AuthSiteAccountsModule.CancelResult.Nothing, "nothing left to cancel: no second event");
        _ = other;
    }

    /// <summary>A sanction that arrives during the work is seen inside the game transaction: nothing is erased, no name is queued</summary>
    [Fact]
    public async Task ASanctionThatArrivesDuringTheWork_StopsTheErasureWithNothingChangedAsync()
    {
        var (gone, _) = await SeedAsync();
        await using var scope = _server.Services.CreateAsyncScope();
        var eraser = scope.ServiceProvider.GetRequiredService<GameAccountEraser>();
        eraser.Proceed = _ => Task.FromResult(false);

        (await eraser.EraseAsync(gone)).Should().Be(GameErasure.Held);

        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        (await db.Players.CountAsync(x => x.AccountId == gone)).Should().Be(2, "nothing was erased");
        (await db.PendingNameScrubs.CountAsync()).Should().Be(0);
        (await db.ItemMovements.AnyAsync(x => x.Reason == (short)MoveReason.AccountDeleted)).Should().BeFalse();
    }

    /// <summary>
    /// A cleanup that throws after the commit: the account still ends erased, the name stays in the table, a second name behind it is cleaned,
    /// and the next run finishes the first
    /// </summary>
    [Fact]
    public async Task ACleanupThatFails_DoesNotUndoTheErasure_NorBlockTheNamesBehindItAsync()
    {
        var (gone, _) = await SeedAsync();
        await using (var seed = _server.Services.CreateAsyncScope())
        {
            var game = seed.ServiceProvider.GetRequiredService<GameDbContext>();
            game.GmCommandLog.Add(new GmCommandLogEntry { OccurredAt = DateTime.UtcNow, PlayerName = "gm", Command = "kick", Arguments = "Gone1 and Gone10", Target = "Gone1" });
            game.GmCommandLog.Add(new GmCommandLogEntry { OccurredAt = DateTime.UtcNow, PlayerName = "gm", Command = "kick", Arguments = "Gone2 spam", Target = "Gone2" });
            await game.SaveChangesAsync();
            // the database refuses to touch the lines of the first name (what a failing cleanup looks like)
            await game.Database.ExecuteSqlRawAsync("CREATE TRIGGER refuse_scrub BEFORE UPDATE ON gm_command_log WHEN OLD.Arguments LIKE 'Gone1 %' BEGIN SELECT RAISE(ABORT, 'refused'); END");
        }

        (await Worker.RunOnceAsync(CancellationToken.None)).Should().Be(1, "the erasure is done once the transaction committed");

        await using (var scope = _server.Services.CreateAsyncScope())
        {
            (await RowAsync(gone)).DeletedAt.Should().NotBeNull("the account ends erased");
            var game = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            (await game.PendingNameScrubs.AsNoTracking().Select(x => x.Name).ToListAsync()).Should().Equal(["Gone1"], "only the name that failed waits");
            var rows = await game.GmCommandLog.AsNoTracking().OrderBy(x => x.Id).ToListAsync();
            rows[0].Arguments.Should().Be("Gone1 and Gone10");
            rows[1].Arguments.Should().Be("(erased) spam", "the name behind the failing one was cleaned");
            await game.Database.ExecuteSqlRawAsync("DROP TRIGGER refuse_scrub");
        }

        await Worker.RunOnceAsync(CancellationToken.None); // nothing is due: it only finishes the names

        await using var next = _server.Services.CreateAsyncScope();
        var db = next.ServiceProvider.GetRequiredService<GameDbContext>();
        (await db.PendingNameScrubs.CountAsync()).Should().Be(0);
        (await db.GmCommandLog.AsNoTracking().OrderBy(x => x.Id).FirstAsync()).Arguments.Should().Be("(erased) and Gone10");
    }

    /// <summary>A run that keeps failing keeps the claim; after the limit it is let go, the owner can cancel again, and it is written down</summary>
    [Fact]
    public async Task AnErasureThatKeepsFailing_LetsGoOfTheClaim_AfterTheLimitAsync()
    {
        var (gone, _) = await SeedAsync();
        await using var scope = _server.Services.CreateAsyncScope();
        var auth = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        await auth.Accounts.Where(x => x.Id == gone).ExecuteUpdateAsync(x => x.SetProperty(a => a.DeletionClaimedUntil, DateTime.UtcNow.AddMinutes(10)));

        for (var i = 1; i < Pallasite.Auth.AccountErasureWorker.MaxFailures; i++) await Worker.GiveUpAfterFailuresAsync(gone, CancellationToken.None);
        (await auth.Accounts.AsNoTracking().SingleAsync(x => x.Id == gone)).DeletionClaimedUntil.Should().NotBeNull("below the limit the claim stays");

        await Worker.GiveUpAfterFailuresAsync(gone, CancellationToken.None);
        var row = await auth.Accounts.AsNoTracking().SingleAsync(x => x.Id == gone);
        row.DeletionClaimedUntil.Should().BeNull();
        row.DeletionDueAt.Should().BeAfter(DateTime.UtcNow.AddHours(20), "it is looked at again a day later");
        (await auth.AccountEvents.AnyAsync(x => x.AccountId == gone && x.Kind == "erasure-failed")).Should().BeTrue();
    }

    [Fact]
    public async Task ACutBetweenTheTwoDatabases_IsFinishedByTheNextRunAsync()
    {
        var (gone, _) = await SeedAsync();
        await using (var scope = _server.Services.CreateAsyncScope())
            (await scope.ServiceProvider.GetRequiredService<GameAccountEraser>().EraseAsync(gone)).Should().Be(GameErasure.Done); // the process died after the game's half
        (await RowAsync(gone)).DeletedAt.Should().BeNull();

        (await Worker.RunOnceAsync(CancellationToken.None)).Should().Be(1);
        (await RowAsync(gone)).DeletedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task AnAccountAnotherProcessHolds_ABanInForce_OrAStaffCharacter_IsNotErasedAsync()
    {
        var held = await AccountAsync("presa");
        var banned = await AccountAsync("banida");
        var staff = await AccountAsync("equipa");
        await using (var scope = _server.Services.CreateAsyncScope())
        {
            var auth = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            await auth.Accounts.Where(x => x.Id == held).ExecuteUpdateAsync(x => x.SetProperty(a => a.DeletionClaimedUntil, DateTime.UtcNow.AddMinutes(10)));
            auth.AccountSanctions.Add(new AccountSanction { Id = Guid.NewGuid(), AccountId = banned, Kind = SanctionKind.BAN, Reason = "x", Author = "gm", StartsAt = DateTime.UtcNow.AddDays(-1) });
            await auth.SaveChangesAsync();
            var game = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            game.Players.Add(NewPlayer(7101, staff, "GmChar"));
            await game.SaveChangesAsync();
            game.PermissionUsers.Add(new PermUser { GroupId = PermGroup.OperatorGroup, PlayerId = 7101 });
            await game.SaveChangesAsync();
        }

        (await Worker.RunOnceAsync(CancellationToken.None)).Should().Be(0);
        foreach (var id in new[] { held, banned, staff }) (await RowAsync(id)).DeletedAt.Should().BeNull();
        (await RowAsync(banned)).DeletionClaimedUntil.Should().BeNull("a refused account is released to be looked at again");
        await using var check = _server.Services.CreateAsyncScope();
        (await check.ServiceProvider.GetRequiredService<GameDbContext>().Players.AnyAsync(x => x.Id == 7101)).Should().BeTrue();
    }

    [Fact]
    public async Task ASuspensionWithAnEnd_OnlyDelaysTheErasureUntilItEndsAsync()
    {
        var id = await AccountAsync("suspensa");
        var sanction = Guid.NewGuid();
        await using (var scope = _server.Services.CreateAsyncScope())
        {
            var auth = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
            auth.AccountSanctions.Add(new AccountSanction { Id = sanction, AccountId = id, Kind = SanctionKind.BAN, Reason = "x", Author = "gm", StartsAt = DateTime.UtcNow.AddDays(-1), EndsAt = DateTime.UtcNow.AddDays(1) });
            await auth.SaveChangesAsync();
        }

        (await Worker.RunOnceAsync(CancellationToken.None)).Should().Be(0);
        (await RowAsync(id)).DeletedAt.Should().BeNull("it is still suspended");

        await using (var scope = _server.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<AuthDbContext>().AccountSanctions.Where(x => x.Id == sanction)
                .ExecuteUpdateAsync(x => x.SetProperty(s => s.EndsAt, DateTime.UtcNow.AddMinutes(-1)));
        (await Worker.RunOnceAsync(CancellationToken.None)).Should().Be(1);
        (await RowAsync(id)).DeletedAt.Should().NotBeNull("the suspension ended: the erasure goes on, it was never cancelled");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OneOfAPairWithABookedWeddingGoes_WhatIsOwedToHimGoes_AndTheOtherIsOwedHisAsync(bool wholeAccount)
    {
        await SeedAsync();
        await using (var scope = _server.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            var row = await db.Marriages.SingleAsync();
            (row.CeremonyUntil, row.AskerId, row.PaidYang) = (DateTime.UtcNow.AddHours(1), 7003u, 100);
            db.MarriageRefunds.AddRange(new MarriageRefund { PlayerId = 7001, Yang = 1 }, new MarriageRefund { PlayerId = 7003, Yang = 2 });
            await db.SaveChangesAsync();
        }

        if (wholeAccount)
        {
            await Worker.RunOnceAsync(CancellationToken.None);
        }
        else
        {
            await using var scope = _server.Services.CreateAsyncScope();
            (await scope.ServiceProvider.GetRequiredService<IDbPlayerRepository>().DeletePlayerAsync(new PlayerData { Id = 7001, Name = "Gone1" })).Should().BeTrue();
        }

        await using var after = _server.Services.CreateAsyncScope();
        var game = after.ServiceProvider.GetRequiredService<GameDbContext>();
        (await game.Marriages.AnyAsync()).Should().BeFalse("nobody is left bound to nobody");
        (await game.MarriageRefunds.AsNoTracking().Select(x => new { x.PlayerId, x.Yang, x.Ring }).ToListAsync()).Should().BeEquivalentTo(
            [new { PlayerId = 7003u, Yang = 2L, Ring = false }, new { PlayerId = 7003u, Yang = 0L, Ring = true }, new { PlayerId = 7003u, Yang = 100L, Ring = false }]);
    }

    /// <summary>
    /// A new table that points at a character or at an account must be thought through for the erasure: this fails until it is added to
    /// the lists below (and handled by <see cref="GameAccountEraser"/> or the worker, or left on purpose)
    /// </summary>
    private static readonly string[] PLAYER_IDS_WITHOUT_FOREIGN_KEY = ["GmCommandLogEntry.PlayerId", "GuildMoneyMove.PlayerId", "GuildWar.DeclaredBy", "MarketListing.SellerPlayerId", "PlayerNameChange.PlayerId", "PlayerSkill.PlayerId", "YangMovement.PlayerId"];

    [Fact]
    public async Task EveryTableThatPointsAtACharacterOrAnAccount_HasBeenThoughtThroughAsync()
    {
        await using var scope = _server.Services.CreateAsyncScope();
        static string[] Dependents(Microsoft.EntityFrameworkCore.DbContext db, Type principal) => [.. db.Model.GetEntityTypes()
            .SelectMany(t => t.GetForeignKeys().Where(f => f.PrincipalEntityType.ClrType == principal).Select(f => t.ClrType.Name)).Distinct().Order(StringComparer.Ordinal)];

        // characters: removed with the player (cascade) or by the eraser itself; the tables with a player id and no foreign key
        // (skills) are deleted by the eraser by hand
        Dependents(scope.ServiceProvider.GetRequiredService<GameDbContext>(), typeof(Player)).Should().Equal(
            "Guild", "GuildMember", "GuildNews", "Item", "Marriage", "MarriageRefund", "PermUser", "PlayerAffect", "PlayerFriend", "PlayerQuest", "PlayerQuickSlot", "PlayerScore", "PlayerScoreEntry", "PlayerShopPrice");
        scope.ServiceProvider.GetRequiredService<GameDbContext>().Model.GetEntityTypes()
            .Where(t => new[] { "Item", "Marriage", "MarriageRefund", "PlayerAffect", "PlayerFriend", "PlayerQuest", "PlayerQuickSlot", "PlayerScore", "PlayerScoreEntry", "PlayerShopPrice" }.Contains(t.ClrType.Name))
            .SelectMany(t => t.GetForeignKeys()).Where(f => f.PrincipalEntityType.ClrType == typeof(Player))
            .Should().OnlyContain(f => f.DeleteBehavior == Microsoft.EntityFrameworkCore.DeleteBehavior.Cascade, "the player row takes them with it");
        // the player ids that no foreign key holds: they stay behind when the player row goes, so each one is decided here
        // (PlayerScoreEntry.OtherId, the opponent of a last match, is not in the list on purpose: it is an id in the history of another character, with no name once the character is gone; PlayerSkill: deleted by hand; PlayerNameChange.PlayerId: deleted by hand by the account, the old names scrubbed with the others; MarketListing.SellerPlayerId: the rows of the account go, the one in a buyer's box is an id with the name blanked; GuildWar.DeclaredBy: an id of the war's history, no name, kept; the staff log, the yang log and the changes of guild money: ids only, kept)
        var game = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        game.Model.GetEntityTypes().SelectMany(t => t.GetProperties().Where(p => p.ClrType == typeof(uint) && !p.IsPrimaryKey() && !p.IsForeignKey()
                && (p.Name.Contains("PlayerId", StringComparison.Ordinal) || p.Name is "DeclaredBy" or "OwnerId" or "LeaderId" or "FriendId")).Select(p => t.ClrType.Name + "." + p.Name))
            .Order(StringComparer.Ordinal).Should().Equal(PLAYER_IDS_WITHOUT_FOREIGN_KEY);
        // accounts: the eraser deletes codes (and the outbox by address), deletes logins, keeps sanctions and events without names
        Dependents(scope.ServiceProvider.GetRequiredService<AuthDbContext>(), typeof(Account)).Should().Equal("AccountCode", "AccountEvent", "AccountLogin", "AccountSanction");
    }
}

#pragma warning disable xUnit1026 // the provider of a theory is read by InitializeAsync (TestDatabases.CurrentProvider)
using GuildBuildingClaim = Pallasite.Game.Persistence.Entities.Guilds.GuildBuildingClaim;
using AwesomeAssertions;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Tests;
using Xunit;

namespace Game.Tests;

// the guild's money and the player's yang are one write unit: both or neither, and counted once
public partial class ItemDropPersistenceTests
{
    private const uint MostMoney = 1000;

    private static GuildMoney Money(uint guild, long amount) => new(Guid.NewGuid(), guild, amount, MostMoney, DateTime.UtcNow);

    private static PlayerData Holder(uint player, uint gold) => new() { Id = player, Name = $"D{player}", Empire = EEmpire.CHUNJO, Gold = gold };

    /// <summary>Queues a change of the money for a player who then holds <paramref name="left"/> yang; false when the unit is refused</summary>
    private async Task<bool> MoveMoneyAsync(uint player, uint left, GuildMoney money)
    {
        try
        {
            await Queue.MoveGuildMoneyAsync(Holder(player, left), money, null);
            return true;
        }
        catch (StorageConflictException)
        {
            return false;
        }
    }

    private async Task<(uint Guild, uint Player, int Moves)> MoneyRowsAsync(uint guild, uint player)
    {
        var ct = TestContext.Current.CancellationToken;
        _db.ChangeTracker.Clear();
        return (await _db.Guilds.AsNoTracking().Where(x => x.Id == guild).Select(x => x.Gold).SingleAsync(ct),
            await _db.Players.AsNoTracking().Where(x => x.Id == player).Select(x => x.Gold).SingleAsync(ct),
            await _db.GuildMoneyMoves.CountAsync(x => x.GuildId == guild, ct));
    }

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task GuildMoney_GoesInAndOutWholeOrNotAtAll_AndOneAlreadyMadeIsNotMadeTwiceAsync(DatabaseProvider provider)
    {
        await AddPlayerRowAsync(2, "Segundo");
        var guild = await GuildOfDonorsAsync(1, 0, PLAYER_ID, 2); // PLAYER_ID owns it
        var deposit = Money(guild, 900);

        (await MoveMoneyAsync(2, 100, deposit)).Should().BeTrue();
        (await MoveMoneyAsync(2, 100, deposit)).Should().BeTrue("the same write again, after a commit that was not answered");
        (await MoveMoneyAsync(2, 1, Money(guild, 101))).Should().BeFalse($"{provider}: it does not fit, whole");
        (await MoveMoneyAsync(2, 999, Money(guild, -1))).Should().BeFalse($"{provider}: only the owner takes it");
        (await MoveMoneyAsync(PLAYER_ID, 999, Money(guild, -901))).Should().BeFalse($"{provider}: more than there is");

        (await MoneyRowsAsync(guild, 2)).Should().Be((900u, 100u, 1));
    }

    // a disbanding that meets a deposit waits for it and is refused; a deposit that meets a disbanding is refused: no yang goes with the row
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task ADepositAndADisbandingAtOnce_NeverLoseTheMoneyAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        using var scope = _services.CreateScope();
        var manager = ActivatorUtilities.CreateInstance<GuildManager>(scope.ServiceProvider);
        var guild = await GuildOfDonorsAsync(1, 0, PLAYER_ID);
        Task<bool>? disbanding = null;
        _commits.Before = async () =>
        {
            disbanding = Task.Run(() => manager.TryDisbandGuildAsync(guild, PLAYER_ID, ct), ct);
            await Task.WhenAny(disbanding, Task.Delay(1000, ct));
        };

        (await MoveMoneyAsync(PLAYER_ID, 100, Money(guild, 900))).Should().BeTrue();

        (await disbanding!).Should().BeFalse($"{provider}: the deposit came first");
        (await MoneyRowsAsync(guild, PLAYER_ID)).Should().Be((900u, 100u, 1));

        (await MoveMoneyAsync(PLAYER_ID, 1000, Money(guild, -900))).Should().BeTrue();
        Task<bool>? depositing = null;
        _commits.Before = async () =>
        {
            depositing = MoveMoneyAsync(PLAYER_ID, 100, Money(guild, 900));
            await Task.WhenAny(depositing, Task.Delay(1000, ct));
        };

        (await manager.TryDisbandGuildAsync(guild, PLAYER_ID, ct)).Should().BeTrue();

        (await depositing!).Should().BeFalse($"{provider}: the guild is gone");
        _db.ChangeTracker.Clear();
        (await _db.Players.AsNoTracking().Where(x => x.Id == PLAYER_ID).Select(x => x.Gold).SingleAsync(ct)).Should().Be(1000u);
    }

    // a smith's share: once however often the same write comes, cut at the most, and written though the payer is of no guild
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task AShareIsCountedOnce_AndCutAtTheMostAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await AddPlayerRowAsync(2, "Fora");
        var guild = await GuildOfDonorsAsync(1, 0, PLAYER_ID);
        var first = Money(guild, 700) with { Share = true };

        foreach (var share in new[] { first, first, Money(guild, 700) with { Share = true } })
        {
            var unit = Queue.BeginUnit();
            using (unit)
            {
                Queue.SavePlayer(Holder(2, 100), null); // a refine always writes the charge
                Queue.ShareGuildMoney(2, share, null);
            }
        }

        await Queue.FlushAsync();
        _db.ChangeTracker.Clear();
        (await _db.Guilds.Where(x => x.Id == guild).Select(x => x.Gold).SingleAsync(ct)).Should().Be(MostMoney, $"{provider}");
        (await _db.GuildMoneyMoves.Where(x => x.GuildId == guild).Select(x => x.Amount).ToListAsync(ct)).Should().BeEquivalentTo([700L, MostMoney - 700L]);

        // one that found the guild full is written as 0: the same write again, with room by then, adds nothing
        var late = Money(guild, 700) with { Share = true };
        foreach (var gold in new[] { MostMoney, 0u })
        {
            await _db.Guilds.Where(x => x.Id == guild).ExecuteUpdateAsync(x => x.SetProperty(g => g.Gold, gold), ct);
            using (Queue.BeginUnit())
            {
                Queue.SavePlayer(Holder(2, 100), null);
                Queue.ShareGuildMoney(2, late, null);
            }

            await Queue.FlushAsync();
        }

        (await _db.Guilds.Where(x => x.Id == guild).Select(x => x.Gold).SingleAsync(ct)).Should().Be(0u, $"{provider}");
        (await _db.GuildMoneyMoves.Where(x => x.GuildId == guild && x.Amount == 0).CountAsync(ct)).Should().Be(1);
    }

    // a smith's share goes or stays with its unit: a unit refused after the charge gives the guild nothing, and a guild gone gets no row
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task AShareOfARefusedUnit_OrOfAGuildThatIsGone_IsNotWrittenAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await AddPlayerRowAsync(2, "Fora");
        var guild = await GuildOfDonorsAsync(1, 0, PLAYER_ID);

        await FluentActions.Awaiting(async () =>
        {
            using var unit = Queue.BeginCommitUnit();
            Queue.SavePlayer(Holder(2, 100), null);
            Queue.ShareGuildMoney(2, Money(guild, 700) with { Share = true }, null);
            // a building for a guild with no plot: the whole unit is refused
            Queue.ClaimGuildBuilding(2, new GuildBuildingClaim(guild, 1, 1, 0, 0, 0, _ => true), null);
            await unit.CommitAsync();
        }).Should().ThrowAsync<StorageConflictException>($"{provider}");

        using (var unit = Queue.BeginCommitUnit())
        {
            Queue.SavePlayer(Holder(2, 100), null);
            Queue.ShareGuildMoney(2, Money(guild + 1000, 700) with { Share = true }, null); // no such guild
            await unit.CommitAsync();
        }

        _db.ChangeTracker.Clear();
        (await _db.Guilds.Where(x => x.Id == guild).Select(x => x.Gold).SingleAsync(ct)).Should().Be(0u);
        (await _db.GuildMoneyMoves.AnyAsync(ct)).Should().BeFalse();
        (await _db.Players.Where(x => x.Id == 2).Select(x => x.Gold).SingleAsync(ct)).Should().Be(100u, "the second unit is written whole");
    }

    // the erasure of the only member and a deposit: it is in the money the erasure counts as gone, or it is refused
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task ADepositAndTheErasureOfTheLastMemberAtOnce_LoseNoYangUnseenAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await AddPlayerRowAsync(2, "Unico"); // PLAYER_ID is of the staff: never erased
        var account = Guid.NewGuid();
        await _db.Players.Where(x => x.Id == 2).ExecuteUpdateAsync(x => x.SetProperty(p => p.AccountId, account), ct);
        var guild = await GuildOfDonorsAsync(1, 0, 2);
        await _db.Guilds.Where(x => x.Id == guild).ExecuteUpdateAsync(x => x.SetProperty(g => g.OwnerId, 2u), ct);
        using var scope = _services.CreateScope();
        var eraser = new GameAccountEraser(scope.ServiceProvider.GetRequiredService<GameDbContext>(), _time);
        Task<GameErasure>? erasing = null;
        _commits.Before = async () =>
        {
            erasing = Task.Run(() => eraser.EraseAsync(account, ct), ct);
            await Task.WhenAny(erasing, Task.Delay(1000, ct));
        };

        (await MoveMoneyAsync(2, 100, Money(guild, 900))).Should().BeTrue();
        (await erasing!).Should().Be(GameErasure.Done);

        _db.ChangeTracker.Clear();
        (await _db.Guilds.AnyAsync(x => x.Id == guild, ct)).Should().BeFalse();
        (await _db.GuildMoneyMoves.Where(x => x.GuildId == guild).Select(x => x.Amount).ToListAsync(ct))
            .Should().BeEquivalentTo([900L, -900L], $"{provider}: what went in is seen going with the guild");

        // the other way round: the deposit comes while the erasure is inside its transaction
        await AddPlayerRowAsync(3, "Outro");
        var second = Guid.NewGuid();
        await _db.Players.Where(x => x.Id == 3).ExecuteUpdateAsync(x => x.SetProperty(p => p.AccountId, second), ct);
        var later = await GuildOfDonorsAsync(1, 0, 3);
        await _db.Guilds.Where(x => x.Id == later).ExecuteUpdateAsync(x => x.SetProperty(g => g.OwnerId, 3u), ct);
        _contexts.Clear();
        Task<bool>? depositing = null;
        eraser.Proceed = async _ =>
        {
            depositing = Task.Run(() => MoveMoneyAsync(3, 100, Money(later, 900)), ct);
            await Task.WhenAny(depositing, Task.Delay(1000, ct));
            return true;
        };

        (await eraser.EraseAsync(second, ct)).Should().Be(GameErasure.Done);

        // refused: the character is gone with the account by the time the write gets its turn
        var written = false;
        try
        {
            written = await depositing!;
        }
        catch (DeadLetterException)
        {
        }

        written.Should().BeFalse($"{provider}: refused");
        // SQLite has one writer at a time whatever is done; on the others it is the row lock that keeps the two apart
        _contexts.Guilds.First().Should().StartWith("UPDATE", "the eraser locks the guild's row before it reads its money");
        (await _db.GuildMoneyMoves.CountAsync(x => x.GuildId == later, ct)).Should().Be(0);
    }

    // two game servers on one database: the second waits for the guild while the first commits, and counts from what it left
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task TwoCoresChangingTheMoneyAtOnce_NeitherCountsFromAnOldSumAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await AddPlayerRowAsync(2, "Segundo");
        var guild = await GuildOfDonorsAsync(1, 0, PLAYER_ID, 2);
        using var elsewhere = new WriteBehindQueue(_services.GetRequiredService<IServiceScopeFactory>(), NullLogger<WriteBehindQueue>.Instance);

        async Task<(bool First, bool Second)> AtOnceAsync(long first, long second)
        {
            Task? other = null;
            _commits.Before = async () =>
            {
                other = elsewhere.MoveGuildMoneyAsync(Holder(first < 0 ? PLAYER_ID : 2, 0), Money(guild, second), null);
                await Task.WhenAny(other, Task.Delay(1000, ct));
            };
            var taken = await MoveMoneyAsync(PLAYER_ID, 0, Money(guild, first));
            try
            {
                await other!;
                return (taken, true);
            }
            catch (StorageConflictException)
            {
                return (taken, false);
            }
        }

        (await AtOnceAsync(300, 400)).Should().Be((true, true), $"{provider}: both deposits");
        (await MoneyRowsAsync(guild, 2)).Guild.Should().Be(700u);
        (await AtOnceAsync(-700, -700)).Should().Be((true, false), $"{provider}: the money is taken once");
        (await MoneyRowsAsync(guild, PLAYER_ID)).Guild.Should().Be(0u);
    }
}

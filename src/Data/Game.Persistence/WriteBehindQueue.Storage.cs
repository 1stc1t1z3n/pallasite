using Pallasite.Game.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Pallasite.Game.Persistence;

/// <summary>A row of a bag or a storage as a unit read it: where it was and how many it held (<see cref="WriteBehindQueue.ExpectStorage"/>)</summary>
public readonly record struct StoredRow(Guid Id, uint Position, byte Count);

/// <summary>
/// The storage of an account (S2-60), the parts that guard it: the units that are conditional on the rows they were read
/// from, and the movement log's view of the storage as one more owner of the items.
/// </summary>
public sealed partial class WriteBehindQueue
{
    /// <summary>
    /// The owner the movement log gives the storage of any account: a lane of the player ids that no character has
    /// (the item id says which storage, and the row tells the account). The lines of an item add up per owner.
    /// </summary>
    public const uint StorageOwner = uint.MaxValue;

    private readonly List<Op> _conflicts = new();
    private readonly HashSet<Op> _marketConflicts = new();
    private bool _conflictWasMarket;
    private readonly HashSet<Op> _nameConflicts = new();
    private bool _conflictWasNameMark;
    private readonly List<Op> _kept = new();
    private readonly List<StorageExpectOp> _expects = new();
    private readonly Dictionary<Guid, PriorItem> _priorStorage = new();
    private readonly HashSet<Guid> _claimedStorage = new();
    private readonly HashSet<Guid> _claimedBag = new();
    private readonly HashSet<(Guid, uint)> _claimedCells = new();
    private readonly HashSet<uint> _claimedPeople = new();

    private static void CollectExpects(in Op op, List<StorageExpectOp> into)
    {
        if (op.Unit is not null)
        {
            foreach (var inner in op.Unit) CollectExpects(inner, into);
        }
        else if (op.Row is StorageExpectOp expect)
        {
            into.Add(expect);
        }
    }

    /// <summary>
    /// The guild rows the batch changes (a donation, a refill of the spirit, a claim of land, the money), locked before any player's row, in the order of a removal of a member:
    /// guild, then player. For the whole batch at once, since its units share one transaction: none of them takes a guild's row behind another's player.
    /// In id order, the same in every core. They are also the first statements of the transaction: what is read of a guild afterwards is what the
    /// last writer of it left (on MySQL the first plain read fixes what the later ones see).
    /// </summary>
    private async Task LockGuildsAsync(GameDbContext db, IReadOnlyList<Op> ops, CancellationToken token)
    {
        if (!_changes.HasExpectations) return;
        _expects.Clear();
        foreach (var op in ops) CollectExpects(op, _expects);
        foreach (var id in _expects.Select(x => x.Donation?.GuildId ?? x.Fill?.GuildId ?? x.Money?.GuildId ?? x.Land?.GuildId ?? x.Building?.GuildId ?? x.Rebuilt?.GuildId).OfType<uint>().Distinct().Order())
        {
            await db.Guilds.Where(x => x.Id == id).ExecuteUpdateAsync(x => x.SetProperty(g => g.LadderPoints, g => g.LadderPoints), token);
        }
    }

    /// <summary>
    /// Refuses, whole and without touching anybody's session, the units whose rows are not as they were read (see
    /// <see cref="ExpectStorage"/>). The rows are checked with an update that changes nothing, so they stay locked
    /// until the commit and no other core changes them between this check and the write. A row that an accepted unit of
    /// the same batch moves is also refused to the next one: both would otherwise be written. True: something was refused,
    /// and <see cref="_changes"/> has been rebuilt without it.
    /// </summary>
    private async Task<bool> RefuseConflictsAsync(GameDbContext db, IReadOnlyList<Op> ops, CancellationToken token)
    {
        _conflicts.Clear();
        _marketConflicts.Clear();
        _nameConflicts.Clear();
        if (!_changes.HasExpectations) return false;

        _claimedStorage.Clear();
        _claimedBag.Clear();
        _claimedCells.Clear();
        _claimedPeople.Clear();
        _kept.Clear();
        foreach (var op in ops)
        {
            if (_refused.Contains(op)) continue;
            _expects.Clear();
            CollectExpects(op, _expects);
            if (_expects.Count == 0 || await HoldsAsync(db, _expects, token)) _kept.Add(op);
            else
            {
                _conflicts.Add(op);
                if (_conflictWasMarket) _marketConflicts.Add(op);
                if (_conflictWasNameMark) _nameConflicts.Add(op);
            }
        }

        if (_conflicts.Count == 0) return false;
        _changes.Clear();
        foreach (var op in _kept) _changes.Add(op);
        return true;
    }

    private bool MarketRefused()
    {
        _conflictWasMarket = true;
        return false;
    }

    private async Task<bool> HoldsAsync(GameDbContext db, List<StorageExpectOp> expects, CancellationToken token)
    {
        _conflictWasMarket = false;
        _conflictWasNameMark = false;
        foreach (var e in expects)
        {
            if (e.Hold is { } hold && !await MarketHoldsAsync(db, hold, token)) return MarketRefused();
            if (e.Take is { } take && !await MarketTakeHoldsAsync(db, take, token)) return MarketRefused();

            // the mark is the update, as the donation: its unit has no other expectation
            if (e.NameMark && await db.Players.Where(x => x.Id == e.PlayerId && !x.MustChangeName)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.MustChangeName, true), token) != 1)
            {
                _conflictWasNameMark = true;
                return false;
            }

            if (e.Fill is { } fill && !await SpiritFillHoldsAsync(db, fill, token)) return false;
            if (e.Pair is { } pair && !await PairHoldsAsync(db, pair, token)) return false;
            if (e.Land is { } land && !await Entities.Guilds.GuildLand.ClaimAsync(db, land.PlotId, land.GuildId, e.PlayerId, land.Now, token)) return false;
            if (e.Building is { } building && !await Entities.Guilds.GuildBuilding.ClaimAsync(db, building, e.PlayerId, token)) return false;
            if (e.Rebuilt is { } change && !await Entities.Guilds.GuildBuilding.ChangeAsync(db, change, e.PlayerId, token)) return false;
            // the donation is the update, as the fill: its unit has no other expectation
            if (e.Donation is { } donation && !await GuildExperience.DonateAsync(db, e.PlayerId, donation, token)) return false;
            if (e.Money is { } money && !await GuildMoney.ApplyAsync(db, e.PlayerId, money, token)) return false; // as the donation

            foreach (var row in e.InStorage)
            {
                if (_claimedStorage.Contains(row.Id)) return false;
                var (id, position, count, account) = (row.Id, row.Position, row.Count, e.AccountId);
                var touched = await db.StorageItems
                    .Where(x => x.Id == id && x.AccountId == account && x.Position == position && x.Count == count)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.UpdatedAt, x => x.UpdatedAt), token);
                if (touched != 1) return false;
            }

            foreach (var row in e.InBag)
            {
                if (_claimedBag.Contains(row.Id)) return false;
                var (id, position, count, player) = (row.Id, row.Position, row.Count, e.PlayerId);
                var touched = await db.Items
                    .Where(x => x.Id == id && x.PlayerId == player && x.Position == position && x.Count == count)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.UpdatedAt, x => x.UpdatedAt), token);
                if (touched != 1) return false;
            }

            if (e.Around.Length > 0)
            {
                var (positions, account) = (e.Around.Select(x => x.Position).ToList(), e.AccountId);
                var found = await db.StorageItems.Where(x => x.AccountId == account && positions.Contains(x.Position))
                    .Select(x => new { x.Position, x.Id }).ToListAsync(token);
                foreach (var row in found)
                {
                    if (!e.Around.Any(x => x.Position == row.Position && x.Id == row.Id)) return false;
                }

                foreach (var row in e.Around)
                {
                    if (row.Id != Guid.Empty && !found.Any(x => x.Position == row.Position && x.Id == row.Id)) return false;
                }
            }

            if (e.FreeCells.Length > 0)
            {
                foreach (var cell in e.FreeCells)
                {
                    if (_claimedCells.Contains((e.AccountId, cell))) return false;
                }

                var (cells, own, account) = (e.FreeCells.ToList(), e.InStorage.Select(x => x.Id).ToList(), e.AccountId);
                if (await db.StorageItems.AnyAsync(x => x.AccountId == account && cells.Contains(x.Position) &&
                                                        !own.Contains(x.Id), token))
                {
                    return false;
                }
            }
        }

        // every condition of every part of the unit held: only now does a change of a pair happen (a unit refused above never touched the table)
        foreach (var e in expects)
        {
            if (e.Pair is { } pair) await ApplyPairAsync(db, pair, token);
        }

        foreach (var e in expects)
        {
            foreach (var row in e.InStorage) _claimedStorage.Add(row.Id);
            foreach (var row in e.InBag) _claimedBag.Add(row.Id);
            foreach (var cell in e.FreeCells) _claimedCells.Add((e.AccountId, cell));
        }

        return true;
    }

    /// <summary>
    /// What a change of a pair expects, checked in the transaction of the batch: nobody of the two is in a row for an engagement, the row is the engaged pair
    /// for a wedding, the row of the pair is there for a divorce. A character that another unit of the batch changes is refused to the next one.
    /// </summary>
    private async Task<bool> PairHoldsAsync(GameDbContext db, PairChange pair, CancellationToken token)
    {
        if (_claimedPeople.Contains(pair.Low) || _claimedPeople.Contains(pair.High)) return false;
        var (low, high) = (pair.Low, pair.High);
        return pair.Kind switch
        {
            PairChangeKind.Engage => !await db.Marriages.AnyAsync(x => x.LowPlayerId == low || x.HighPlayerId == low || x.LowPlayerId == high || x.HighPlayerId == high, token),
            PairChangeKind.Marry => await db.Marriages.AnyAsync(x => x.LowPlayerId == low && x.HighPlayerId == high && x.State == MarriageState.Engaged, token),
            PairChangeKind.Divorce => await db.Marriages.AnyAsync(x => x.LowPlayerId == low && x.HighPlayerId == high, token),
            PairChangeKind.Ceremony => await db.Marriages.AnyAsync(x => x.LowPlayerId == low && x.HighPlayerId == high && x.State == MarriageState.Engaged && x.CeremonyUntil == null, token),
            PairChangeKind.Annul => await db.Marriages.AnyAsync(x => x.LowPlayerId == low && x.HighPlayerId == high && x.State == MarriageState.Engaged && x.CeremonyUntil != null, token),
            PairChangeKind.Vacate => await db.Marriages.AnyAsync(x => x.LowPlayerId == low && x.HighPlayerId == high && x.State == MarriageState.Engaged && x.CeremonyUntil != null, token),
            PairChangeKind.Claim => await db.MarriageRefunds.AnyAsync(x => x.Id == (uint)pair.Value && x.PlayerId == low, token),
            _ => false,
        };
    }

    private async Task ApplyPairAsync(GameDbContext db, PairChange pair, CancellationToken token)
    {
        var (low, high, now) = (pair.Low, pair.High, pair.Now);
        switch (pair.Kind)
        {
            case PairChangeKind.Engage:
#pragma warning disable VSTHRD103 // use async overload - no because efcore
                var engaged = Marriage.Engage(low, high, now);
                (engaged.AskerId, engaged.PaidYang) = (pair.By, pair.Value);
                db.Marriages.Add(engaged);
#pragma warning restore VSTHRD103
                break;
            case PairChangeKind.Marry:
                await db.Marriages.Where(x => x.LowPlayerId == low && x.HighPlayerId == high)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.State, MarriageState.Married).SetProperty(x => x.MarriedAt, now).SetProperty(x => x.CeremonyUntil, (DateTime?)null), token);
                break;
            case PairChangeKind.Divorce:
                await db.Marriages.Where(x => x.LowPlayerId == low && x.HighPlayerId == high).ExecuteDeleteAsync(token);
                break;
            case PairChangeKind.Ceremony:
                await db.Marriages.Where(x => x.LowPlayerId == low && x.HighPlayerId == high).ExecuteUpdateAsync(s => s.SetProperty(x => x.CeremonyUntil, now), token);
                break;
            case PairChangeKind.Vacate:
                await db.Marriages.Where(x => x.LowPlayerId == low && x.HighPlayerId == high).ExecuteUpdateAsync(s => s.SetProperty(x => x.CeremonyUntil, (DateTime?)null), token);
                break;
            case PairChangeKind.Annul:
                if (await db.Marriages.AsNoTracking().SingleOrDefaultAsync(x => x.LowPlayerId == low && x.HighPlayerId == high, token) is { } lost)
                    await MarriageRefund.RemoveAndOweAsync(db, lost, pair.Value != 0 ? [low, high] : [], fromDeletion: false, token);
                break;
            case PairChangeKind.Claim:
                await db.MarriageRefunds.Where(x => x.Id == (uint)pair.Value).ExecuteDeleteAsync(token);
                break;
        }

        _claimedPeople.Add(low);
        _claimedPeople.Add(high);
    }

    /// <summary>The fill is the update: a guild whose spirit has room for it gets it, in the transaction of the batch (the next unit sees it)</summary>
    private static Task<bool> SpiritFillHoldsAsync(GameDbContext db, SpiritFill fill, CancellationToken token) =>
        GuildSpirit.FillAsync(db, fill.GuildId, fill.Add, token);

    private static bool HasStorageExpectations(in Op op)
    {
        var found = new List<StorageExpectOp>();
        CollectExpects(op, found);
        return found.Count > 0;
    }

    internal const string CellIndex = "IX_StorageItems_AccountId_Position";

    /// <summary>
    /// The unique index of the cells of a storage (this one only: a repeated primary key of <c>StorageItems</c> stays the error it was)
    /// refused a write. By the driver's code and the name of the index: MySQL 1062 and PostgreSQL 23505 name it; SQLite (2067) names its
    /// columns.
    /// </summary>
    internal static bool IsCellTakenTwice(Exception e)
    {
        for (var x = e; x is not null; x = x.InnerException)
        {
            var taken = x switch
            {
                Microsoft.Data.Sqlite.SqliteException s => s.SqliteExtendedErrorCode == 2067 &&
                    s.Message.Contains("StorageItems.AccountId", StringComparison.Ordinal) &&
                    s.Message.Contains("StorageItems.Position", StringComparison.Ordinal),
                MySqlConnector.MySqlException m => m.Number == 1062 && m.Message.Contains(CellIndex, StringComparison.Ordinal),
                Npgsql.PostgresException n => n.SqlState == "23505" && n.ConstraintName == CellIndex,
                _ => false,
            };
            if (taken) return true;
        }

        return false;
    }

    /// <summary>Tells the callers of the refused units, once the batch is over: nothing of theirs was written</summary>
    private void FinishConflicts()
    {
        foreach (var op in _conflicts)
        {
            _logger.LogWarning("Write-behind refused a storage unit: the rows were not as they were read");
            op.Done?.TrySetException(new StorageConflictException { Market = _marketConflicts.Contains(op), NameMark = _nameConflicts.Contains(op) });
        }

        _conflicts.Clear();
        _marketConflicts.Clear();
        _nameConflicts.Clear();
    }

    /// <summary>The storage rows a batch changes, as they are now: the movement log's start for them</summary>
    private async Task LoadPriorStorageAsync(GameDbContext db, CancellationToken token)
    {
        _priorStorage.Clear();
        if (_changes.StorageItems.Count == 0) return;
        _priorIds.Clear();
        _priorIds.AddRange(_changes.StorageItems.Keys);
        await foreach (var row in db.StorageItems.Where(x => _priorIds.Contains(x.Id))
                           .Select(x => new { x.Id, x.ItemId, x.Count }).AsAsyncEnumerable().WithCancellation(token))
        {
            _priorStorage[row.Id] = new PriorItem(StorageOwner, row.ItemId, row.Count);
        }
    }

    /// <summary>
    /// The wrong passwords of the batch, each one an atomic increment of the row (the count read now, not the one a
    /// player saw): at the limit the row is locked and the count starts again. A row that is not there yet starts with 1.
    /// </summary>
    private static async Task CountStorageTriesAsync(GameDbContext db, List<StorageTryOp> tries, CancellationToken token)
    {
        foreach (var attempt in tries)
        {
            var (account, now) = (attempt.AccountId, DateTime.UtcNow);
            var tracked = db.AccountStorages.Local.FirstOrDefault(x => x.AccountId == account);
            if (tracked is not null)
            {
                tracked.FailedTries++;
                attempt.Verdict.Locked = tracked.FailedTries >= attempt.MaxTries;
                if (attempt.Verdict.Locked) (tracked.FailedTries, tracked.LockedUntil) = (0, attempt.LockedUntil);
                continue;
            }

            var changed = await db.AccountStorages.Where(x => x.AccountId == account).ExecuteUpdateAsync(
                s => s.SetProperty(x => x.FailedTries, x => x.FailedTries + 1).SetProperty(x => x.UpdatedAt, now), token);
            if (changed == 0)
            {
                // ponytail: two cores adding the very first row of an account at once: the second gets a key error
                // and its batch is retried, which then finds the row
#pragma warning disable VSTHRD103 // use async overload - no because efcore
                db.AccountStorages.Add(new Entities.AccountStorage
                {
                    AccountId = account, Pages = 1, FailedTries = 1, UpdatedAt = now,
                });
#pragma warning restore VSTHRD103
                attempt.Verdict.Locked = attempt.MaxTries <= 1;
                continue;
            }

            var current = await db.AccountStorages.AsNoTracking().Where(x => x.AccountId == account)
                .Select(x => x.FailedTries).SingleAsync(token);
            attempt.Verdict.Locked = current >= attempt.MaxTries;
            if (!attempt.Verdict.Locked) continue;
            var (max, until) = (attempt.MaxTries, (DateTime?)attempt.LockedUntil);
            await db.AccountStorages.Where(x => x.AccountId == account && x.FailedTries >= max).ExecuteUpdateAsync(
                s => s.SetProperty(x => x.FailedTries, 0).SetProperty(x => x.LockedUntil, until), token);
        }
    }
}

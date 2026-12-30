using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Persistence.Extensions;

namespace Pallasite.Game.Persistence;

public class DbPlayerRepository : IDbPlayerRepository
{
    private readonly GameDbContext _db;
    private readonly WriteBehindQueue _writeBehind;
    private readonly PlayerSession? _session;

    public DbPlayerRepository(GameDbContext db, WriteBehindQueue writeBehind, PlayerSession? session = null)
    {
        _db = db;
        _writeBehind = writeBehind;
        _session = session;
    }

    public async Task<PlayerData[]> GetPlayersAsync(Guid accountId)
    {
        await _writeBehind.FlushAsync();
        return await _db.Players
            .AsNoTracking()
            .Where(x => x.AccountId == accountId)
            .OrderBy(x => x.Slot)
            .SelectPlayerData()
            .ToArrayAsync();
    }

    public async Task<bool> IsNameInUseAsync(string name)
    {
        // case-insensitive in every provider, as the world's lookup (MySQL is by its collation, SQLite and Postgres not)
        ArgumentNullException.ThrowIfNull(name);
        var lower = name.ToLowerInvariant();
#pragma warning disable CA1862 // EF translates ToLower to LOWER(); a StringComparison has no SQL translation
        if (await _db.Players.AnyAsync(x => x.Name.ToLower() == lower)) return true;
        var now = DateTime.UtcNow;
        return await _db.PlayerNameChanges.AnyAsync(x => x.OldNameKey == lower && x.ReservedUntil > now);
#pragma warning restore CA1862
    }

    public async Task<bool> MarkNameChangeAsync(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var lower = name.ToLowerInvariant();
        await _writeBehind.FlushAsync();
#pragma warning disable CA1862 // as IsNameInUseAsync
        return await _db.Players.Where(x => x.Name.ToLower() == lower)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.MustChangeName, true)) > 0;
#pragma warning restore CA1862
    }

    public async Task<RenamedPlayer?> RenameAsync(uint playerId, string newName, TimeSpan reservedFor)
    {
        ArgumentNullException.ThrowIfNull(newName);
        await _writeBehind.FlushAsync(); // what an earlier session still had queued is written first
        await using var tx = await _db.Database.BeginTransactionAsync();
        try
        {
            var found = await _db.Players.AsNoTracking().Where(x => x.Id == playerId && x.MustChangeName)
                .Select(x => new { x.Name, x.GuildId, x.AccountId }).SingleOrDefaultAsync();
            if (found is null) return null;
            if (await IsNameInUseAsync(newName)) throw new NameInUseException($"The name {newName} is in use");

            var now = DateTime.UtcNow;
            int claimed;
            try
            {
                // the mark is claimed in the write: of two processes that both read it, one writes. The session number goes up so that
                // a save of an older session that is still on its way is refused
                claimed = await _db.Players.Where(x => x.Id == playerId && x.MustChangeName).ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.Name, newName)
                    .SetProperty(x => x.MustChangeName, false)
                    .SetProperty(x => x.NameChangedAt, now)
                    .SetProperty(x => x.UpdatedAt, now)
                    .SetProperty(x => x.SessionNumber, x => x.SessionNumber + 1));
            }
            catch (DbException e) when (e.Message.Contains(UniqueNames.PLAYER_INDEX, StringComparison.Ordinal))
            {
                throw new NameInUseException($"The name {newName} is in use", e);
            }

            if (claimed == 0) return null;
            _db.PlayerNameChanges.Add(new PlayerNameChange
            {
                PlayerId = playerId, AccountId = found.AccountId, OldName = found.Name, NewName = newName,
                At = now, ReservedUntil = now + reservedFor
            });
            await _db.SaveChangesAsync();

            // friends are kept by name on the client, so the list goes, both ways
            await _db.Set<PlayerFriend>().Where(x => x.PlayerId == playerId || x.FriendId == playerId).ExecuteDeleteAsync();
            await _db.MarketListings.Where(x => x.SellerPlayerId == playerId)
                .ExecuteUpdateAsync(x => x.SetProperty(l => l.SellerName, newName));
            await tx.CommitAsync();
            return new RenamedPlayer(found.Name, found.GuildId);
        }
        finally
        {
            _db.ChangeTracker.Clear(); // the context lives as long as the packet's scope: nothing of a refused name stays in it
        }
    }

    public Task CreateAsync(PlayerData player) => CreateAsync(player, []);

    public async Task CreateAsync(PlayerData player, IReadOnlyList<StartingItem> items)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(items);
        var entity = new Player
        {
            Id = player.Id,
            AccountId = player.AccountId,
            Name = player.Name,
            PlayerClass = (byte)player.PlayerClass,
            SkillGroup = (byte)player.SkillGroup,
            PlayTime = player.PlayTime,
            Level = player.Level,
            Experience = player.Experience,
            Gold = player.Gold,
            St = player.St,
            Ht = player.Ht,
            Dx = player.Dx,
            Iq = player.Iq,
            PositionX = player.PositionX,
            PositionY = player.PositionY,
            Health = player.Health,
            Mana = player.Mana,
            Stamina = player.Stamina,
            BodyPart = player.BodyPart,
            HairPart = player.HairPart,
            SashPart = player.SashPart,
            GrandMasterNextReadTime = player.GrandMasterNextReadTime,
            GivenStatusPoints = player.GivenStatusPoints,
            AvailableStatusPoints = player.AvailableStatusPoints,
            AvailableSkillPoints = player.AvailableSkillPoints,
            RandomHp = player.RandomHp,
            RandomSp = player.RandomSp,
            Alignment = player.Alignment,
            StatResetCount = player.StatResetCount,
            HorseLevel = player.HorseLevel,
            HorseName = player.HorseName,
            HorseNameUntil = player.HorseNameUntil,
            HorseTestDay = player.HorseTestDay,
            HorseHealth = player.HorseHealth,
            HorseStamina = player.HorseStamina,
            HorseOutMs = player.HorseOutMs,
            HorseOutSince = player.HorseOutSince,
            HorseStaminaAt = player.HorseStaminaAt,
            BlockMode = player.BlockMode,
            Empire = player.Empire,
            Slot = player.Slot,
            Shape = player.Shape,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
        _db.Add(entity);
        var now = DateTime.UtcNow;
        foreach (var item in items)
        {
            // the player's key is known once the row is written: the navigation fills the foreign key in the same SaveChanges
            _db.Add(new Item
            {
                Id = Guid.NewGuid(), PlayerId = 0, Player = entity, ItemId = item.ItemId, Window = item.Window, Position = item.Position,
                Count = item.Count, Bound = item.Bound, CreatedAt = now, UpdatedAt = now,
                // only the average and skill damage a new weapon is made with: the first two places
                AttrType0 = item.Attributes?[0].Type ?? 0, AttrValue0 = item.Attributes?[0].Value ?? 0,
                AttrType1 = item.Attributes?[1].Type ?? 0, AttrValue1 = item.Attributes?[1].Value ?? 0
            });
        }

        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException e) when (UniqueNames.Violates(e, UniqueNames.PLAYER_INDEX))
        {
            // another create took the name (in any case) after the name check: the index refused this one
            Forget(entity);
            throw new NameInUseException($"The name {player.Name} is in use", e);
        }
        catch (DbUpdateException e) when (UniqueNames.Violates(e, Player.SLOT_INDEX) || UniqueNames.Violates(e, Player.SLOT_INDEX_SQLITE))
        {
            // another create of the account took the slot after the check
            Forget(entity);
            throw new SlotInUseException($"Slot {player.Slot} of the account is in use", e);
        }

        player.Id = entity.Id;
    }

    /// <summary>A refused create leaves nothing for the next save of the scope: the row and the items of its kit</summary>
    private void Forget(Player entity)
    {
        _db.Entry(entity).State = EntityState.Detached;
        foreach (var started in _db.ChangeTracker.Entries<Item>().ToList())
        {
            if (started.State == EntityState.Added) started.State = EntityState.Detached;
        }
    }

    /// <summary>
    /// Deletes the character unless a session of it is alive in this core (selected, playing or still logging out).
    /// A session in another core loses its rows with this one: the queue refuses what it writes of a character with
    /// no row, and that session ends (ADR-003); one connection per account keeps it from happening.
    /// </summary>
    public async Task<bool> DeletePlayerAsync(PlayerData player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (_writeBehind.IsInPlay(player.Id)) return false;
        await _writeBehind.FlushAsync(); // a queued item insert after the delete would break the foreign key
        // The movement log keeps what the character had: one line per item and the yang, in the same transaction as the
        // delete (there is no foreign key, so the lines stay)
        await using var tx = await _db.Database.BeginTransactionAsync();
        var now = DateTime.UtcNow;
        var operation = Guid.NewGuid();
        var gold = await _db.Players.Where(x => x.Id == player.Id).Select(x => (long)x.Gold).FirstOrDefaultAsync();
        foreach (var item in await _db.Items.Where(x => x.PlayerId == player.Id)
                     .Select(x => new { x.Id, x.ItemId, x.Count }).ToListAsync())
        {
            _db.ItemMovements.Add(new ItemMovement
            {
                At = now, Reason = (short)MoveReason.CharacterDeleted, OperationId = operation, ItemId = item.Id,
                Vnum = item.ItemId, Count = item.Count, FromPlayerId = player.Id,
            });
        }

        if (gold != 0)
        {
            _db.YangMovements.Add(new YangMovement
            {
                At = now, Reason = (short)MoveReason.CharacterDeleted, OperationId = operation, PlayerId = player.Id,
                Delta = -gold, BalanceAfter = 0,
            });
        }

        await MarriageRefund.OweThoseLeftAsync(_db, [player.Id]);
        await _db.SaveChangesAsync();
        await _db.Players.Where(x => x.Id == player.Id).ExecuteDeleteAsync();
        await tx.CommitAsync();
        return true;
    }

    public async Task UpdateEmpireAsync(Guid accountId, uint playerId, EEmpire empire)
    {
        await _db.Players
            .Where(x => x.AccountId == accountId && x.Id == playerId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(x => x.Empire, empire));
    }

    /// <summary>Through the write-behind queue; returns when it is committed (used when the player leaves)</summary>
    public Task SetPlayerAsync(PlayerData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return _writeBehind.SavePlayerCommittedAsync(data, _session is { IsBound: true } ? _session : _writeBehind.LatestHere(data.Id));
    }

    /// <summary>
    /// Character select: what the queue holds is written first (the session that is leaving keeps its changes), then
    /// in one transaction the character's number goes up by one and is read back. Only the last number writes the
    /// character; the character and its items, affects, skills and bar are read after this.
    /// </summary>
    public async Task<long> BeginSessionAsync(uint playerId)
    {
        await _writeBehind.FlushAsync();
        await using var tx = await _db.Database.BeginTransactionAsync();
        var updated = await _db.Players.Where(x => x.Id == playerId)
            .ExecuteUpdateAsync(x => x.SetProperty(p => p.SessionNumber, p => p.SessionNumber + 1));
        if (updated == 0)
        {
            throw new InvalidOperationException($"Player {playerId} was not found");
        }

        var number = await _db.Players.AsNoTracking().Where(x => x.Id == playerId).Select(x => x.SessionNumber)
            .SingleAsync();
        await tx.CommitAsync();
        return number;
    }

    public async Task<AffectData[]> GetAffectsAsync(uint playerId)
    {
        return await _db.PlayerAffects.AsNoTracking()
            .Where(x => x.PlayerId == playerId)
            .Select(x => new AffectData(x.Type, x.ApplyOn, x.Value, x.Flag, x.Duration, x.SpCost))
            .ToArrayAsync();
    }

    internal static void CopyTo(PlayerData data, Player entity)
    {
        entity.Empire = data.Empire;
        entity.PlayerClass = (byte)data.PlayerClass;
        entity.SkillGroup = (byte)data.SkillGroup;
        entity.PlayTime = data.PlayTime;
        entity.Level = data.Level;
        entity.Experience = data.Experience;
        entity.Gold = data.Gold;
        entity.St = data.St;
        entity.Ht = data.Ht;
        entity.Dx = data.Dx;
        entity.Iq = data.Iq;
        entity.PositionX = data.PositionX;
        entity.PositionY = data.PositionY;
        entity.Health = data.Health;
        entity.Mana = data.Mana;
        entity.Stamina = data.Stamina;
        entity.BodyPart = data.BodyPart;
        entity.HairPart = data.HairPart;
        entity.SashPart = data.SashPart;
        entity.GrandMasterNextReadTime = data.GrandMasterNextReadTime;
        entity.MustChangeName |= data.MustChangeName; // a save only ever marks: the rename alone takes the mark off
        // not the Name: it never changes but by RenameAsync, and a copy cached before UniqueNamesIgnoreCase renamed
        // a duplicate would write the old name back and break the unique index
        entity.GivenStatusPoints = data.GivenStatusPoints;
        entity.AvailableStatusPoints = data.AvailableStatusPoints;
        entity.AvailableSkillPoints = data.AvailableSkillPoints;
        entity.RandomHp = data.RandomHp;
        entity.RandomSp = data.RandomSp;
        entity.Alignment = data.Alignment;
        entity.StatResetCount = data.StatResetCount;
        entity.HorseLevel = data.HorseLevel;
        entity.HorseName = data.HorseName;
        entity.HorseNameUntil = data.HorseNameUntil;
        entity.HorseTestDay = data.HorseTestDay;
        entity.HorseHealth = data.HorseHealth;
        entity.HorseStamina = data.HorseStamina;
        entity.HorseOutMs = data.HorseOutMs;
        entity.HorseOutSince = data.HorseOutSince;
        entity.HorseStaminaAt = data.HorseStaminaAt;
        entity.BlockMode = data.BlockMode;
    }

    public async Task<PlayerData?> GetPlayerAsync(uint playerId)
    {
        await _writeBehind.FlushAsync();
        return await _db.Players
            .AsNoTracking()
            .Where(x => x.Id == playerId)
            .SelectPlayerData()
            .SingleOrDefaultAsync();
    }
}
using Microsoft.EntityFrameworkCore;
using Pallasite.API.Core.Models;
using Pallasite.Game.Persistence.Entities;

namespace Pallasite.Game.Persistence;

/// <summary>What the game database did when asked to erase an account</summary>
public enum GameErasure
{
    /// <summary>Nothing of the account is left here (also when there never was)</summary>
    Done,

    /// <summary>A character of the account has permissions: its audit trail names it, so it is not erased and nothing changed</summary>
    Staff,
}

/// <summary>
/// The game's half of erasing an account (S2-64, ADR-007): its characters, their items and yang, their friends, the guild news they
/// wrote, their place in a guild (the leadership goes to the best ranked of the others, or the guild goes if there is nobody),
/// the account's storage and the records of characters it deleted before. One transaction, so a cut in the middle changes nothing;
/// asking again after it finished finds nothing and also answers <see cref="GameErasure.Done"/>.
/// What stays: the item and yang movement lines (character ids and items only, no name, and one new line per thing that went), the
/// guilds and what others wrote.
/// </summary>
public sealed class GameAccountEraser(GameDbContext db, TimeProvider time)
{
    /// <summary>The guilds whose leader changed in the last <see cref="EraseAsync"/>: announce them once it has committed</summary>
    public System.Collections.ObjectModel.Collection<uint> LeadershipMoved { get; } = [];

    public async Task<GameErasure> EraseAsync(Guid accountId, CancellationToken token = default)
    {
        LeadershipMoved.Clear();
        var characters = await db.Players.AsNoTracking().Where(x => x.AccountId == accountId).Select(x => new { x.Id, x.Name, x.Gold }).ToListAsync(token);
        var ids = characters.Select(x => x.Id).ToList();
        if (await db.PermissionUsers.AnyAsync(x => ids.Contains(x.PlayerId), token)) return GameErasure.Staff;

        await using var transaction = await db.Database.BeginTransactionAsync(token);
        var now = time.GetUtcNow().UtcDateTime;
        var operation = Guid.NewGuid();

        // the guilds they own: the leadership goes on, or the guild ends with its last member
        foreach (var guildId in await db.Guilds.Where(x => ids.Contains(x.OwnerId)).Select(x => x.Id).ToListAsync(token))
        {
            var next = await db.GuildMembers.Where(x => x.GuildId == guildId && !ids.Contains(x.PlayerId))
                .OrderByDescending(x => x.IsLeader).ThenBy(x => x.RankPosition).ThenBy(x => x.PlayerId)
                .Select(x => (uint?)x.PlayerId).FirstOrDefaultAsync(token);
            if (next is { } heir)
            {
                await db.GuildMembers.Where(x => x.GuildId == guildId && x.PlayerId == heir)
                    .ExecuteUpdateAsync(x => x.SetProperty(m => m.RankPosition, (byte)1).SetProperty(m => m.IsLeader, true), token);
                await db.Guilds.Where(x => x.Id == guildId).ExecuteUpdateAsync(x => x.SetProperty(g => g.OwnerId, heir), token);
                LeadershipMoved.Add(guildId);
            }
            else
            {
                await db.GuildNews.Where(x => x.GuildId == guildId).ExecuteDeleteAsync(token);
                await db.GuildMembers.Where(x => x.GuildId == guildId).ExecuteDeleteAsync(token);
                await db.GuildRanks.Where(x => x.GuildId == guildId).ExecuteDeleteAsync(token);
                await db.Guilds.Where(x => x.Id == guildId).ExecuteDeleteAsync(token);
            }
        }

        // what they held: one line each in the movement log, before it is gone
        foreach (var item in await db.Items.AsNoTracking().Where(x => ids.Contains(x.PlayerId)).Select(x => new { x.Id, x.ItemId, x.Count, x.PlayerId }).ToListAsync(token))
            db.ItemMovements.Add(new ItemMovement { At = now, Reason = (short)MoveReason.AccountDeleted, OperationId = operation, ItemId = item.Id, Vnum = item.ItemId, Count = item.Count, FromPlayerId = item.PlayerId });
        foreach (var item in await db.StorageItems.AsNoTracking().Where(x => x.AccountId == accountId).Select(x => new { x.Id, x.ItemId, x.Count }).ToListAsync(token))
            db.ItemMovements.Add(new ItemMovement { At = now, Reason = (short)MoveReason.AccountDeleted, OperationId = operation, ItemId = item.Id, Vnum = item.ItemId, Count = item.Count });
        foreach (var character in characters.Where(x => x.Gold != 0))
            db.YangMovements.Add(new YangMovement { At = now, Reason = (short)MoveReason.AccountDeleted, OperationId = operation, PlayerId = character.Id, Delta = -(long)character.Gold, BalanceAfter = 0 });
        await db.SaveChangesAsync(token);

        // what a GM log names (the target of a command) loses the name
        var names = characters.Select(x => x.Name).ToList();
        await db.GmCommandLog.Where(x => x.Target != null && names.Contains(x.Target)).ExecuteUpdateAsync(x => x.SetProperty(e => e.Target, "(erased)"), token);
        // and the name inside the text of the commands (what the GM typed, what the result said) and in the reasons of the management commands
        foreach (var name in names)
        {
            await db.GmCommandLog.Where(x => x.Arguments.Contains(name) || (x.Detail != null && x.Detail.Contains(name)))
                .ExecuteUpdateAsync(x => x.SetProperty(e => e.Arguments, e => e.Arguments.Replace(name, "(erased)"))
                    .SetProperty(e => e.Detail, e => e.Detail == null ? null : e.Detail.Replace(name, "(erased)")), token);
            await db.ManagementCommands.Where(x => x.Reason.Contains(name) || (x.Detail != null && x.Detail.Contains(name)))
                .ExecuteUpdateAsync(x => x.SetProperty(e => e.Reason, e => e.Reason.Replace(name, "(erased)"))
                    .SetProperty(e => e.Detail, e => e.Detail == null ? null : e.Detail.Replace(name, "(erased)")), token);
        }

        await db.GuildNews.Where(x => ids.Contains(x.PlayerId)).ExecuteDeleteAsync(token);
        await db.GuildMembers.Where(x => ids.Contains(x.PlayerId)).ExecuteDeleteAsync(token);
        await db.PlayerFriends.Where(x => ids.Contains(x.PlayerId) || ids.Contains(x.FriendId)).ExecuteDeleteAsync(token);
        await db.Items.Where(x => ids.Contains(x.PlayerId)).ExecuteDeleteAsync(token);
        await db.PlayerSkills.Where(x => ids.Contains(x.PlayerId)).ExecuteDeleteAsync(token); // no foreign key: not removed with the player
        await db.StorageItems.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(token);
        await db.AccountStorages.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(token);
        await db.DeletedPlayers.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(token);
        await db.Players.Where(x => x.AccountId == accountId).ExecuteDeleteAsync(token); // the rest (shortcuts, affects, quests) goes with them
        await transaction.CommitAsync(token);
        return GameErasure.Done;
    }
}

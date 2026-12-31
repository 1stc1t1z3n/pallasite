using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.Game.PacketHandlers.Game.Guild;
using Pallasite.Game.Persistence;
using Pallasite.Game.Services;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.World.Entities;

// The refine at the blacksmith or with a scroll (F2-03, docs/design/items/item-upgrading.md): the window, the rules and the draw
// are in ItemRefinement; what has to touch the player's own state (rows, gold, client) is here.
public partial class PlayerEntity
{
    private ItemRefinement? _refinement;

    /// <summary>The refine the player has open (an offer waiting for the confirmation), if any</summary>
    internal ItemRefinement Refinement => _refinement ??= new ItemRefinement(_itemManager,
        _scope.ServiceProvider.GetService<RefineTables>() ?? RefineTables.Empty);

    /// <summary>
    /// The result of a refine, in one write unit with everything it costs: <paramref name="uses"/> (materials and the
    /// scroll) used up, <paramref name="target"/> destroyed (<paramref name="destroy"/>) or turned into
    /// <paramref name="vnum"/> (0: unchanged), and <paramref name="gold"/> paid. The database gets all or nothing;
    /// the client and the cache follow only after the commit. A refusal puts every count, the vnum and the gold back
    /// and throws <see cref="DeadLetterException"/>. Every item in it is held (<see cref="Inventory.Mark"/>) until
    /// it is decided. <paramref name="failed"/> says the refine failed and the item stays (or goes one level down): its own reason in the movement log. <paramref name="changes"/>, when given, are the sockets and bonuses the target gets (new arrays): a stone,
    /// a bonus item or a sash used on it (<see cref="UseOneOnAsync"/>), which is this same write with one item used up.
    /// </summary>
    internal async Task RefineAsync(IReadOnlyList<(ItemInstance Item, byte Uses)> uses, ItemInstance target,
        uint vnum, bool destroy, uint gold, (int[] Sockets, ItemAttribute[] Attributes)? changes = null, bool failed = false,
        GuildMoney? share = null, MoveReason? reason = null)
    {
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(target);
        using var move = MoveScope.Begin(reason ?? (destroy ? MoveReason.UpgradeFailed : failed ? MoveReason.UpgradeKept : MoveReason.UpgradeSuccess));
        foreach (var (item, _) in uses) Bag.Mark(item);
        Bag.Mark(target);
        try
        {
            await RefineMarkedAsync(uses, target, vnum, destroy, gold, changes, share);
        }
        finally
        {
            Bag.Unmark(target);
            foreach (var (item, _) in uses) Bag.Unmark(item);
        }
    }

    private async Task RefineMarkedAsync(IReadOnlyList<(ItemInstance Item, byte Uses)> uses, ItemInstance target,
        uint vnum, bool destroy, uint gold, (int[] Sockets, ItemAttribute[] Attributes)? changes, GuildMoney? share)
    {
        var (oldSockets, oldAttributes) = (target.Sockets, target.Attributes);
        var counts = new byte[uses.Count];
        for (var i = 0; i < uses.Count; i++) counts[i] = uses[i].Item.Count;
        var oldVnum = target.ItemId;
        uint charged = 0;
        var committing = false;
        try
        {
            using var unit = BeginCommitUnit(); // put back on any exception below, so nothing of it is written then
            if (destroy)
            {
                await _itemRepository.DeleteItemAsync(target);
            }
            else if (vnum != 0 || changes is not null)
            {
                if (vnum != 0) target.ItemId = vnum;
                if (changes is { } c) (target.Sockets, target.Attributes) = c;
                await _itemRepository.SaveItemToDatabaseAsync(target);
            }

            foreach (var (item, use) in uses)
            {
                if (item.Count == use)
                {
                    await _itemRepository.DeleteItemAsync(item);
                }
                else
                {
                    item.Count -= use;
                    await _itemRepository.SaveItemToDatabaseAsync(item);
                }
            }

            if (gold != 0)
            {
                var before = Player.Gold;
                AddPoint(EPoint.GOLD, -(int)gold);
                charged = before - Player.Gold;
            }

            // the guild's part of a stranger's fee, in the same unit (never on top of the fee)
            if (share is not null) _writeBehind?.ShareGuildMoney(Player.Id, share, _session);

            committing = true;
            await unit.CommitAsync();
        }
        catch (Exception e)
        {
            // an unknown outcome puts nothing back and ends the session (KnownNotWritten)
            if (KnownNotWritten(e, committing, "refine or use on an item"))
            {
                (target.Sockets, target.Attributes, target.ItemId) = (oldSockets, oldAttributes, oldVnum);
                for (var i = 0; i < uses.Count; i++) uses[i].Item.Count = counts[i];
                // Gives back only what was charged (as UseOneOnAsync): a gold change meanwhile stays
                Player.Gold += charged;
            }

            throw;
        }

        if (share is not null) TellShare(share, gold);
        if (gold != 0) this.SendPoints();
        if (destroy)
        {
            await RemoveAndForgetAsync(target);
        }
        else
        {
            this.SendItem(target);
        }

        for (var i = 0; i < uses.Count; i++)
        {
            var used = uses[i].Item;
            if (counts[i] == uses[i].Uses) await RemoveAndForgetAsync(used);
            else this.SendItem(used);
        }
    }

    /// <summary>The log line of a guild's share, and the guild's windows</summary>
    private void TellShare(GuildMoney share, uint fee)
    {
        var written = share.Written ?? share.Amount;
        _logger.LogInformation("Guild money: {Amount} yang of a fee of {Fee} to guild {GuildId}, {Lost} lost to the most it keeps", written, fee,
            share.GuildId, share.Amount - written);
        EconomyMeter.Yang(MoveReason.GuildShare, written); // the fee counts as destroyed whole: this part stayed in the game
        GameEventManager.RunWithoutWaiting(GuildMoneyHandler.TellAsync(this, share.GuildId), _logger);
    }

    private async Task RemoveAndForgetAsync(ItemInstance item)
    {
        RemoveItem(item);
        this.SendRemoveItem(item.Window, (ushort)item.Position);
        await item.DestroyAsync(_cacheManager);
    }
}

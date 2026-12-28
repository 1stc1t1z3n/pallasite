using System.Globalization;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.API.Packets.Refine;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PlayerUtils;

/// <summary>What a refine does to the item (see <see cref="Refine.Decide"/>)</summary>
public enum RefineOutcome
{
    /// <summary>It becomes the next vnum; sockets and bonuses stay</summary>
    Upgraded,

    /// <summary>The item is gone</summary>
    Destroyed,

    /// <summary>The blessing took it one level down</summary>
    Downgraded,

    /// <summary>Materials and yang are gone, the item stays as it was</summary>
    Unchanged,
}

/// <summary>The rules of the refine as pure functions (tables of cases in the tests)</summary>
internal static class Refine
{
    /// <summary>The type of the blacksmith's refine (the client's normal refine type)</summary>
    public const byte NORMAL = 0;

    /// <summary>The refine set of the item and its row, or null when the item can't be refined (no next vnum, no row)</summary>
    public static RefineRow? Row(ItemData proto, RefineTables tables)
    {
        ArgumentNullException.ThrowIfNull(proto);
        ArgumentNullException.ThrowIfNull(tables);
        return proto.UpgradeId != 0 && tables.Rows.TryGetValue(proto.UpgradeSet, out var row) ? row : null;
    }

    /// <summary>The level of the item: the number after the last + of its name (0 without one), as the client shows it</summary>
    public static int Level(ItemData proto)
    {
        ArgumentNullException.ThrowIfNull(proto);
        var plus = proto.Name.LastIndexOf('+');
        return plus >= 0 && int.TryParse(proto.Name.AsSpan(plus + 1), out var level) && level >= 0 ? level : 0;
    }

    /// <summary>The real chance in %: the table's, the table's plus the scroll's points, or the scroll's own (fixed, or by level 0 to 8)</summary>
    public static int Chance(RefineScroll? scroll, int tableChance, int level) => scroll?.Kind switch
    {
        RefineScrollKind.Fixed => scroll.Chances[0],
        RefineScrollKind.Table => Math.Min(100, tableChance + scroll.Chances[0]),
        RefineScrollKind.Levels => scroll.Chances[Math.Clamp(level, 0, scroll.Chances.Length - 1)],
        _ => tableChance,
    };

    /// <summary>Whether the scroll works at this level (only a fixed one can be limited to some levels)</summary>
    public static bool Allows(RefineScroll? scroll, int level) =>
        scroll is not { Kind: RefineScrollKind.Fixed } || level >= scroll.MinLevel && level <= scroll.MaxLevel;

    /// <summary>What the client is told, to warn the player: 0 blacksmith, 2 the item may go down, 3 may be destroyed, 5 no warning (it cannot fail, or fails with no loss)</summary>
    public static byte ClientType(RefineScroll? scroll, int chance) => scroll?.Kind switch
    {
        null => NORMAL,
        RefineScrollKind.Destroy => 3,
        RefineScrollKind.Stone => 5, // the client has no text for "stays as it was": the one with no warning is the true one
        RefineScrollKind.Fixed or RefineScrollKind.Table when chance >= 100 => 5,
        _ => 2,
    };

    /// <summary>Works when the draw (1 to 100) is not above the chance</summary>
    public static bool Succeeds(int roll, int probability) => roll <= probability;

    /// <summary>What happens to the item: <paramref name="scroll"/> is null at the blacksmith, where a failure destroys it</summary>
    public static RefineOutcome Decide(RefineScrollKind? scroll, bool success, bool hasLowerLevel) =>
        success ? RefineOutcome.Upgraded : scroll switch
        {
            null or RefineScrollKind.Destroy => RefineOutcome.Destroyed,
            RefineScrollKind.Stone => RefineOutcome.Unchanged,
            _ => hasLowerLevel ? RefineOutcome.Downgraded : RefineOutcome.Unchanged,
        };

    /// <summary>The vnum one level down (the previous vnum, if its next one is this item and it has the same size), or 0</summary>
    public static uint LowerVnum(IItemManager items, ItemData proto)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(proto);
        return proto.Id > 0 && items.GetItem(proto.Id - 1) is { } lower && lower.UpgradeId == proto.Id &&
               lower.Size == proto.Size
            ? lower.Id
            : 0;
    }
}

/// <summary>
/// The refine of one player (F2-03): an offer the blacksmith or a scroll made, and its confirmation. The offer shows
/// what the server will charge; at the confirmation everything is checked again (the item, the materials, the yang,
/// the distance, the numbers shown), the draw is made, the result reaches the database in one unit
/// (<see cref="PlayerEntity.RefineAsync"/>) and only then the player sees it.
/// </summary>
// All of it runs on the tick (ADR-001). The offer is dropped before the first await of the confirmation, so a repeated
// request finds nothing; the items in the commit are held (Inventory.Mark) until it is decided.
internal sealed class ItemRefinement(IItemManager items, RefineTables tables)
{
    /// <summary>How far from the blacksmith the confirmation still works (as the sash window)</summary>
    internal const int MAX_DISTANCE = 2000;

    private Offer? _offer;

    /// <summary>What the player was shown: the same numbers must hold at the confirmation</summary>
    private sealed record Offer(ItemInstance Item, ItemInstance? Scroll, IEntity? Npc, byte Type, byte Cell,
        uint ResultVnum, RefineRow Row, int Chance, ISmithTerms? Smith = null)
    {
        public bool Same(Offer other) =>
            ResultVnum == other.ResultVnum && Row.Cost == other.Row.Cost && Chance == other.Chance &&
            Row.Materials.SequenceEqual(other.Row.Materials);
    }

    public bool IsOpen => _offer is not null;

    /// <summary>The NPC refines what is given to it</summary>
    public bool IsBlacksmith(uint npc) => tables.Blacksmiths.Contains(npc);

    /// <summary>The item given to a blacksmith: shows the window, or says why not</summary>
    public void OpenAtNpc(PlayerEntity player, IEntity npc, ItemInstance item) =>
        Open(player, item, null, npc);

    /// <summary>The item given to a smith with terms of his own (a rest floor's, a guild's): the same window, on his terms</summary>
    public void OpenAtSmith(PlayerEntity player, ISmithTerms smith, ItemInstance item) =>
        Open(player, item, null, smith.Npc, smith);

    /// <summary>A refine scroll used on an item: shows the window, or says why not</summary>
    public void OpenWithScroll(PlayerEntity player, ItemInstance scroll, ItemInstance item) =>
        Open(player, item, scroll, null);

    public void Cancel() => _offer = null;

    private void Open(PlayerEntity player, ItemInstance item, ItemInstance? scroll, IEntity? npc, ISmithTerms? smith = null)
    {
        _offer = null;
        if (Check(player, item, scroll, npc, smith, out var offer) is { } refusal)
        {
            player.SendText(refusal);
            return;
        }

        _offer = offer;
        var info = new RefineInformation
        {
            Type = offer!.Type, Position = offer.Cell, SourceVnum = item.ItemId, ResultVnum = offer.ResultVnum,
            MaterialCount = (byte)offer.Row.Materials.Length, Cost = (int)Math.Min(offer.Row.Cost, int.MaxValue),
            Probability = offer.Chance,
        };
        for (var i = 0; i < offer.Row.Materials.Length; i++)
        {
            info.Materials[i] = new RefineMaterial { Vnum = offer.Row.Materials[i].Vnum, Count = offer.Row.Materials[i].Count };
        }

        player.Connection.Send(info);
        if (smith is not null) player.SendText(smith.Asks, offer.Chance, offer.Row.Cost);
    }

    /// <summary>What the client answers (CG REFINE): 255 and 255 cancel; the rest confirms the offer</summary>
    public async Task ConfirmAsync(PlayerEntity player, byte cell, byte type)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (cell == RefineRequest.CANCEL && type == RefineRequest.CANCEL)
        {
            _offer = null;
            return;
        }

        if (_offer is not { } shown)
        {
            return; // no offer (cancelled, already confirmed, or never made): a repeated request does nothing twice
        }

        _offer = null; // before anything awaits
        if (cell != shown.Cell || type != shown.Type)
        {
            player.SendText(Texts.Upgrade.Mismatch);
            return;
        }

        if (Check(player, shown.Item, shown.Scroll, shown.Npc, shown.Smith, out var now) is { } refusal)
        {
            player.SendText(refusal);
            return;
        }

        if (!shown.Same(now!))
        {
            player.SendText(Texts.Upgrade.ValuesChanged);
            return;
        }

        var item = shown.Item;
        var proto = items.GetItem(item.ItemId)!;
        var cost = now!.Row.Cost;
        if (player.GetPoint(EPoint.GOLD) < cost)
        {
            player.SendText(Texts.Upgrade.NotEnoughYangFor, cost);
            return;
        }

        if (Plan(player, item, shown.Scroll, now.Row, out var uses) is { } missing)
        {
            player.SendText(Texts.Upgrade.MissingMaterials, missing.Count, missing.Name);
            return;
        }

        var success = Refine.Succeeds(player.RollInclusive(1, 100), now.Chance);
        RefineScrollKind? kind = shown.Scroll is null ? null : tables.Scrolls[shown.Scroll.ItemId].Kind;
        var lower = Refine.LowerVnum(items, proto);
        var outcome = Refine.Decide(kind, success, lower != 0);
        var (vnum, destroy) = outcome switch
        {
            RefineOutcome.Upgraded => (now.ResultVnum, false),
            RefineOutcome.Downgraded => (lower, false),
            RefineOutcome.Destroyed => (0u, true),
            _ => (0u, false),
        };

        shown.Smith?.Spend(player.Player.Id); // before anything waits: a second confirmation finds no try
        try
        {
            await player.RefineAsync(uses, item, vnum, destroy, cost, failed: outcome is RefineOutcome.Unchanged or RefineOutcome.Downgraded,
                share: shown.Smith?.Share(cost));
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
        {
            shown.Smith?.GiveBack(player.Player.Id);
            player.SendText(Texts.Upgrade.NotSaved);
            throw;
        }
        catch (WriteOutcomeUnknownException)
        {
            // it may have been written: nothing is given back and the session ends; the next login shows what the database has
            player.SendText(Texts.Upgrade.OutcomeUnknown);
            throw;
        }

        // decided and written: now the player sees it
        var name = Name(vnum != 0 && items.GetItem(vnum) is { } result ? result : proto);
        player.SendText(outcome switch
        {
            RefineOutcome.Upgraded => Texts.Upgrade.Succeeded,
            RefineOutcome.Destroyed => Texts.Upgrade.Destroyed,
            RefineOutcome.Downgraded => Texts.Upgrade.Downgraded,
            _ => Texts.Upgrade.Failed,
        }, name);
        player.SendChatCommand(success ? "RefineSuceeded" : "RefineFailed");
    }

    /// <summary>Why the offer can't be made or kept (null: it can, <paramref name="offer"/> is it; Text.None: say nothing)</summary>
    private Text? Check(PlayerEntity player, ItemInstance item, ItemInstance? scroll, IEntity? npc, ISmithTerms? smith, out Offer? offer)
    {
        offer = null;
        if (npc is not null && player.MountVnum != 0) return Texts.Horse.NotInTheSaddle; // the blacksmith is not asked from the saddle
        if (player.Dead || player.CurrentQuest is not null)
        {
            return Text.None;
        }

        if (player.YangBusy) return Texts.Market.Busy;

        if (tables.Rows.Count == 0)
        {
            return Texts.Upgrade.Disabled;
        }

        if (player.Trade is not null || player.SashWindow.IsOpen || player.WarpTo is not null)
        {
            return Texts.Upgrade.Busy;
        }

        if (player.PendingTrades > 0)
        {
            return Texts.Trade.StillSaving;
        }

        if (smith?.Left is { } left) return left; // before the distance: a smith pulled down is in no map
        if (npc is not null && (npc.Map != player.Map || player.DistanceTo(npc) > MAX_DISTANCE))
        {
            return Texts.Upgrade.BlacksmithTooFar;
        }

        if (!InBag(player, item) || (scroll is not null && (!InBag(player, scroll) || ReferenceEquals(item, scroll))))
        {
            return Texts.Upgrade.ItemMoved;
        }

        if (player.IsHeld(item) || (scroll is not null && player.IsHeld(scroll)))
        {
            return Texts.Upgrade.ItemUnavailable;
        }

        if (item.Count != 1)
        {
            return Texts.Upgrade.OneAtATime;
        }

        if (items.GetItem(item.ItemId) is not { } proto)
        {
            return Text.None;
        }

        if (smith?.Refuses(player.Player.Id, proto) is { } no)
        {
            return no;
        }

        // another size would not match the cells the item holds in the bag
        if (proto.UpgradeId == 0 || items.GetItem(proto.UpgradeId) is not { } next || next.Size != proto.Size)
        {
            return Texts.Upgrade.MaxLevel;
        }

        if (scroll is not null && !tables.Scrolls.ContainsKey(scroll.ItemId))
        {
            return Text.None;
        }

        if (Refine.Row(proto, tables) is not { } row)
        {
            return Texts.Upgrade.NotHere;
        }

        if (smith is not null) row = smith.Terms(row);
        var rule = scroll is null ? null : tables.Scrolls[scroll.ItemId];
        var level = Refine.Level(proto);
        if (!Refine.Allows(rule, level))
        {
            return Texts.Upgrade.ScrollWrongLevel;
        }

        var chance = Refine.Chance(rule, row.Probability, level);
        offer = new Offer(item, scroll, npc, Refine.ClientType(rule, chance), (byte)item.Position, proto.UpgradeId, row, chance, smith);
        return null;
    }

    /// <summary>
    /// The scroll and the materials to take (stack by stack, in the order of the bag), or what is missing. Every item
    /// is counted once: a stack never gives more than it holds.
    /// </summary>
    private (uint Count, string Name)? Plan(PlayerEntity player, ItemInstance item, ItemInstance? scroll, RefineRow row,
        out List<(ItemInstance Item, byte Uses)> uses)
    {
        var taken = new Dictionary<ItemInstance, byte>(ReferenceEqualityComparer.Instance);
        if (scroll is not null) taken[scroll] = 1;
        var stacks = player.Inventory.Items.Where(x => InBag(player, x) && !ReferenceEquals(x, item) && !player.IsHeld(x))
            .OrderBy(x => x.Position).ToList();
        (uint Count, string Name)? missing = null;
        foreach (var (vnum, count) in row.Materials)
        {
            var left = count;
            foreach (var stack in stacks.OfNumber(vnum))
            {
                var free = stack.Count - taken.GetValueOrDefault(stack);
                var use = (byte)Math.Min(left, free);
                if (use == 0) continue;
                taken[stack] = (byte)(taken.GetValueOrDefault(stack) + use);
                left -= use;
                if (left == 0) break;
            }

            if (left > 0)
            {
                var proto = items.GetItem(vnum);
                missing ??= (left, proto is null ? vnum.ToString(CultureInfo.InvariantCulture) : Name(proto));
            }
        }

        uses = [.. taken.Select(x => (x.Key, x.Value))];
        return missing;
    }

    private static bool InBag(PlayerEntity player, ItemInstance item) =>
        item.Window == WindowType.INVENTORY && item.Position < player.Inventory.Size && item.Position <= byte.MaxValue &&
        item.PlayerId == player.Player.Id && ReferenceEquals(player.Inventory.GetItem((ushort)item.Position), item);

    private static string Name(ItemData proto) => proto.TranslatedName.Length > 0 ? proto.TranslatedName : proto.Name;
}

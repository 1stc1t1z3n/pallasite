using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Game.Jewellery;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PacketHandlers.Game;

/// <summary>
/// One item used on another (an item use with a target cell): metin stones on weapons and armour and the items that add or change bonuses (USE_ADD_ATTRIBUTE, USE_ADD_ATTRIBUTE2,
/// USE_CHANGE_ATTRIBUTE, and 71051/71052 for the rare ones), and the sash cleaning scroll (F2-24). Both items must be
/// the player's own, in the inventory and not worn, nor held (expired, or in the sash window). A refused use keeps the
/// item; a failed roll uses it up.
/// </summary>
internal class ItemUseToItemHandler(IItemManager itemManager, ItemAttributeTables tables,
    RefineTables? refine = null, Fishing.FishingService? fishing = null, Jewellery.JewelleryOres? ores = null,
    Drops.SpecialItemGroups? boxes = null)
    : IGamePacketHandler<ItemUseToItem>
{
    // EUseSubTypes
    private const byte USE_SPECIAL = 10, USE_DETACHMENT = 14, USE_CHANGE_ATTRIBUTE = 18, USE_ADD_ATTRIBUTE = 19,
        USE_ADD_ATTRIBUTE2 = 22,
        USE_CLEAN_SOCKET = 17;

    private const uint EXTRACTION_SCROLL = 25100, CORRECTION_SCROLL = 39033, SHOP_CORRECTION_SCROLL = 71109;

    private const int SASH_CLEAN = 7; // the VALUE0 that marks a sash cleaner: a detachment with VALUE0 7 (85009)
    private const uint ADD_RARE = 71051, CHANGE_RARE = 71052, CHANGE_76014 = 76014;

    // the green ones (the original hard-codes them): only weapons and body armour up to level 40
    private static readonly uint[] UpToLevel40 = [71151, 76023, 71152, 76024];

    public async Task ExecuteAsync(GamePacketContext<ItemUseToItem> ctx, CancellationToken token = default)
    {
        if (ctx.Connection.Player is not PlayerEntity player)
        {
            ctx.Connection.Close();
            return;
        }

        if (player.OwnShop is not null)
        {
            player.SendText(Texts.Items.CloseShopFirst); // a shop is open: no items are used
            return;
        }
        if (player.RefuseInQuiz()) return;
        if (player.InRound)
        {
            player.SendText(Texts.Match.NoUse); // nothing from the bag in a match (docs/design/combat/arenas.md, section 3)
            return;
        }

        var packet = ctx.Packet;
        // a drag that cannot do anything says why, whatever was dragged
        if (packet.SourceWindow == WindowType.INVENTORY && packet.TargetWindow == WindowType.INVENTORY && InBagPosition(player, packet.SourcePosition) &&
            player.GetItem(packet.SourceWindow, packet.SourcePosition) is { } dragged &&
            player.GetItem(packet.TargetWindow, packet.TargetPosition) is { } onto &&
            (ReferenceEquals(dragged, onto) || player.IsHeld(dragged) || player.IsHeld(onto)))
        {
            player.SendText(ReferenceEquals(dragged, onto) ? Texts.Items.ItemOnItself : Texts.Items.ItemInUse);
            return;
        }

        // a key onto a chest of the bag
        if (packet.SourceWindow == WindowType.INVENTORY && packet.TargetWindow == WindowType.INVENTORY && InBagPosition(player, packet.SourcePosition) &&
            InBagPosition(player, packet.TargetPosition) && player.GetItem(packet.SourceWindow, packet.SourcePosition) is { } key &&
            itemManager.GetItem(key.ItemId) is { } keyProto && keyProto.IsType(EItemType.TREASURE_KEY) &&
            player.GetItem(packet.TargetWindow, packet.TargetPosition) is { } chest)
        {
            await OpenChestAsync(player, key, keyProto, chest);
            return;
        }

        // a bait onto the rod in the hand (the target is worn, so the checks below do not fit it)
        if (fishing is not null && packet.SourceWindow == WindowType.INVENTORY && InBagPosition(player, packet.SourcePosition) &&
            player.GetItem(packet.SourceWindow, packet.SourcePosition) is { } bait && !player.IsHeld(bait) && fishing.File.BaitOf(bait.ItemId) is not null &&
            player.GetItem(packet.TargetWindow, packet.TargetPosition) is { } rod)
        {
            await fishing.UseBaitAsync(player, bait, rod); // onto anything but the worn rod, it says so
            return;
        }

        // a USE item with no effect on another item: said here, wherever the target is, and not spent
        if (packet.SourceWindow == WindowType.INVENTORY && InBagPosition(player, packet.SourcePosition) &&
            player.GetItem(packet.SourceWindow, packet.SourcePosition) is { } useless && player.GetItem(packet.TargetWindow, packet.TargetPosition) is not null &&
            itemManager.GetItem(useless.ItemId) is { } uselessProto && uselessProto.IsType(EItemType.USE) && !WorksOnAnItem(useless.ItemId, uselessProto))
        {
            player.SendText(Texts.Items.NoEffectYet);
            return;
        }

        // a diamond or an ore on a piece of jewellery: a worn piece is answered, not dropped by the checks below
        if (packet.SourceWindow == WindowType.INVENTORY && packet.TargetWindow == WindowType.INVENTORY && InBagPosition(player, packet.SourcePosition) &&
            player.GetItem(packet.SourceWindow, packet.SourcePosition) is { } gem && itemManager.GetItem(gem.ItemId) is { } gemProto &&
            gemProto.IsType(EItemType.USE) && gemProto.Subtype is JewelleryRules.UseOpenPlace or JewelleryRules.UseOre)
        {
            if (player.GetItem(packet.TargetWindow, packet.TargetPosition) is { } piece && !player.IsHeld(gem) &&
                itemManager.GetItem(piece.ItemId) is { } pieceProto)
            {
                await player.UseOnJewelleryAsync(gem, gemProto.Subtype, piece, pieceProto, ores);
            }

            return;
        }

        if (packet.SourceWindow != WindowType.INVENTORY || packet.TargetWindow != WindowType.INVENTORY ||
            player.GetItem(packet.SourceWindow, packet.SourcePosition) is not { } source ||
            player.GetItem(packet.TargetWindow, packet.TargetPosition) is not { } target ||
            !InBag(player, source) ||
            itemManager.GetItem(source.ItemId) is not { } sourceProto ||
            itemManager.GetItem(target.ItemId) is not { } targetProto ||
            player.IsHeld(source)) // expired (F2-05) or in the sash window (F2-04)
        {
            return;
        }

        // only a stone, a USE item with an effect (checked above) or a refine scroll goes onto another item
        if (!sourceProto.IsType(EItemType.USE) && !sourceProto.IsType(EItemType.METIN) && refine?.Scrolls.ContainsKey(source.ItemId) != true)
        {
            player.SendText(Texts.Items.NoEffectYet);
            return;
        }

        if (!InBag(player, target))
        {
            player.SendText(Texts.Items.TakeOffFirst);
            return;
        }

        if (refine?.Scrolls.ContainsKey(source.ItemId) == true) // a refine scroll (F2-03): the window, then the confirmation
        {
            player.Refinement.OpenWithScroll(player, source, target);
            return;
        }

        if (sourceProto.IsType(EItemType.USE) && sourceProto.Subtype == USE_DETACHMENT &&
            sourceProto.Values.ElementAtOrDefault(0) == SASH_CLEAN)
        {
            await CleanSashAsync(player, source, target, targetProto);
            return;
        }

        if (source.ItemId is EXTRACTION_SCROLL or CORRECTION_SCROLL or SHOP_CORRECTION_SCROLL)
        {
            await TakeStonesOutAsync(player, source, target, targetProto);
            return;
        }

        if (sourceProto.IsType(EItemType.USE) && sourceProto.Subtype == USE_CLEAN_SOCKET)
        {
            await CleanSocketAsync(player, source, target, targetProto);
            return;
        }

        if (sourceProto.IsType(EItemType.USE))
        {
            await UseBonusItemAsync(player, source, sourceProto, target, targetProto);
            return;
        }

        if (MetinStones.FreeSocket(itemManager, sourceProto, target, targetProto, out var refusal) is not { } socket)
        {
            player.SendText(refusal!);
            return;
        }

        player.SendText(await player.InsertStoneAsync(source, target, socket)
            ? Texts.Upgrade.StoneInserted
            : Texts.Upgrade.StoneBroke);
    }

    /// <summary>
    /// A chest opens with the key of its first value: one of each goes in the unit that gives the prize, with no chance to fail
    /// (docs/design/items/item-boxes.md). Anything refused spends nothing.
    /// </summary>
    private async Task OpenChestAsync(PlayerEntity player, ItemInstance key, ItemData keyProto, ItemInstance chest)
    {
        if (itemManager.GetItem(chest.ItemId) is not { } chestProto || !chestProto.IsType(EItemType.TREASURE_BOX) ||
            keyProto.Values.ElementAtOrDefault(0) is var opens && (opens == 0 || chestProto.Values.ElementAtOrDefault(0) != opens)) // 0 opens nothing
        {
            player.SendText(Texts.Boxes.WrongKey);
            return;
        }

        if (player.Trade is not null)
        {
            player.SendText(Texts.Boxes.NotWhileTrading);
            return;
        }

        if (boxes?.Get(chest.ItemId) is not { } group)
        {
            player.SendText(Texts.Items.NoEffectYet);
            return;
        }

        switch (await player.OpenBoxAsync(chest, group, key))
        {
            case PlayerEntity.BoxResult.NoSpace:
                player.SendText(Texts.Boxes.NoSpace);
                break;
            case PlayerEntity.BoxResult.TooMuchYang:
                player.SendText(Texts.Boxes.TooMuchYang);
                break;
            case PlayerEntity.BoxResult.Unavailable:
                player.SayWhy(player.WhyNoBox);
                break;
        }
    }

    /// <summary>The USE items that do something when dragged onto another item; the handler below has a branch for each</summary>
    private bool WorksOnAnItem(uint vnum, ItemData proto) => refine?.Scrolls.ContainsKey(vnum) == true || vnum is EXTRACTION_SCROLL or CORRECTION_SCROLL or SHOP_CORRECTION_SCROLL || proto.Subtype switch
    {
        USE_DETACHMENT => proto.Values.ElementAtOrDefault(0) == SASH_CLEAN,
        USE_SPECIAL => vnum is ADD_RARE or CHANGE_RARE,
        USE_CLEAN_SOCKET or USE_CHANGE_ATTRIBUTE or USE_ADD_ATTRIBUTE or USE_ADD_ATTRIBUTE2 or JewelleryRules.UseOpenPlace or JewelleryRules.UseOre => true,
        _ => false,
    };

    private async Task UseBonusItemAsync(PlayerEntity player, ItemInstance item, ItemData proto,
        ItemInstance target, ItemData targetProto)
    {
        var bonuses = (ItemAttribute[])target.Attributes.Clone();
        var rare = proto.Subtype == USE_SPECIAL && item.ItemId is ADD_RARE or CHANGE_RARE;
        if (targetProto.IsType(EItemType.COSTUME) || ItemBonuses.AttributeSet(targetProto) < 0)
        {
            player.SendText(Texts.Items.BonusesLocked);
            return;
        }

        if (UpToLevel40.Contains(item.ItemId) && !UpToLevel40Target(targetProto))
        {
            player.SendText(Texts.Items.UpToLevel40Only);
            return;
        }

        Text message;
        var count = ItemBonuses.Count(bonuses);
        switch (rare ? item.ItemId : proto.Subtype)
        {
            case ADD_RARE:
                if (!ItemBonuses.AddRare(tables.Rare, targetProto, bonuses, player.RollInclusive))
                {
                    player.SendText(Texts.Items.NoMoreRareBonuses);
                    return;
                }

                message = Texts.Items.RareBonusAdded;
                break;
            case CHANGE_RARE:
                if (!ItemBonuses.ChangeRare(tables.Rare, targetProto, bonuses, player.RollInclusive))
                {
                    player.SendText(Texts.Items.NoRareBonusToChange);
                    return;
                }

                message = Texts.Items.RareBonusesChanged;
                break;
            case USE_CHANGE_ATTRIBUTE:
                if (count == 0)
                {
                    player.SendText(Texts.Items.NoBonusToChange);
                    return;
                }

                ItemBonuses.Change(tables.Normal, targetProto, bonuses,
                    item.ItemId == CHANGE_76014 ? ItemBonuses.ChangeLevels76014 : ItemBonuses.ChangeLevels,
                    player.RollInclusive);
                message = Texts.Items.BonusesChanged;
                break;
            case USE_ADD_ATTRIBUTE when count >= 4:
                player.SendText(Texts.Items.NoMoreBonuses);
                return;
            case USE_ADD_ATTRIBUTE2 when count != 4:
                player.SendText(count < 4 ? Texts.Items.AddBonusesFirst : Texts.Items.NoMoreBonuses);
                return;
            case USE_ADD_ATTRIBUTE:
            case USE_ADD_ATTRIBUTE2: // the chance falls with the bonuses already there
                if (player.RollInclusive(1, 100) <= ItemBonuses.AddPercent[count])
                {
                    ItemBonuses.Add(tables.Normal, targetProto, bonuses, player.RollInclusive);
                    message = Texts.Items.BonusAdded;
                }
                else
                {
                    bonuses = target.Attributes; // used up, nothing added
                    message = Texts.Items.BonusNotAdded;
                }

                break;
            default: // a subtype let through without a case of its own spends nothing
                player.SendText(Texts.Items.NoEffectYet);
                return;
        }

        await player.UseOneOnAsync(item, target, target.Sockets, bonuses);
        player.SendText(message);
    }

    /// <summary>
    /// The cleaning scroll (cleaning the sash): the sash forgets the absorbed item and its 7 bonuses, and keeps
    /// its grade (the vnum) and its absorption %; one scroll is used up, in the same unit as the sash. Only a sash
    /// (costume type and sash subtype: the original checks either, and cleaned a bow, subtype 2 too) that absorbed
    /// something.
    /// </summary>
    private static async Task CleanSashAsync(PlayerEntity player, ItemInstance scroll, ItemInstance sash,
        ItemData sashProto)
    {
        if (!Sash.IsSash(sashProto))
        {
            player.SendText(Texts.Items.CleansOnlySashes);
            return;
        }

        if (sash.Sockets[Sash.ABSORBED_SOCKET] <= 0)
        {
            player.SendText(Texts.Items.SashNothingAbsorbed);
            return;
        }

        var sockets = (int[])sash.Sockets.Clone();
        sockets[Sash.ABSORBED_SOCKET] = 0;
        await player.UseOneOnAsync(scroll, sash, sockets, new ItemAttribute[ItemInstance.ATTRIBUTE_COUNT]);
        player.SendText(Texts.Items.SashCleaned);
    }

    /// <summary>
    /// The extraction scroll gives back every whole stone of a weapon or an armour and leaves a broken one in each place; the scroll of correction gives
    /// back the last and leaves its place open (docs/design/items/items-use.md). The stones, the piece and the scroll are written in one unit, and with no
    /// room for the stones nothing is spent
    /// </summary>
    private async Task TakeStonesOutAsync(PlayerEntity player, ItemInstance scroll, ItemInstance piece, ItemData pieceProto)
    {
        var all = scroll.ItemId == EXTRACTION_SCROLL;
        var sockets = (int[])piece.Sockets.Clone();
        var stones = new List<ItemInstance>();
        for (var i = sockets.Length - 1; i >= 0 && MetinStones.TakesStones(pieceProto) && (all || stones.Count == 0); i--)
        {
            if (MetinStones.Stone(itemManager, piece.Sockets[i]) is not { } stone) continue;
            var taken = itemManager.CreateItem(stone, 1);
            taken.Bound = piece.Bound; // what comes out of a bound piece does not change hands either
            stones.Add(taken);
            sockets[i] = all ? (int)MetinStones.BROKEN_STONE : 1;
        }

        if (stones.Count == 0)
        {
            player.SendText(Texts.Items.NoStoneToTake);
            return;
        }

        var before = piece.Sockets;
        PlayerEntity.Granted granted;
        player.Bag.Mark(piece);
        try
        {
            granted = await player.GrantAsync(new PlayerEntity.Grant(stones, Spend: scroll, InUnit: () =>
            {
                piece.Sockets = sockets;
                player.QueueItem(piece);
            }, Undo: () => piece.Sockets = before));
        }
        finally
        {
            player.Bag.Unmark(piece);
        }

        if (granted.Outcome == PlayerEntity.GrantOutcome.NoSpace) player.SendText(Texts.Boxes.NoSpace);
        if (!granted.Done || !granted.Shown) return;
        player.SendItem(piece);
        player.SendText(Texts.Items.StonesTaken);
    }

    /// <summary>A stone handbook takes one broken stone out of a weapon or an armour and the socket is open again (docs/design/items/items-use.md)</summary>
    private static async Task CleanSocketAsync(PlayerEntity player, ItemInstance book, ItemInstance piece, ItemData pieceProto)
    {
        var broken = MetinStones.TakesStones(pieceProto) ? Array.IndexOf(piece.Sockets, (int)MetinStones.BROKEN_STONE) : -1;
        if (broken < 0)
        {
            player.SendText(Texts.Items.NoBrokenStone);
            return;
        }

        var sockets = (int[])piece.Sockets.Clone();
        sockets[broken] = 1; // open, as before the stone that broke
        await player.UseOneOnAsync(book, piece, sockets, piece.Attributes);
        player.SendText(Texts.Items.SocketCleaned);
    }

    private static bool UpToLevel40Target(ItemData proto) =>
        (proto.IsType(EItemType.WEAPON) || (proto.IsType(EItemType.ARMOR) && proto.Subtype == 0)) &&
        !proto.Limits.Any(l => l.Type == (byte)ELimitType.LEVEL && l.Value > 40);

    // in the inventory, not worn (the original refuses an equipped target)
    private static bool InBagPosition(PlayerEntity player, ushort position) => position < player.Inventory.Size;

    private static bool InBag(PlayerEntity player, ItemInstance item) =>
        item.Window == WindowType.INVENTORY && item.Position < player.Inventory.Size;
}

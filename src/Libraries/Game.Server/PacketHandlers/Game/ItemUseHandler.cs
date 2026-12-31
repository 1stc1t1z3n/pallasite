using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.PluginTypes;
using Pallasite.Core.Utils;
using Pallasite.Game.Drops;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Quest;
using Pallasite.Game.Shops;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;

#pragma warning disable CA5394 // the DI's Random: SecureRandom (crypto) in production, a fixed one in tests (S1-81)

namespace Pallasite.Game.PacketHandlers.Game;

internal class ItemUseHandler : IGamePacketHandler<ItemUse>
{
    private const byte USE_SCROLL = 1; // the item_proto use subtypes
    internal const byte USE_AFFECT = 8;
    internal const byte USE_ABILITY_UP = 7;
    internal const byte USE_CURE_POISON = 12;
    private const uint STONE_COMPASS = 27989, FRUIT_OF_LIFE = 39032, SHOP_FRUIT_OF_LIFE = 71107, SPOUSE_ITEM = 70302, RANDOM_FIREWORK = 71013, HORSE_CALL_BOOK = 50061;
    private const uint FIRST_POLYMORPH_BOOK = 50314, LAST_POLYMORPH_BOOK = 50316;
    private const int HORSE_CALL_WAIT_HOURS = 24;
    internal const uint SPIRIT_STONE_BAG = 27999, FIRST_PLAIN_STONE = 28030, LAST_PLAIN_STONE = 28043; // the +0 spirit stones
    private const int SCROLL_TO_TOWN = 1, SCROLL_RETURN = 2; // the first value of a scroll of the city and of the scroll of return, which keeps its mark in its sockets (the others, 3 and 4, wait)

    /// <summary>The subtypes of USE that work on another item (dragged onto it, not used alone): their own packet and handler decide, and nothing is said here</summary>
    private static readonly HashSet<byte> UseOnAnItem = [2, 14, 17, 18, 19, 20, 21, 22, 24, 27, 28, 29];

    private const byte TYPE_GIFTBOX = 23;

    /// <summary>Special items, tools and lottery tickets: a double-click on one that has no use of its own stays silent</summary>
    private static bool StaysSilent(ItemData proto) => proto.Type is 6 or 7 or 8;

    /// <summary>A consumable or a box that reached the end of the rules with nothing to do</summary>
    private static bool NothingYet(ItemData proto) =>
        (proto.IsType(EItemType.USE) && !UseOnAnItem.Contains(proto.Subtype)) || proto.Type == TYPE_GIFTBOX;
    private const uint MovementSpeedPotionAffect = 200, AttackSpeedPotionAffect = 201; // the original's affect numbers
    private const uint SKILL_SCROLL = 71003, SKILL_SCROLL_BOUND = 39009; // the Skill Reset Document
    private const uint GIVE_STAT_RESET_COUNT = 70014; // the item that gives stat resets

    private const uint BLEACH = 70201, LAST_DYE = 70206; // the bleach, then the five dyes: the number gives the colour
    private const uint WHITE_FLAG = 70008;
    private const uint HORSE_MEDAL = 50050;

    private static bool IsBraveryCape(uint vnum) => vnum is 70038 or 39006 or 70057 or 76007; // the cape and its kin

    private readonly IItemManager _itemManager;
    private readonly ILogger<ItemUseHandler> _logger;
    private readonly SkillsOptions _skillsOptions;
    private readonly bool _lycanOn;
    private readonly Marriages.MarriageOptions _marriage;
    private readonly PrivateShopOptions _shops;
    private readonly uint _manualItem;
    private readonly uint _zenBean, _fruitCake;
    private readonly NameChangeOptions _nameChange;
    private readonly SpecialItemsOptions _special;
    private readonly SpecialItemGroups? _boxes;
    private readonly Fishing.FishingService? _fishing;
    private readonly Alchemist.AlchemistService? _alchemist;
    private readonly Brewing.BrewingService? _brewing;

    public ItemUseHandler(IItemManager itemManager, ILogger<ItemUseHandler> logger, IOptions<GameOptions> gameOptions,
        SpecialItemGroups? boxes = null, Fishing.FishingService? fishing = null, Alchemist.AlchemistService? alchemist = null,
        Brewing.BrewingService? brewing = null)
    {
        _alchemist = alchemist;
        _brewing = brewing;
        _boxes = boxes;
        _fishing = fishing;
        _itemManager = itemManager;
        _logger = logger;
        _skillsOptions = gameOptions.Value.Skills;
        _lycanOn = gameOptions.Value.Lycan.Enabled;
        _marriage = gameOptions.Value.Marriage;
        _shops = gameOptions.Value.PrivateShops;
        _manualItem = gameOptions.Value.Horse.ManualItem;
        _zenBean = gameOptions.Value.ZenBeanItem;
        _nameChange = gameOptions.Value.NameChange;
        _fruitCake = gameOptions.Value.Stamina.FruitCakeItem;
        _special = gameOptions.Value.Special;
    }

    /// <summary>The character is marked and the item spent in one write; the new name is given at the character screen</summary>
    private async Task MarkForNewNameAsync(PlayerEntity player, ItemInstance item)
    {
        var data = player.Player;
        if (data.MustChangeName)
        {
            player.SendText(Texts.NameChange.Waiting); // kept
            return;
        }

        if (data.NameChangedAt is { } changed && changed.AddDays(_nameChange.Days) - player.UtcNow.UtcDateTime is { Ticks: > 0 } left)
        {
            player.SendText(Texts.NameChange.TooSoon, (int)Math.Ceiling(left.TotalDays));
            return;
        }

        try
        {
            await player.UseOneAsync(item, effect: () =>
            {
                data.MustChangeName = true;
                player.ExpectNoNameMark();
            }, undo: () => data.MustChangeName = false);
        }
        catch (StorageConflictException e) when (e.NameMark)
        {
            data.MustChangeName = true; // the database has the mark: the staff's, from another process
            player.SendText(Texts.NameChange.Waiting); // kept
            return;
        }

        player.SendText(Texts.NameChange.Marked);
    }

    public async Task ExecuteAsync(GamePacketContext<ItemUse> ctx, CancellationToken token = default)
    {
        var player = ctx.Connection.Player;
        if (player is null)
        {
            ctx.Connection.Close();
            return;
        }

        _logger.LogDebug("Use item {Window},{Position}", ctx.Packet.Window, ctx.Packet.Position);
        if (player is PlayerEntity quizzed && quizzed.RefuseInQuiz()) return;

        var item = player.GetItem(ctx.Packet.Window, ctx.Packet.Position);
        if (item is null)
        {
            _logger.LogDebug("Used item not found!");
            return;
        }

        var itemProto = _itemManager.GetItem(item.ItemId);
        if (itemProto is null)
        {
            _logger.LogDebug("Cannot find item proto {ItemId}", item.ItemId);
            return;
        }

        if (player is PlayerEntity { OwnShop: not null })
        {
            player.SendText(Texts.Items.CloseShopFirst); // a shop is open: no items are used
            return;
        }

        if (player is PlayerEntity holder && holder.KeyRunOf(item) is { } run)
        {
            run.UseKey(holder, item);
            return;
        }

        if (player is PlayerEntity timed && timed.IsHeldElsewhere(item))
        {
            timed.SayWhyHeld(item); // expired (F2-05) or in the sash window (F2-04)
            return;
        }

        // a form keeps the equipment on and a new one off: the weapon is not his in it, and the look is the monster's
        if (player is PlayerEntity { IsPolymorphed: true } formed &&
            (player.IsEquippable(item) || IsWorn(player, ctx.Packet.Window, ctx.Packet.Position)))
        {
            formed.SendText(Texts.Polymorph.NotNow);
            return;
        }

        // in an arena match, from the waiting, the fighters bring their equipment and nothing is drunk or used (docs/design/combat/arenas.md, section 3); wearing is as always
        if (player is PlayerEntity { InRound: true } fighter && !player.IsEquippable(item) &&
            !IsWorn(player, ctx.Packet.Window, ctx.Packet.Position))
        {
            fighter.SendText(Texts.Match.NoUse);
            return;
        }

        // the Fishing Marble, the campfire's item and a bait are used from the bag
        if (_fishing is not null && player is PlayerEntity angler && ctx.Packet.Window == WindowType.INVENTORY && ctx.Packet.Position < player.Inventory.Size &&
            await _fishing.TryUseAsync(angler, item))
        {
            return;
        }

        if (IsWorn(player, ctx.Packet.Window, ctx.Packet.Position))
        {
            if (player is PlayerEntity worn && !worn.CanUnequip(item))
            {
                player.SendText(worn.WhyNotTakeOff(item) ?? Texts.Items.WeaponCostumeFirst);
                return;
            }

            var equippedAt = item.Position;
            player.RemoveItem(item);
            bool placed;
            try
            {
                placed = await player.Inventory.PlaceItemAsync(item);
            }
            catch (Exception e) when ((e is DeadLetterException or WriteBehindStoppedException) && player is PlayerEntity p)
            {
                p.UndoMoves((item, equippedAt, equippedAt)); // refused: back on, as the database has it
                throw;
            }

            if (placed)
            {
                player.SendRemoveItem(ctx.Packet.Window, ctx.Packet.Position);
                player.SendItem(item);
                player.SendCharacterUpdate();
            }
            else
            {
                await player.SetItemAsync(item, ctx.Packet.Window, ctx.Packet.Position);
                player.SendText(Texts.Items.UnequipInventoryFull);
            }
        }
        else if (player.IsEquippable(item))
        {
            if (player is PlayerEntity special && special.WhyNotWearSpecial(item, itemProto) is { } refused)
            {
                special.SendText(refused);
                return;
            }

            var wearSlot = player.Inventory.EquipmentWindow.GetWearPosition(_itemManager, item.ItemId);

            if (wearSlot <= ushort.MaxValue)
            {
                var item2 = player.Inventory.EquipmentWindow.GetItem((ushort)wearSlot);

                if (item2 is not null)
                {
                    if (player is PlayerEntity worn && worn.IsHeld(item2))
                    {
                        worn.SayWhyHeld(item2); // the one that would come out is ended or busy: it stays, as for every way out of a cell
                        return;
                    }

                    if (player is PlayerEntity belted && belted.IsWornBelt(item2) && !belted.BeltKeepsAll(itemProto))
                    {
                        belted.SendText(Texts.Items.EmptyBeltFirst); // the new belt would close a cell that holds something
                        return;
                    }

                    // Both writes in one unit: the database never has the two items in one slot, and a refusal
                    // puts both back where they were
                    var (from, from2) = (item.Position, item2.Position);
                    var entity = player as PlayerEntity;
                    // the swapped items stay held until the unit is decided: inside it SetItemAsync returns at once,
                    // so their own marks would be gone while the commit is awaited
                    entity?.Bag.Mark(item);
                    entity?.Bag.Mark(item2);
                    try
                    {
                        using var unit = entity?.BeginWriteUnit() ?? default;
                        player.RemoveItem(item);
                        player.RemoveItem(item2);

                        // Prefer placing the swapped-out equipment into the source slot.
                        // If it doesn't fit (size/layout), fall back to any free inventory slot.
                        var placedItem2 = false;
                        if (player.IsSpaceAvailable(item2, ctx.Packet.Window, ctx.Packet.Position))
                        {
                            await player.SetItemAsync(item2, ctx.Packet.Window, ctx.Packet.Position);
                            placedItem2 = true;
                        }
                        else if (await player.Inventory.PlaceItemAsync(item2))
                        {
                            placedItem2 = true;
                        }

                        if (placedItem2)
                        {
                            player.SendRemoveItem(ctx.Packet.Window, (ushort)wearSlot);
                            player.SendRemoveItem(ctx.Packet.Window, ctx.Packet.Position);
                            await player.SetItemAsync(item, ctx.Packet.Window, (ushort)wearSlot);
                            player.SendItem(item);
                            player.SendItem(item2);
                        }
                        else
                        {
                            await player.SetItemAsync(item, ctx.Packet.Window, ctx.Packet.Position);
                            await player.SetItemAsync(item2, ctx.Packet.Window, (ushort)wearSlot);
                            player.SendText(Texts.Items.SwapInventoryFull);
                        }

                        try
                        {
                            await unit.CommitAsync();
                        }
                        catch (Exception e) when ((e is DeadLetterException or WriteBehindStoppedException) && entity is not null)
                        {
                            entity.UndoMoves((item, from, item.Position), (item2, from2, item2.Position));
                            throw;
                        }
                    }
                    finally
                    {
                        entity?.Bag.Unmark(item2);
                        entity?.Bag.Unmark(item);
                    }
                }
                else
                {
                    player.RemoveItem(item);
                    await player.SetItemAsync(item, WindowType.INVENTORY, (ushort)wearSlot);
                    player.SendRemoveItem(ctx.Packet.Window, ctx.Packet.Position);
                    player.SendItem(item);
                }
            }
        }
        else if (_nameChange.Item != 0 && itemProto.Id == _nameChange.Item && player is PlayerEntity renaming)
        {
            await MarkForNewNameAsync(renaming, item);
        }
        else if (QuestOfUse(player, item.ItemId) is { } quest)
        {
            // a script's 'on use', in the place of whatever the item does by itself. Not awaited: the dialog waits for answers this packet loop has to read
            GameEventManager.RunWithoutWaiting(quest.UseAsync(item), _logger);
        }
        else if (DoesNothing(itemProto.Id))
        {
            player.SendText(Texts.Items.NoEffectYet); // kept
        }
        else if (itemProto.Id == STONE_COMPASS && player is PlayerEntity seeker)
        {
            await seeker.UseStoneCompassAsync(item);
        }
        else if (itemProto.Id is FRUIT_OF_LIFE or SHOP_FRUIT_OF_LIFE && player is PlayerEntity penitent)
        {
            await penitent.EatFruitOfLifeAsync(item, itemProto.Values.ElementAtOrDefault(0), itemProto.Values.ElementAtOrDefault(1));
        }
        else if (itemProto.Id == SPOUSE_ITEM && player is PlayerEntity spouse)
        {
            spouse.UseWeddingRing(); // never used up
        }
        else if (_skillsOptions.WardAndBoost.IsWindowItem(itemProto.Id) && player is PlayerEntity warded)
        {
            warded.AskWardAndBoost(item);
        }
        // Skills related
        // note: Should maybe create an ItemUseHandler<ItemId> for this ? Similarly to the commands and packet handlers
        else if (_alchemist?.File.Crystal?.Item == itemProto.Id && player is PlayerEntity charged)
        {
            await _alchemist.UseCrystalAsync(charged, item);
        }
        else if (itemProto.Id == _manualItem && player is PlayerEntity manualReader)
        {
            await manualReader.ReadRidingManualAsync(item);
        }
        else if (itemProto.Id is SKILL_SCROLL or SKILL_SCROLL_BOUND && player is PlayerEntity forgetful)
        {
            forgetful.AskSkillReset(item);
        }
        else if (itemProto.IsType(EItemType.SKILLFORGET) && player is PlayerEntity unlearning)
        {
            await unlearning.ReadForgettingBookAsync(item);
        }
        else if (itemProto.Id == HORSE_MEDAL && player is PlayerEntity medalHolder)
        {
            medalHolder.SendText(Texts.Horse.MedalAtStable); // the Stable Boy takes it
        }
        else if (itemProto.Id == _fruitCake && player is PlayerEntity runner)
        {
            await runner.EatFruitCakeAsync(item);
        }
        else if (itemProto.Id == _zenBean && player is PlayerEntity eater)
        {
            await eater.EatZenBeanAsync(item);
        }
        else if (SupportBookOf(itemProto) is var support && TrainingBookOf(itemProto) is var training &&
                 _skillsOptions.WardAndBoost.BookOf(itemProto.Id) is var seventh &&
                 (support is not null || training is not null || seventh is not null || itemProto.IsType(EItemType.SKILLBOOK)))
        {
            ESkill skill;
            var chance = 0;
            if (seventh is { } boost)
            {
                if (player.Skills is not PlayerSkills own || own.Chosen(boost) is var chosen && chosen == ESkill.UNKNOWN)
                {
                    player.SendText(Texts.Skills.CannotLearn);
                    return;
                }

                skill = chosen;
                chance = own.BookChanceOf(skill);
            }
            else if (training is { } taught) skill = taught.Skill;
            else if (support is { } book) skill = book.Skill;
            else
            {
                var skillId = itemProto.Id == _skillsOptions.GenericSkillBookId
                    ? itemProto.Sockets[0]
                    : itemProto.Values[0];

                if (!Enum.TryParse(skillId.ToString(), out skill))
                {
                    _logger.LogWarning("Skill with Id({SkillId}) not defined", skillId);
                    return;
                }
            }

            // Like the original, the book is used up whenever the checks pass, the read may still fail. One of the
            // stack, the read (experience, skill row) and the book affects it uses up in one unit: a crash keeps all
            // or none, and if the database refuses (dead letter) the book stays and nothing is read.
            if (player is not PlayerEntity entity || entity.Skills is not PlayerSkills skills ||
                support is { } read && !skills.CanReadSupportBook(skill, read.Volume) ||
                training is { } asked && !MayTrain(entity, skills, asked) ||
                !skills.CanLearnSkillByBook(skill, out var learned))
            {
                return;
            }

            var currentTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var usedUp = skills.AffectsUsedUpByRead(learned, currentTime);
            uint spent = 0; // the experience the read takes: given back by difference, it may change during the commit
            var before = (learned.Level, learned.MasterType, learned.ReadsRequired, learned.NextReadTime);
            await entity.UseOneAsync(item,
                usedUp.Length == 0 ? null : [.. entity.AffectsToSave().Where(x => !usedUp.Contains(x.Type))],
                () =>
                {
                    var experience = entity.Player.Experience;
                    skills.ReadSkillBook(skill, learned, currentTime, useUpAffects: false,
                        chance: training?.Chance ?? (seventh is null ? BookChance(support?.Skill, itemProto) : chance),
                        guide: support is { Skill: ESkill.MINING }, oneLevel: training is not null);
                    spent = experience - entity.Player.Experience;
                    var delay = skill == ESkill.HORSE_SUMMON
                        ? HORSE_CALL_WAIT_HOURS * 3600
                        : entity.Random.Next(_skillsOptions.SkillBookDelayMin, _skillsOptions.SkillBookDelayMax + 1);
                    skills.SetSkillNextReadTime(skill, (int)currentTime + delay);
                    entity.SaveSkill(learned);
                },
                () =>
                {
                    entity.Player.Experience += spent;
                    (learned.Level, learned.MasterType, learned.ReadsRequired, learned.NextReadTime) = before;
                    if (support is not null || seventh is not null) skills.Send(); // the passive bonus and the client's level go back with it
                });
            foreach (var type in usedUp) entity.RemoveAffects(type); // already saved without them, with the book
        }
        else if (itemProto.IsType(EItemType.USE) && itemProto.Subtype == USE_AFFECT && player is PlayerEntity user &&
                 ((uint)itemProto.Values[0] is PlayerSkills.BookReadBonusAffect or PlayerSkills.NoBookDelayAffect or PlayerEntity.NoDeathLossAffect ||
                  ((uint)itemProto.Values[0] == ItemEffects.MallAffect && ItemEffects.MallIsBuilt((EApplyType)itemProto.Values[1]))))
        {
            // The original's USE_AFFECT: values are the affect type, its apply, value and duration (the
            // book affects: 512 or 513, none, 0, 536870911 s). The book affects and 511 (the one that spares the loss of experience
            // at a death), and the 510 mall stats that the server counts (ItemEffects.MallIsBuilt): the others do nothing here yet, so their items are not used up. Once per type and
            // apply; one of the stack and the affect written first, in one unit: if the database refuses (dead
            // letter) the item stays and nothing is added, and a crash keeps both or neither.
            var type = (uint)itemProto.Values[0];
            if (!ApplyTypes.OfTheTables((uint)itemProto.Values[1], _lycanOn)) return; // the server's own apply: the item is refused, not used up
            var applyOn = (EApplyType)itemProto.Values[1];
            if (user.HasAffect(type, applyOn))
            {
                player.SendText(Texts.Items.EffectAlreadyActive);
                return;
            }

            var (value, duration) = (itemProto.Values[2], itemProto.Values[3]);
            await user.UseForAffectAsync(item,
                [.. user.AffectsToSave(), new AffectData(type, (byte)applyOn, value, 0, Math.Max(0, duration), 0)],
                () => user.AddAffect(type, applyOn, value, 0, duration, 0, evenIfZero: true));
        }
        else if (ItemEffects.ExperienceFood(itemProto.Id) is var gain and > 0 && player is PlayerEntity diner)
        {
            const uint type = ItemEffects.ExperienceFoodAffect;
            const EApplyType applyOn = EApplyType.MALL_EXP_BONUS;
            const int seconds = 30 * 60; // of time in the game: an affect keeps what is left of it over a logout
            if (diner.HasAffect(type, applyOn))
            {
                player.SendText(Texts.Items.EffectAlreadyActive);
                return;
            }

            await diner.UseForAffectAsync(item,
                [.. diner.AffectsToSave(), new AffectData(type, (byte)applyOn, gain, 0, seconds, 0)],
                () => diner.AddAffect(type, applyOn, gain, 0, seconds, 0));
        }
        else if (TimedItems.Of(itemProto.Id) is { } treat && player is PlayerEntity feaster)
        {
            if (!treat.Restarts && feaster.HasAffect(treat.Affect))
            {
                player.SendText(Texts.Items.EffectAlreadyActive);
                return;
            }

            await feaster.UseForAffectAsync(item,
            [
                .. feaster.AffectsToSave().Where(a => a.Type != treat.Affect),
                .. treat.Bonuses.Select(b => new AffectData(treat.Affect, (byte)b.Apply, b.Value, 0, treat.Seconds, 0))
            ], () =>
            {
                foreach (var (apply, value) in treat.Bonuses) feaster.AddAffect(treat.Affect, apply, value, 0, treat.Seconds, 0, evenIfZero: true);
            });
        }
        else if (itemProto.Id == SPIRIT_STONE_BAG && player is PlayerEntity bagHolder)
        {
            await OpenStoneBagAsync(bagHolder, item);
        }
        else if (ItemEffects.GrilledHeal(itemProto.Id) is var life and > 0 && player is PlayerEntity hungry)
        {
            await DrinkAsync(hungry, item, new ItemData { Subtype = Potions.USE_POTION_NODELAY, Values = [life, 0, 0, 0, 0, 0] });
        }
        else if (itemProto.IsType(EItemType.USE) && itemProto.Subtype == USE_CURE_POISON && player is PlayerEntity patient)
        {
            // an antidote ends the poison and nothing else, and is kept when there is none
            if (patient.Dead || !patient.FeelsPoison) return;
            await patient.UseOneAsync(item);
            patient.CurePoison(); // after the write: a refused one cures nothing
        }
        else if (_brewing is { } cellar && cellar.IsDrink(itemProto) && player is PlayerEntity sipper)
        {
            // what the realm brews (docs/design/items/potion-brewing.md): the item table's level, then the instant ones as any instant potion
            if (!Brewing.BrewingService.OldEnough(sipper, itemProto)) return;
            if (itemProto.IsType(EItemType.USE) && itemProto.Subtype is Potions.USE_POTION or Potions.USE_POTION_NODELAY) await DrinkAsync(sipper, item, itemProto);
            else await cellar.DrinkLastingAsync(sipper, item, itemProto);
        }
        else if (AbilityUpOf(itemProto) is var (applyOn, duration, value) && player is PlayerEntity drinker)
        {
            // The original's USE_ABILITY_UP: values are the apply, its duration in s and value; a new
            // potion replaces the one that is on. One of the stack and the affect in one unit, as USE_AFFECT.
            var (type, flag) = applyOn switch
            {
                EApplyType.MOV_SPEED => (MovementSpeedPotionAffect, EAffectFlags.MOVEMENT_SPEED_POTION),
                EApplyType.ATTACK_SPEED => (AttackSpeedPotionAffect, EAffectFlags.ATTACK_SPEED_POTION),
                _ => (ItemEffects.AbilityUpAffectBase + (uint)applyOn, (EAffectFlags)0), // food and drink: strength, dexterity, the grades
            };
            await drinker.UseForAffectAsync(item,
            [
                .. drinker.AffectsToSave().Where(a => a.Type != type || a.ApplyOn != (byte)applyOn),
                new AffectData(type, (byte)applyOn, value, (uint)flag, Math.Max(0, duration), 0)
            ], () => drinker.AddAffect(type, applyOn, value, (uint)flag, duration, 0));
        }
        else if (HorseRules.IsSeal(itemProto.Id) && player is PlayerEntity caller)
        {
            // the seal calls the horse and is not used up (docs/design/characters/horse.md)
            if (caller.CallHorse(out var needed) is { } why) caller.SendText(why, needed);
        }
        else if (HorseRules.IsFood(itemProto.Id) && player is PlayerEntity feeder)
        {
            if (await feeder.FeedHorseAsync(item) is { } why) feeder.SendText(why);
        }
        else if (HorseRules.IsHerb(itemProto.Id) && player is PlayerEntity herbHolder)
        {
            herbHolder.SendText(Texts.Horse.HerbAtStable); // the herb is given to the Stable Boy, not eaten
        }
        else if (itemProto.IsType(EItemType.TREASURE_BOX))
        {
            player.SendText(Texts.Boxes.NeedsKey); // only its key opens it (ItemUseToItemHandler), box group or not
        }
        else if (itemProto.IsType(EItemType.TREASURE_KEY))
        {
            player.SendText(Texts.Items.NoUseAlone); // never a box, even with a group for it
        }
        else if (_boxes?.Get(itemProto.Id) is { } boxGroup && player is PlayerEntity opener)
        {
            // A box with prizes (S2-68): one use of the item, the prizes in the same write unit
            switch (await opener.OpenBoxAsync(item, boxGroup))
            {
                case PlayerEntity.BoxResult.NoSpace:
                    player.SendText(Texts.Boxes.NoSpace);
                    break;
                case PlayerEntity.BoxResult.TooMuchYang:
                    player.SendText(Texts.Boxes.TooMuchYang);
                    break;
                case PlayerEntity.BoxResult.Unavailable:
                    opener.SayWhy(opener.WhyNoBox);
                    break;
            }
        }
        else if (_marriage.WeddingRing != 0 && itemProto.Id == _marriage.WeddingRing && player is PlayerEntity ringed)
        {
            ringed.UseWeddingRing(); // takes the user to his partner; the ring is never used up
        }
        else if (itemProto.Id == GIVE_STAT_RESET_COUNT && player is PlayerEntity resetter)
        {
            // Like the original: one of the stack gives one /stat- (S2-06), in one unit with the player row: a crash
            // keeps both or neither, and a refusal (dead letter) keeps the item and gives nothing
            await resetter.UseOneAsync(item, effect: () => resetter.AddPoint(EPoint.STAT_RESET_COUNT, 1),
                undo: () => resetter.AddPoint(EPoint.STAT_RESET_COUNT, -1));
            resetter.SendPoints();
        }
        else if (itemProto.IsType(EItemType.USE) && itemProto.Subtype == USE_SCROLL && itemProto.Values[0] == SCROLL_TO_TOWN &&
                 player is PlayerEntity scroller)
        {
            await ReadTownScrollAsync(scroller, item);
        }
        else if (itemProto.IsType(EItemType.USE) && itemProto.Subtype == USE_SCROLL && itemProto.Values[0] == SCROLL_RETURN &&
                 player is PlayerEntity returner)
        {
            await returner.ReadReturnScrollAsync(item);
        }
        else if (itemProto.Id != 0 && (itemProto.Id == _shops.RequiredItem || _shops.Keeps(itemProto.Id)) && player is PlayerEntity seller)
        {
            // the bundle: the client opens its shop window, and its request is checked again; the item goes when the shop opens
            if (PrivateShop.WhyNotStart(seller, _shops) is { } refused) refused(seller);
            else
            {
                if (_shops.Keeps(itemProto.Id)) seller.SendShopPrices(); // the silk bundle remembers, the ordinary one does not
                seller.SendChatCommand("OpenPrivateShop");
            }
        }
        else if (itemProto.Id is >= BLEACH and <= LAST_DYE && player is PlayerEntity dyer)
        {
            await dyer.DyeHairAsync(item, (int)(itemProto.Id - BLEACH));
        }
        else if (itemProto.Id == WHITE_FLAG && player is PlayerEntity yielding)
        {
            await yielding.RaiseWhiteFlagAsync(item, itemProto);
        }
        else if (AutoElixirs.GivesLife(itemProto.Id) is not null && player is PlayerEntity sipping)
        {
            await sipping.ToggleElixirAsync(item, itemProto.Values.ElementAtOrDefault(0));
        }
        else if (FireworkOf(itemProto.Id, player) is { } fly && player is PlayerEntity reveller)
        {
            await reveller.SetOffFireworkAsync(item, fly);
        }
        else if (IsBraveryCape(itemProto.Id) && player is PlayerEntity brave)
        {
            await brave.UseBraveryCapeAsync(item);
        }
        else if (itemProto.IsType(EItemType.USE) && itemProto.Subtype is Potions.USE_POTION or Potions.USE_POTION_NODELAY &&
                 player is PlayerEntity potion)
        {
            // last: subtype 0 is also what an item with a rule of its own (above, by its id) can have
            await DrinkAsync(potion, item, itemProto);
        }
        else if (itemProto.IsType(EItemType.POLYMORPH) && player is PlayerEntity morpher)
        {
            await morpher.UsePolymorphBallAsync(item);
        }
        else if (player is PlayerEntity idle && !StaysSilent(itemProto) && !(itemProto.IsType(EItemType.USE) && UseOnAnItem.Contains(itemProto.Subtype)))
        {
            // what no rule above takes: said, and not used up
            if (itemProto.WearFlags != 0 && idle.WhyNotWear(itemProto) is { } lacks) idle.SayWhy(lacks); // a piece he may not wear
            else idle.SendText(NothingYet(itemProto) ? Texts.Items.NoEffectYet : Texts.Items.NoUseAlone);
        }
    }

    /// <summary>One of the +0 spirit stones of the item table, each as likely, for the bag, in one write unit; with no room the bag is kept</summary>
    private async Task OpenStoneBagAsync(PlayerEntity player, ItemInstance bag)
    {
        var stones = new List<ItemData>();
        for (var id = FIRST_PLAIN_STONE; id <= LAST_PLAIN_STONE; id++)
        {
            if (_itemManager.GetItem(id) is { } stone && stone.IsType(EItemType.METIN)) stones.Add(stone);
        }

        if (stones.Count == 0)
        {
            player.SendText(Texts.Items.NoEffectYet);
            return;
        }

        // a free cell before the draw: with room in some stacks only, what is drawn would decide whether the bag opens
        if (!player.Bag.HasFreeSlotFor(bag))
        {
            player.SendText(Texts.Boxes.NoSpace);
            return;
        }

        var made = _itemManager.CreateItem(stones[player.Random.Next(stones.Count)], 1);
        var granted = await player.GrantAsync(new PlayerEntity.Grant([made], Spend: bag));
        if (granted.Outcome == PlayerEntity.GrantOutcome.NoSpace) player.SendText(Texts.Boxes.NoSpace);
    }

    /// <summary>The bonus for a time that eating or drinking this gives: a grilled fish told by its number, or what the item's own values say when it is counted</summary>
    private static (EApplyType Apply, int Seconds, int Value)? AbilityUpOf(ItemData proto)
    {
        if (ItemEffects.GrilledBuff(proto.Id) is { } fish) return fish;
        if (!proto.IsType(EItemType.USE) || proto.Subtype != USE_ABILITY_UP) return null;
        var apply = (EApplyType)proto.Values[0];
        return apply is EApplyType.MOV_SPEED or EApplyType.ATTACK_SPEED || ItemEffects.AbilityUpIsBuilt(apply) ? (apply, proto.Values[1], proto.Values[2]) : null;
    }

    /// <summary>
    /// Whether the rules above give this item a use of its own, which a script's <c>on use</c> would hide. Told by the kind and the numbers of the item alone, so that the
    /// check of the quest files can ask it with no server
    /// ponytail: by hand beside the chain above. A new branch there with an item of its own number wants its line here; without it only a warning is missing
    /// </summary>
    internal static bool HasOwnUse(ItemData proto, GameOptions options)
    {
        var (id, v) = (proto.Id, proto.Values);
        int Value(int i) => v is not null && v.Length > i ? v[i] : 0;
        if (id == 0) return false;
        if (id is SKILL_SCROLL or SKILL_SCROLL_BOUND or GIVE_STAT_RESET_COUNT or WHITE_FLAG or HORSE_MEDAL or >= BLEACH and <= LAST_DYE || IsBraveryCape(id) || HorseRules.IsSeal(id) || HorseRules.IsFood(id) || ItemEffects.ExperienceFood(id) > 0 || ItemEffects.GrilledBuff(id) is not null || ItemEffects.GrilledHeal(id) > 0 || AutoElixirs.GivesLife(id) is not null || TimedItems.Of(id) is not null || id == SPIRIT_STONE_BAG ||
            id is STONE_COMPASS or FRUIT_OF_LIFE or SHOP_FRUIT_OF_LIFE or SPOUSE_ITEM or RANDOM_FIREWORK or HORSE_CALL_BOOK or (>= FIRST_POLYMORPH_BOOK and <= LAST_POLYMORPH_BOOK)) return true;
        if (options.Skills.WardAndBoost.IsWindowItem(id) || options.Skills.WardAndBoost.BookOf(id) is not null) return true;
        if (options.Special.FireworkOf(id) is not null) return true;
        if (id == options.Horse.ManualItem || id == options.ZenBeanItem || id == options.Stamina.FruitCakeItem || id == options.Marriage.WeddingRing || id == options.PrivateShops.RequiredItem || options.PrivateShops.Keeps(id)) return true;
        if (id - options.Skills.LeadershipBookStartId < 3 || id - options.Skills.ComboBookStartId < 3 || id - options.Skills.LanguageBookStartId < 3 || id == options.Skills.MiningGuideId) return true;
        if (proto.IsType(EItemType.SKILLBOOK) || proto.IsType(EItemType.SKILLFORGET) || proto.IsType(EItemType.POLYMORPH) || proto.IsType(EItemType.BLEND) || proto.Type == TYPE_GIFTBOX) return true;
        return proto.IsType(EItemType.USE) && proto.Subtype switch
        {
            USE_SCROLL => Value(0) is SCROLL_TO_TOWN or SCROLL_RETURN,
            USE_CURE_POISON => true,
            USE_ABILITY_UP or USE_AFFECT => Value(0) != 0,
            Potions.USE_POTION or Potions.USE_POTION_NODELAY => Value(0) > 0 || Value(1) > 0 || Value(3) > 0 || Value(4) > 0, // 0 is also the kind of an item with nothing in its fields
            _ => false,
        };
    }

    /// <summary>His script that has an <c>on use</c> for this item, or null. The start refuses two of them for one item</summary>
    private static Quest.Scripts.ScriptQuest? QuestOfUse(Pallasite.API.Game.World.IPlayerEntity player, uint item)
    {
        foreach (var quest in player.Quests.Values) if (quest is Quest.Scripts.ScriptQuest script && script.UseOf(item) is not null) return script;
        return null;
    }

    /// <summary>The chance a support book carries, in percent: a Combo book in its first value, a language book in its second; 0: the usual 35</summary>
    internal static int BookChance(ESkill? skill, ItemData proto) => skill switch
    {
        ESkill.COMBO => proto.Values.Length > 0 ? Math.Clamp(proto.Values[0], 0, 100) : 0,
        ESkill.LANGUAGE_SHINSOO or ESkill.LANGUAGE_CHUNJO or ESkill.LANGUAGE_JINNO => proto.Values.Length > 1 ? Math.Clamp(proto.Values[1], 0, 100) : 0,
        _ => 0,
    };

    /// <summary>The kind of the firework the item is; the rocket of no colour takes one of the six each time</summary>
    private byte? FireworkOf(uint item, Pallasite.API.Game.World.IPlayerEntity player) =>
        _special.FireworkOf(item) ?? (item == RANDOM_FIREWORK && _special.ClassicItems && player is PlayerEntity p ? (byte)(7 + p.Random.Next(6)) : null);

    /// <summary>The manual of the horse's call and the three books of the polymorph: the skill, the levels each is for, its chance and the level it asks</summary>
    private static (ESkill Skill, int From, int To, int Chance, int MinLevel)? TrainingBookOf(ItemData proto) => proto.Id switch
    {
        HORSE_CALL_BOOK => (ESkill.HORSE_SUMMON, 0, 10, proto.Values.ElementAtOrDefault(1), 0),
        >= FIRST_POLYMORPH_BOOK and <= LAST_POLYMORPH_BOOK => (ESkill.POLYMORPH, proto.Values.ElementAtOrDefault(0), proto.Values.ElementAtOrDefault(1),
            proto.Values.ElementAtOrDefault(2), proto.Values.ElementAtOrDefault(3)),
        _ => null,
    };

    private static bool MayTrain(PlayerEntity player, PlayerSkills skills, (ESkill Skill, int From, int To, int Chance, int MinLevel) book)
    {
        var level = (int)skills.GetSkillLevel(book.Skill);
        if (book.Chance <= 0) player.SendText(Texts.Items.NoEffectYet); // a row of the item table with no chance would read at the skill books' own: kept
        else if (player.GetPoint(EPoint.LEVEL) < book.MinLevel) player.SendText(Texts.Items.BookNeedsLevel, book.MinLevel);
        else if (level < book.From || level >= book.To) player.SendText(Texts.Skills.WrongBookGrade);
        else return true;

        return false;
    }

    /// <summary>Items that do nothing in the classic game, or are of a later time: a click keeps them</summary>
    // a cell of the belt's bag is past the bag like the equipment, and what lies there is used, not taken off
    private static bool IsWorn(IPlayerEntity player, WindowType window, ushort position) =>
        window == WindowType.INVENTORY && position >= player.Inventory.Size && !(player is PlayerEntity p && p.Bag.IsBeltCell(position));

    private static bool DoesNothing(uint id) => id is 22040 or 22050 or 27996 or 39015 or 39021 or 71025 or 71031 or 50004 or 50062 or 50067 or 50068 or
        (>= 50805 and <= 50812) or (>= 50902 and <= 50910) or 60004 or 60005 or 70009 or 70207 or 70208 or (>= 70251 and <= 70254) or
        71022 or 71023 or 71024 or 71047 or (>= 71075 and <= 71079) or 71086 or 71087 or 71091 or 71092 or (>= 100000 and <= 100002);

    /// <summary>The books of the Leadership, the Combo and the languages are told by their numbers: the skill and the book's place among the three</summary>
    private (ESkill Skill, uint Volume)? SupportBookOf(ItemData proto)
    {
        // by number alone: the item tables give these books the ordinary "use" kind, not the skill book's
        var item = proto.Id;
        return item - _skillsOptions.LeadershipBookStartId < 3 ? (ESkill.LEADERSHIP, item - _skillsOptions.LeadershipBookStartId) // below the first wraps to a big number
            : item - _skillsOptions.ComboBookStartId < 3 ? (ESkill.COMBO, item - _skillsOptions.ComboBookStartId)
            : item - _skillsOptions.LanguageBookStartId < 3 ? ((ESkill)((int)ESkill.LANGUAGE_SHINSOO + (int)(item - _skillsOptions.LanguageBookStartId)), 0u)
            : item != 0 && item == _skillsOptions.MiningGuideId ? (ESkill.MINING, 0u)
            : null;
    }

    /// <summary>
    /// The scroll of the city: one of the stack and the journey, which asks the same questions as a portal or an NPC (<see cref="PlayerEntity.WhyNotTravel"/>:
    /// a fight, a duel, a war, the wait after the last warp, an open window). Told why not, and not used up.
    /// </summary>
    private static async Task ReadTownScrollAsync(PlayerEntity player, ItemInstance item)
    {
        if (player.TownForScroll() is not { } town)
        {
            player.SendText(Texts.Travel.NoTownHere);
            return;
        }

        if (player.WhyNotTravel(afterFight: true) is { } why)
        {
            if (why.Text is { } text) player.SendText(text, why.Argument);
            return;
        }

        using (player.BeginPaying()) // no portal or NPC takes him while the scroll is written; TryTravel is called after it
        {
            await player.UseOneAsync(item);
        }

        // ponytail: asked again by TryTravel after the write; a fight that began in between loses the scroll (told why), as the gold of a teleporter is refunded and an item cannot be
        player.TryTravel(town.X, town.Y, afterFight: true);
    }

    /// <summary>
    /// The quick potion (values: HP, SP, -, HP %, SP %) heals at once; the normal one (HP, SP) adds to a
    /// pool the tick pays out, 7 % of the maximum a second (<see cref="PlayerEntity"/>). A potion that would heal
    /// nothing is not used up; the potion bonus counts, and a dead player drinks nothing.
    /// </summary>
    private static async Task DrinkAsync(PlayerEntity player, ItemInstance item, ItemData proto)
    {
        if (player.Dead) return;
        var v = proto.Values;
        var bonus = player.GetBonus(EApplyType.POTION_BONUS);
        var (maxHp, maxSp) = ((long)player.GetPoint(EPoint.MAX_HP), (long)player.GetPoint(EPoint.MAX_SP));
        var (hp, sp) = (0L, 0L);
        if (proto.Subtype == Potions.USE_POTION_NODELAY)
        {
            if (player.Health < maxHp) hp = Potions.Instant(v[0], bonus) + Potions.Percent(v[3], maxHp);
            if (player.Mana < maxSp) sp = Potions.Instant(v[1], bonus) + Potions.Percent(v[4], maxSp);
            if (hp <= 0 && sp <= 0) return;

            // what the potion gave, not what was there before: a refusal takes back only that, whatever happened meanwhile
            var (gaveHp, gaveSp) = (0L, 0L);
            await player.UseOneAsync(item,
                effect: () =>
                {
                    if (player.Dead) return; // died while it was written: nothing to heal
                    (gaveHp, gaveSp) = (Math.Max(0, Math.Min(maxHp, player.Health + hp) - player.Health),
                        Math.Max(0, Math.Min(maxSp, player.Mana + sp) - player.Mana));
                    player.Health += gaveHp;
                    player.Mana += gaveSp;
                },
                undo: () =>
                {
                    if (player.Dead) return;
                    player.Health = Math.Max(1, player.Health - gaveHp);
                    player.Mana = Math.Max(0, player.Mana - gaveSp);
                });
            // the glow is for what was given back at once: a potion that heals over time has none
            if (gaveHp > 0) player.SendSpecialEffect(ESpecialEffect.HP_RESTORED);
            if (gaveSp > 0) player.SendSpecialEffect(ESpecialEffect.SP_RESTORED);
        }
        else
        {
            (hp, sp) = (Potions.Pool(v[0], bonus), Potions.Pool(v[1], bonus));
            // refused when it heals nothing, or what is still to heal already fills it
            if ((hp <= 0 && sp <= 0) || (hp > 0 && player.HpRecovery + player.Health >= maxHp) ||
                (sp > 0 && player.SpRecovery + player.Mana >= maxSp))
            {
                return;
            }

            await player.UseOneAsync(item, effect: () => player.AddRecovery(player.Dead ? 0 : hp, player.Dead ? 0 : sp),
                undo: () => player.AddRecovery(-hp, -sp));
        }

        player.SendPoints();
    }
}
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.World.Entities;

// Why an action of his did nothing (docs/design/client/why-not-now.md, "What is said"): his own state and his own items only, never another player's
public partial class PlayerEntity
{
    private Dictionary<string, long>? _saidWhy;

    /// <summary>Tells him why nothing happened, each text at most once a second: a key held down does not fill the chat. No text, nothing</summary>
    internal void SayWhy(Text? why, object? argument = null)
    {
        if (why is null || ReferenceEquals(why, Text.None)) return;
        var now = _time.GetTimestamp();
        _saidWhy ??= [];
        if (_saidWhy.TryGetValue(why.Id, out var before) && _time.GetElapsedTime(before, now) < TimeSpan.FromSeconds(1)) return;
        _saidWhy[why.Id] = now;
        if (argument is null) this.SendText(why);
        else this.SendText(why, argument);
    }

    /// <summary>Why an item that is held (<see cref="IsHeld"/>) is not used: its time ended, or a window or a write has it</summary>
    internal void SayWhyHeld(ItemInstance item)
    {
        if (IsExpired(item)) SayWhy(Texts.Items.SpecialEnded, _itemManager.GetItem(item.ItemId) is { } proto ? NameOf(proto) : Texts.Items.UnknownItem.Format(this.Language));
        else SayWhy(Texts.Items.ItemInUse);
    }

    /// <summary>
    /// Why a worn item does not come off by a move, a drop or a destroy (<see cref="CanUnequip"/> said no): the form he is in, or the weapon costume. Null for an
    /// item that is held, which stays without a word on these ways
    /// </summary>
    internal Text? WhyNotTakeOff(ItemInstance item)
    {
        if (item.Window != WindowType.INVENTORY || !IsWornPosition(item.Position)) return null;
        return IsPolymorphed ? Texts.Polymorph.NotNow : IsHeld(item) ? null
            : IsWornBelt(item) ? Texts.Items.EmptyBeltFirst : Texts.Items.WeaponCostumeFirst;
    }

    /// <summary>Why the item does not go to this place, after <see cref="IsSpaceAvailable"/> said no. Null: the place is not for such an item, which the client shows</summary>
    internal Text? WhyNotThere(ItemInstance item, WindowType window, ushort position)
    {
        (window, position) = ToInternalItemPosition(window, position);
        if (window != WindowType.INVENTORY || (item.Window == window && item.Position == position)) return null; // let go where it was
        if (position < Inventory.Size) return Texts.Items.NoRoomThere;
        if (!Inventory.EquipmentWindow.IsSuitable(_itemManager, item, position) || _itemManager.GetItem(item.ItemId) is not { } proto) return null;
        return IsPolymorphed ? Texts.Polymorph.NotNow
            : WhyNotWear(proto) ?? (Inventory.EquipmentWindow.GetItem(position) is not null ? Texts.Items.PlaceTaken : null);
    }

    /// <summary>What he lacks to wear the item: the class, the sex, the level, a stat, or the weapon costume is on. Null: none of these</summary>
    internal Text? WhyNotWear(ItemData proto)
    {
        var antiFlags = (EAntiFlags)proto.AntiFlags;
        if (!ClassRules.Of(Player.PlayerClass.GetClass()).CanUse(proto.AntiFlags, proto.Type, proto.Subtype, _lycanOn)) return Texts.Items.OtherClass;
        if ((antiFlags & AntiFlagGender) == AntiFlagGender) return Texts.Items.OtherSex;

        // the proto's limits, as the original checks before wearing: level and the four stats
        foreach (var limit in proto.Limits)
        {
            var have = (ELimitType)limit.Type switch
            {
                ELimitType.LEVEL => Player.Level,
                ELimitType.STR => BodyStat(Player.St, GetBonus(EApplyType.STR), 0, withHorse: false), // what he wears and eats counts, the horse's stats do not wear a piece
                ELimitType.DEX => BodyStat(Player.Dx, GetBonus(EApplyType.DEX), 0, withHorse: false),
                ELimitType.INT => BodyStat(Player.Iq, GetBonus(EApplyType.INT), 0, withHorse: false),
                ELimitType.CON => BodyStat(Player.Ht, GetBonus(EApplyType.CON), 0, withHorse: false),
                _ => long.MaxValue,
            };
            if (have < limit.Value) return (ELimitType)limit.Type == ELimitType.LEVEL ? Texts.Items.LevelTooLow : Texts.Items.StatsTooLow;
        }

        // while the weapon costume is worn no other weapon, rod or pick goes on (arrows do), so the look is never of another weapon
        return Inventory.EquipmentWindow.CostumeWeapon is not null && LooksLikeTheWeapon(proto) ? Texts.Items.WeaponCostumeFirst : null;
    }
}

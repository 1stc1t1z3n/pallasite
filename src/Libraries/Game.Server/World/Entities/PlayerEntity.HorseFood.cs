using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.World.Entities;

// Hunger, food and the herb (docs/design/characters/horse.md, piece 7): the horse only dies of hunger. A food gives back one point of health and starts the
// hours again; a dead horse is revived by the herb of its kind, given to the Stable Boy
public partial class PlayerEntity
{
    /// <summary>
    /// Feeds the horse with <paramref name="food"/> (a food of the bag, or the first one that suits when null: the key). The food is used up in one
    /// unit with the point it gives. Why not, or null if it ate
    /// </summary>
    internal async Task<Text?> FeedHorseAsync(ItemInstance? food)
    {
        _simulation?.AssertTick();
        if (_ridingHired) return Texts.Horse.HiredHorse; // not his own: it neither eats nor goes hungry
        if (Player.HorseLevel == 0) return Texts.Horse.None;
        if (Dead || Map is null) return Texts.Horse.CannotMount;
        var suits = HorseRules.FoodOf(Player.HorseLevel);
        if (food is not null && food.ItemId != suits) return Texts.Horse.WrongFood;
        var now = UtcNow.UtcDateTime;
        var health = HorseRules.Health(Player, now, _horse);
        if (health == 0) return Texts.Horse.Dead;
        if (health >= HorseRules.MaxHealth(Player.HorseLevel)) return Texts.Horse.NotHungry;
        food ??= Inventory.Items.OfNumber(suits).FirstOrDefault(i => i.Window == WindowType.INVENTORY);
        if (food is null) return Texts.Horse.NoFood;

        var (kept, outMs, outSince) = (Player.HorseHealth, Player.HorseOutMs, Player.HorseOutSince);
        await UseOneAsync(food, effect: () => HorseRules.Feed(Player, now, _horse),
            undo: () => (Player.HorseHealth, Player.HorseOutMs, Player.HorseOutSince) = (kept, outMs, outSince));
        // the end of the ride or of the called horse's life moves with the new hours
        if (CalledHorse is not null) _horseDiesAt = HitClock + TimeSpan.FromMilliseconds(HorseRules.LifeMs(Player, now, _horse));
        if (MountVnum != 0 && !_ridingHired)
        {
            var (_, stamina) = HorseBars;
            var staminaMs = (double)stamina / HorseRules.Full * HorseRules.RideSeconds(Player.HorseLevel, _horse) * 1000;
            _throwAt = HitClock + TimeSpan.FromMilliseconds(Math.Min(staminaMs, HorseRules.LifeMs(Player, now, _horse)));
        }

        if (MountVnum != 0) RefreshHorseBars();
        CalledHorse?.SendSpecialEffect(ESpecialEffect.HP_RESTORED);
        this.SendText(Texts.Horse.Fed);
        return null;
    }

    /// <summary>The Stable Boy revives a dead horse for the herb of its kind: both bars full, at home, once. Why not, or null</summary>
    internal async Task<Text?> ReviveHorseAsync()
    {
        _simulation?.AssertTick();
        if (Player.HorseLevel == 0) return Texts.Horse.None;
        var now = UtcNow.UtcDateTime;
        if (HorseRules.Health(Player, now, _horse) > 0) return Texts.Horse.NotDead;
        var herbId = HorseRules.HerbOf(Player.HorseLevel);
        if (Inventory.Items.OfNumber(herbId).FirstOrDefault(i => i.Window == WindowType.INVENTORY) is not { } herb) return Texts.Horse.NoHerb;

        var before = (Player.HorseHealth, Player.HorseStamina, Player.HorseOutSince, Player.HorseStaminaAt, Player.HorseOutMs);
        await UseOneAsync(herb, effect: () => HorseRules.Revive(Player),
            undo: () => (Player.HorseHealth, Player.HorseStamina, Player.HorseOutSince, Player.HorseStaminaAt, Player.HorseOutMs) = before);
        this.SendText(Texts.Horse.Revived);
        return null;
    }
}

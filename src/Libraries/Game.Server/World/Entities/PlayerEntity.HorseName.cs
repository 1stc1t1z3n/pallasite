using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.Game.Persistence;
using Pallasite.API.Extensions;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.World.Entities;

/// <summary>The horse's name (docs/design/characters/horse.md): bought with an item, lasts real days, belongs to the player and not to the horse</summary>
public partial class PlayerEntity
{
    private bool _horseNameWarned;

    /// <summary>The name over the horse while it holds; null when it has none or it has ended</summary>
    internal string? ShownHorseName => HorseIsNamed ? Player.HorseName : null;

    /// <summary>The Horse Sugar in the bag, or null</summary>
    internal ItemInstance? NameItemInBag => Inventory.Items.OfNumber(_horse.NameItem).OrderBy(IsHeld).FirstOrDefault(); // a free stack before a held one

    /// <summary>Why a name is refused, or null if it can be used: 2 to 12 plain letters or digits, as the other names</summary>
    internal static Text? WhyNotAName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length < 2) return Texts.Horse.NameTooShort;
        if (name.Length > 12) return Texts.Horse.NameTooLong;
        return Names.IsValid(name, 2, 12) ? null : Texts.Horse.NameBad;
    }

    /// <summary>
    /// A new name: the sugar leaves and the name and its end are written in one unit, so a stop cannot leave one without the other. A name costs another
    /// sugar at any time and starts all its days again. The horse beside him is sent away and called back at once with it. Why not: null if done
    /// </summary>
    internal async Task<Text?> NameHorseAsync(string? name)
    {
        _simulation?.AssertTick();
        if (Player.HorseLevel == 0) return Texts.Horse.None;
        if (WhyNotAName(name) is { } bad) return bad;
        if (NameItemInBag is not { } sugar) return Texts.Horse.NameNoItem;
        var until = UtcNow.UtcDateTime.AddDays(_horse.NameDays);
        var (oldName, oldUntil) = (Player.HorseName, Player.HorseNameUntil);
        Granted granted;
        try
        {
            granted = await GrantAsync(new Grant([], Spend: sugar, InUnit: () =>
            {
                Player.HorseName = name;
                Player.HorseNameUntil = until;
                SavePlayerSnapshot(); // queued, in the same unit
            }, Undo: () => (Player.HorseName, Player.HorseNameUntil) = (oldName, oldUntil)));
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
        {
            return Texts.Horse.NameNotSaved; // refused: the sugar and the old name are back (the grant put them)
        }

        if (!granted.Done) return Texts.Horse.NameNoItem;
        if (LeftTheGame) return null; // he left while the database was asked: the unit is written, nobody to tell
        _horseNameWarned = false;
        CalculateDefence();
        this.SendPoints();
        if (CalledHorse is not null && MountVnum == 0)
        {
            DismissHorse();
            SpawnCalledHorse();
        }

        this.SendText(Texts.Horse.NameDone);
        return null;
    }

    /// <summary>Once in a while: the name ends (it goes, and the horse beside him is sent away and called back with the player's name), one day before it is told</summary>
    private void LookAtHorseName()
    {
        if (Player.HorseNameUntil is not { } until) return;
        var left = until - UtcNow.UtcDateTime;
        if (left <= TimeSpan.Zero)
        {
            Player.HorseName = null;
            Player.HorseNameUntil = null;
            SavePlayerSnapshot();
            CalculateDefence();
            this.SendPoints();
            if (CalledHorse is not null && MountVnum == 0)
            {
                DismissHorse();
                SpawnCalledHorse();
            }

            this.SendText(Texts.Horse.NameEnded);
        }
        else if (left < TimeSpan.FromDays(1) && !_horseNameWarned)
        {
            _horseNameWarned = true;
            this.SendText(Texts.Horse.NameEnding);
        }
    }
}

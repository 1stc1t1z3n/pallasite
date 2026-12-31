using System.Text.Json;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World;

#pragma warning disable CA1002 // plain lists: the file is read once, then only read
namespace Pallasite.Game.Alchemist;

/// <summary>The chances of the pieces from one level on: the share (in percent) of each amount of the file; what is missing to 100 is nothing</summary>
internal sealed class AlchemistBand
{
    public uint FromLevel { get; init; }
    public List<int> Percent { get; init; } = [];
}

/// <summary>One of the strengths a crystal can have: its percent and how often it comes, of 100</summary>
internal sealed class CrystalStrength
{
    public int Percent { get; init; }
    public int Share { get; init; }
}

/// <summary>The energy crystal; without this part he makes none. What is not written is as in the original</summary>
internal sealed class CrystalFile
{
    /// <summary>The crystal: an item of the type BLEND that stacks</summary>
    public uint Item { get; init; }

    public int Fragments { get; init; } = 30;
    public int Yang { get; init; } = 1000;

    /// <summary>The chance in percent after a character's first try, which always works</summary>
    public int Chance { get; init; } = 30;

    /// <summary>The time it runs, in the game only</summary>
    public int Seconds { get; init; } = 7200;

    public List<CrystalStrength> Strengths { get; init; } =
    [
        new() { Percent = 1, Share = 5 }, new() { Percent = 3, Share = 10 }, new() { Percent = 5, Share = 45 },
        new() { Percent = 7, Share = 25 }, new() { Percent = 10, Share = 15 },
    ];

    public string? Fault()
    {
        if (Item == 0) return "crystal.item: an item number";
        if (Fragments is < 1 or > 2000) return "crystal.fragments: 1 to 2000";
        if (Yang is < 0 or > 1_000_000_000) return "crystal.yang: 0 to 1000000000";
        if (Chance is < 0 or > 100) return "crystal.chance: 0 to 100";
        if (Seconds is < 1 or > 604_800) return "crystal.seconds: 1 to 604800";
        if (Strengths is null || Strengths.Count == 0 || Strengths.Exists(s => s is null)) return "crystal.strengths: at least one";
        if (Strengths.Exists(s => s.Percent is < 1 or > 100) || Strengths.DistinctBy(s => s.Percent).Count() != Strengths.Count) return "crystal.strengths: each percent from 1 to 100, none twice";
        if (Strengths.Exists(s => s.Share is < 0 or > 100) || Strengths.Sum(s => s.Share) != 100) return "crystal.strengths: no share is negative and their sum is 100";
        return null;
    }
}

/// <summary><c>alchemist.json</c> of the data folder (docs/design/items/alchemist.md). Read once at the start and checked there: a mistake stops the start with its reason</summary>
internal sealed class AlchemistFile
{
    /// <summary>The persons who take old pieces</summary>
    public List<uint> Npcs { get; init; } = [];

    /// <summary>The item he gives</summary>
    public uint Fragment { get; init; }

    /// <summary>The level a player needs</summary>
    public int PlayerLevel { get; init; }

    public List<int> Amounts { get; init; } = [];

    public CrystalFile? Crystal { get; init; }

    /// <summary>By rising level; the first one is the least level of a piece he takes</summary>
    public List<AlchemistBand> Bands { get; init; } = [];

    /// <summary>The fragment, which he gives and the crystal takes, and the crystal. None without a file</summary>
    internal IEnumerable<uint> NamedItems => new[] { Fragment, Crystal?.Item ?? 0 }.Where(i => i != 0);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>The file as it stands, checked for everything that needs only the file; false and the mistake otherwise</summary>
    public static bool TryParse(string text, out AlchemistFile file, out string error)
    {
        file = new AlchemistFile();
        try
        {
            file = JsonSerializer.Deserialize<AlchemistFile>(text, Options) ?? new AlchemistFile();
        }
        catch (JsonException e)
        {
            error = e.Message;
            return false;
        }

        error = file.Fault() ?? "";
        return error.Length == 0;
    }

    private string? Fault()
    {
        if (Npcs is null || Amounts is null || Bands is null || Bands.Exists(b => b?.Percent is null)) return "a list is null";
        if (Npcs.Count == 0 || Npcs.Contains(0) || Npcs.Distinct().Count() != Npcs.Count) return "npcs: at least one, none 0, none twice";
        if (Fragment == 0) return "fragment: an item number";
        if (PlayerLevel is < 1 or > 250) return "playerLevel: 1 to 250";
        if (Amounts.Count == 0 || Amounts.Exists(a => a < 1 || a > Inventory.MaxStack)) return $"amounts: at least one, each from 1 to one stack ({Inventory.MaxStack})";
        if (Bands.Count == 0) return "bands: at least one";
        for (var i = 0; i < Bands.Count; i++)
        {
            var band = Bands[i];
            var at = $"the band from level {band.FromLevel}";
            if (band.FromLevel < 1 || (i > 0 && band.FromLevel <= Bands[i - 1].FromLevel)) return $"{at}: the levels start at 1 or more and rise";
            if (band.Percent.Count != Amounts.Count) return $"{at}: {band.Percent.Count} percentages for {Amounts.Count} amounts";
            if (band.Percent.Exists(p => p is < 0 or > 100) || band.Percent.Sum() > 100) return $"{at}: no percentage is negative and their sum is at most 100";
        }

        return Crystal?.Fault();
    }
}

/// <summary>What the Alchemist decides, without a world: the kinds he takes, the level of a piece, the band and the roll</summary>
internal static class AlchemistRules
{
    private const byte LastArmourKind = 6; // body, head, shield, wrist, foots, neck, ear

    /// <summary>A weapon that is not an arrow, or an armour, helmet, shield, shoes, bracelet, necklace or earring</summary>
    public static bool IsKind(ItemData proto) =>
        proto.IsType(EItemType.WEAPON) ? proto.Subtype != (byte)EWeaponType.ARROW : proto.IsType(EItemType.ARMOR) && proto.Subtype <= LastArmourKind;

    /// <summary>The level the item table asks for the piece, 0 when it asks none</summary>
    public static uint LevelOf(ItemData proto) => proto.Limits.FirstOrDefault(l => l.Type == (byte)ELimitType.LEVEL)?.Value ?? 0;

    /// <summary>The band of a piece of this level; null: he does not take it</summary>
    public static AlchemistBand? BandOf(AlchemistFile file, uint level) => file.Bands.FindLast(b => b.FromLevel <= level);

    /// <summary>Whether he takes such a piece apart, by its kind and its level</summary>
    public static bool Takes(AlchemistFile file, ItemData proto) => IsKind(proto) && BandOf(file, LevelOf(proto)) is not null;

    /// <summary>The fragments of a draw from 0 to 99: the shares of the band in the order of the amounts, and nothing above their sum</summary>
    public static int Amount(AlchemistFile file, AlchemistBand band, int roll)
    {
        for (var i = 0; i < band.Percent.Count; i++)
        {
            if (roll < band.Percent[i]) return file.Amounts[i];
            roll -= band.Percent[i];
        }

        return 0;
    }

    /// <summary>The fields of a crystal: the kind of bonus, the strength in percent and the time in seconds</summary>
    public static int[] CrystalFields(int percent, int seconds) => [(int)EApplyType.ENERGY, percent, seconds];

    /// <summary>The strength of a draw from 0 to 99, in the order of the file (their shares add up to 100)</summary>
    public static int Strength(CrystalFile crystal, int roll)
    {
        foreach (var strength in crystal.Strengths)
        {
            if (roll < strength.Share) return strength.Percent;
            roll -= strength.Share;
        }

        return crystal.Strengths[^1].Percent;
    }

    /// <summary>The worn places a crystal counts: no costume, no special place, no arrows</summary>
    public static bool Feeds(EquipmentSlot slot) => slot is EquipmentSlot.BODY or EquipmentSlot.HEAD or EquipmentSlot.SHOES or EquipmentSlot.BRACELET
        or EquipmentSlot.WEAPON or EquipmentSlot.NECKLACE or EquipmentSlot.EARRING or EquipmentSlot.SHIELD;

    /// <summary>The bonuses 1 to 5 of a piece (not the 6th and 7th, its own applies or its stones) added to the sum of their kind</summary>
    public static void AddNormalBonuses(ItemInstance piece, Span<int> sums)
    {
        foreach (var bonus in piece.Attributes.AsSpan(0, Math.Min(ItemBonuses.NORMAL, piece.Attributes.Length)))
        {
            sums[bonus.Type] += bonus.Value;
        }
    }

    /// <summary>What the crystal adds to a sum: the fraction is cut towards zero, of a negative sum too</summary>
    public static int Share(int sum, int percent) => (int)((long)sum * percent / 100);

    /// <summary>
    /// What a keeper sells that the Alchemist would take, with the yang one fragment would cost that way (the price over the average of the band): a warning at the
    /// start, not a stop, since the realm may want it
    /// </summary>
    public static IEnumerable<(uint Npc, uint Item, long YangPerFragment)> CheapFragments(AlchemistFile file, IEnumerable<ShopMonsterInfo> shops, Func<uint, ItemData?> items)
    {
        foreach (var shop in shops)
        {
            foreach (var id in shop.Items.Select(i => i.Item).Distinct())
            {
                if (items(id) is not { } proto || !IsKind(proto) || (proto.AntiFlags & WayOut.Trade) != 0 || BandOf(file, LevelOf(proto)) is not { } band) continue;
                var hundredths = file.Amounts.Zip(band.Percent, (amount, percent) => (long)amount * percent).Sum();
                if (hundredths > 0) yield return (shop.Monster, id, Shop.StackPrice(proto, 1) * 100 / hundredths);
            }
        }
    }
}

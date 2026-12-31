using System.Text.Json;

#pragma warning disable CA1002 // plain lists: the file is read once, then only read
namespace Pallasite.Game.Mining;

/// <summary>A kind of vein of a place: the race of the vein (an NPC of the monster table), the raw ore it gives and how often it appears there</summary>
internal sealed class VeinKind
{
    public uint Vein { get; init; }
    public uint Ore { get; init; }

    /// <summary>10 to 35 on the public page</summary>
    public int Weight { get; init; }
}

/// <summary>A place where veins grow: a map, a point (meters from the corner of the map), a radius, the clock and the life of a vein, in seconds</summary>
internal sealed class VeinPlace
{
    public string Id { get; init; } = "";
    public string Map { get; init; } = "";
    public int X { get; init; }
    public int Y { get; init; }

    /// <summary>100 m on most maps, 50 m on two (public page)</summary>
    public int Range { get; init; } = 100;

    /// <summary>The time between two veins is drawn between these (59 to 62 minutes on the public page)</summary>
    public int EveryMinSeconds { get; init; } = 59 * 60;
    public int EveryMaxSeconds { get; init; } = 62 * 60;

    /// <summary>How long a vein lives (7 to 15 minutes)</summary>
    public int LivesMinSeconds { get; init; } = 7 * 60;
    public int LivesMaxSeconds { get; init; } = 15 * 60;

    public List<VeinKind> Kinds { get; init; } = [];

    /// <summary>The vein that is alive here now (the tick only)</summary>
    internal World.Entities.MonsterEntity? Alive { get; set; }
}

/// <summary>A raw ore, what it is refined into, the price in yang of one smelting and the NPC that smelts it best (60 %; any other smelter 30 %)</summary>
internal sealed class OreKind
{
    public uint Ore { get; init; }
    public uint Refined { get; init; }
    public uint Price { get; init; }
    public uint Smelter { get; init; }

    /// <summary>False for the diamonds: a smelting needs no spirit stone</summary>
    public bool NeedsStone { get; init; } = true;
}

/// <summary>
/// <c>mining.json</c> of the data folder (docs/design/items/mining.md). Read once at the start and checked there: a mistake stops the start with the line that has it.
/// The numbers of the pickaxes are not here: they are the same for every server (<see cref="MiningRules"/>).
/// </summary>
internal sealed class MiningFile
{
    /// <summary>The pickaxes, +0 to +9: the item numbers, none or ten</summary>
    public List<uint> Pickaxes { get; init; } = [];

    /// <summary>The NPC that upgrades pickaxes; 0 for none</summary>
    public uint PickaxeNpc { get; init; }

    /// <summary>The skill whose level adds to the chance (0: none)</summary>
    public int Skill { get; init; }

    /// <summary>The spirit stones a smelting takes, the first the player has (none: a smelting needs no stone)</summary>
    public List<uint> SpiritStones { get; init; } = [];

    public List<OreKind> Ores { get; init; } = [];

    /// <summary>The chance, in percent, of a smelting at the smelter of the ore, and at any other</summary>
    public int OwnChance { get; init; } = 60;

    public int OtherChance { get; init; } = 30;
    public List<VeinPlace> Places { get; init; } = [];

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>The file as it stands, checked for everything that needs only the file; false and the line with the mistake otherwise</summary>
    public static bool TryParse(string text, out MiningFile file, out string error)
    {
        file = new MiningFile();
        try
        {
            file = JsonSerializer.Deserialize<MiningFile>(text, Options) ?? new MiningFile();
        }
        catch (JsonException e)
        {
            error = e.Message;
            return false;
        }

        return file.Check(out error);
    }

    /// <summary>The grade of a pickaxe, 0 to 9 for +0 to +9, -1 for any other item</summary>
    /// <summary>Every item number the file names</summary>
    internal IEnumerable<uint> Items() => Pickaxes.Concat(SpiritStones).Concat(Ores.SelectMany(o => new[] { o.Ore, o.Refined }));

    internal int GradeOf(uint item) => Pickaxes.IndexOf(item);

    internal int SmeltChance(bool smelterOfThisOre) => smelterOfThisOre ? OwnChance : OtherChance;

    internal OreKind? OreOf(uint item) => Ores.FirstOrDefault(o => o.Ore == item);

    private bool Check(out string error)
    {
        error = "";
        if ((Pickaxes.Count != 0 && Pickaxes.Count != 10) || Pickaxes.Contains(0) || Pickaxes.Distinct().Count() != Pickaxes.Count)
            return Fail(out error, "pickaxes: none, or ten different item numbers (+0 to +9), none 0");
        if (Skill is < 0 or > 255) return Fail(out error, "skill: 0 to 255");
        if (OwnChance is < 0 or > 100 || OtherChance is < 0 or > 100) return Fail(out error, "ownChance and otherChance: 0 to 100");
        var others = Ores.SelectMany(o => new[] { o.Ore, o.Refined }).Concat(SpiritStones).ToList();
        if (Pickaxes.Exists(others.Contains) || Ores.Exists(o => SpiritStones.Contains(o.Ore) || SpiritStones.Contains(o.Refined)))
            return Fail(out error, "an item number is two things at once: a pickaxe and an ore or a spirit stone, or an ore and a spirit stone");
        if (SpiritStones.Contains(0) || SpiritStones.Distinct().Count() != SpiritStones.Count) return Fail(out error, "spiritStones: item numbers, none 0, none twice");
        foreach (var ore in Ores)
        {
            if (ore.Ore == 0 || ore.Refined == 0 || ore.Ore == ore.Refined || ore.Price > 100_000_000 || ore.Smelter == 0)
                return Fail(out error, $"ore {ore.Ore}: an ore, a different refined ore, a smelter and a price up to 100000000");
        }

        if (Ores.Select(o => o.Ore).Distinct().Count() != Ores.Count) return Fail(out error, "ores: an ore is listed twice");
        foreach (var place in Places)
        {
            if (place.Id.Length == 0 || place.Map.Length == 0 || place.X < 0 || place.Y < 0 || place.Range is < 1 or > 1000)
                return Fail(out error, $"place {place.Id}: an id, a map, a point in meters and a range from 1 to 1000");
            if (place.EveryMinSeconds < 1 || place.EveryMaxSeconds < place.EveryMinSeconds || place.LivesMinSeconds < 1 || place.LivesMaxSeconds < place.LivesMinSeconds)
                return Fail(out error, $"place {place.Id}: the clock and the life need 1 <= min <= max seconds");
            if (place.Kinds.Count == 0 || place.Kinds.Any(k => k.Vein == 0 || k.Weight is < 1 or > 1000 || OreOf(k.Ore) is null))
                return Fail(out error, $"place {place.Id}: at least one kind, each with a vein, a weight from 1 to 1000 and an ore of the list of ores");
        }

        return Places.Select(p => p.Id).Distinct().Count() == Places.Count || Fail(out error, "places: an id is used twice");
    }

    private static bool Fail(out string error, string text)
    {
        error = text;
        return false;
    }
}

using System.Text.Json;
using System.Text.RegularExpressions;
using Pallasite.API;
using Pallasite.API.Game.Types;

namespace Pallasite.Game.Teleporters;

/// <summary>
/// A teleporter, as <c>teleporters/&lt;id&gt;.json</c> says it (docs/design/world/teleporters.md): the NPC who takes a player to another map, with the
/// destinations he offers. Coordinates are those of <c>/goto</c>: units of 100 from the corner of the map. The numbers (levels, prices) are the
/// realm's own and live only in the data folder.
/// </summary>
internal sealed record TeleporterFile(string Id, uint Npc, string? Empire, List<TeleporterDestination> Destinations)
{
    public const int MaxDestinations = 16; // the dialogue shows them as one menu

    public const uint MaxPrice = 100_000_000;

    private static readonly Regex IdPattern = new("^[a-z0-9_.]{1,28}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>The kingdom this NPC serves alone; <see cref="EEmpire.NEUTRAL"/> for everybody</summary>
    public EEmpire OnlyFor => ParseEmpire(Empire);

    /// <summary>Reads and checks one file. Anything that is wrong stops the start (<see cref="FatalLoadException"/>), with the file, the line and the reason</summary>
    public static TeleporterFile Parse(string fileName, string json)
    {
        TeleporterFile? file;
        try
        {
            file = JsonSerializer.Deserialize<TeleporterFile>(json, Options);
        }
        catch (JsonException e)
        {
            var line = e.LineNumber is { } n ? $" line {n + 1}" : "";
            throw new FatalLoadException($"teleporters/{fileName}{line}: {e.Message}");
        }

        if (file is null) throw new FatalLoadException($"teleporters/{fileName}: the file is empty");
        return file.Check(fileName);
    }

    internal static EEmpire ParseEmpire(string? name) => name?.ToLowerInvariant() switch
    {
        "shinsoo" => EEmpire.SHINSOO,
        "chunjo" => EEmpire.CHUNJO,
        "jinno" => EEmpire.JINNO,
        _ => EEmpire.NEUTRAL,
    };

    private static bool KnownEmpire(string? name) => name is null || ParseEmpire(name) != EEmpire.NEUTRAL;

    private TeleporterFile Check(string fileName)
    {
        void Fail(string why) => throw new FatalLoadException($"teleporters/{fileName}: {why}");
        if (Id is null || !IdPattern.IsMatch(Id)) Fail("id is lower case letters, digits, _ or ., up to 28 characters");
        if (Npc == 0) Fail("npc is the vnum of the NPC");
        if (!KnownEmpire(Empire)) Fail("empire is shinsoo, chunjo or jinno, or left out");
        if (Destinations is null || Destinations.Count == 0) Fail("destinations is missing or empty");
        if (Destinations!.Count > MaxDestinations) Fail($"destinations is at most {MaxDestinations}");
        foreach (var destination in Destinations) destination.Check(Fail);
        var repeated = Destinations.GroupBy(d => d.Id).FirstOrDefault(g => g.Count() > 1);
        if (repeated is not null) Fail($"the destination {repeated.Key} is twice in the file");
        return this;
    }
}

/// <summary>
/// One place the NPC takes a player to. <see cref="From"/>: the maps where the NPC offers it (none: wherever he stands), <see cref="NotFrom"/> the maps where he does not. <see cref="ByKingdom"/>:
/// another arrival for the players of a kingdom. <see cref="PriceByLevel"/> is bands: the price of the last one that starts at or below the level
/// of the traveller; a price of 0 is a free way.
/// </summary>
internal sealed record TeleporterDestination(string Id, TeleporterName Name, string Map, int X, int Y, int? MinLevel, int? MaxLevel,
    string? Empire, uint Price, List<TeleporterPriceBand>? PriceByLevel, List<string>? From, Dictionary<string, TeleporterPoint>? ByKingdom, List<string>? NotFrom = null)
{
    public EEmpire OnlyFor => TeleporterFile.ParseEmpire(Empire);

    /// <summary>Left out at the start: an arrival is on a map that only exists to be copied (a dungeon's base map), as a portal to one stays closed</summary>
    internal bool Closed { get; set; }

    /// <summary>Offered on this map: in <see cref="From"/> when there is one, and not in <see cref="NotFrom"/></summary>
    public bool OfferedOn(string map) =>
        (From is null || From.Contains(map)) && (NotFrom is null || !NotFrom.Contains(map));

    public int Lowest => MinLevel ?? 0;

    /// <summary>Where this kingdom arrives</summary>
    public TeleporterPoint PointFor(EEmpire empire)
    {
        if (ByKingdom is not null)
        {
            foreach (var (name, point) in ByKingdom)
                if (TeleporterFile.ParseEmpire(name) == empire) return point;
        }

        return new TeleporterPoint(Map, X, Y);
    }

    /// <summary>Every arrival of this destination</summary>
    public IEnumerable<TeleporterPoint> Points => ByKingdom is null ? [new TeleporterPoint(Map, X, Y)] : [new TeleporterPoint(Map, X, Y), .. ByKingdom.Values];

    /// <summary>What a player of this level pays; the caller checked the level is allowed</summary>
    public uint PriceFor(int level)
    {
        if (PriceByLevel is not { Count: > 0 } bands) return Price;
        var price = bands[0].Price;
        foreach (var band in bands)
        {
            if (band.FromLevel > level) break;
            price = band.Price;
        }

        return price;
    }

    public string NameIn(Language language) => language == Language.En ? Name.En : Name.Pt;

    internal void Check(Action<string> fail)
    {
        var at = $"the destination {Id}";
        if (Id is null || !Regex.IsMatch(Id, "^[a-z0-9_.]{1,28}$", RegexOptions.CultureInvariant)) fail("a destination id is lower case letters, digits, _ or ., up to 28 characters");
        if (Name is null || string.IsNullOrWhiteSpace(Name.Pt) || string.IsNullOrWhiteSpace(Name.En)) fail($"{at}: name needs pt and en");
        if (Name!.Pt.Contains(';') || Name.Pt.Contains('|') || Name.En.Contains(';') || Name.En.Contains('|') || Name.Pt.Length > 40 || Name.En.Length > 40)
            fail($"{at}: a name is up to 40 characters, without ; or |");
        if (string.IsNullOrWhiteSpace(Map)) fail($"{at}: map is missing");
        if (X < 0 || Y < 0) fail($"{at}: a coordinate is not negative");
        if (MinLevel is < 1 or > 250) fail($"{at}: minLevel is 1 to 250, or left out");
        if (MaxLevel is { } max && (max < Lowest || max is < 1 or > 250)) fail($"{at}: maxLevel is 1 to 250, not below minLevel, or left out");
        if (!(Empire is null || TeleporterFile.ParseEmpire(Empire) != EEmpire.NEUTRAL)) fail($"{at}: empire is shinsoo, chunjo or jinno, or left out");
        if (NotFrom is not null && (NotFrom.Count == 0 || NotFrom.Any(string.IsNullOrWhiteSpace))) fail($"{at}: notFrom is a list of maps, or left out");
        if (From is not null && (From.Count == 0 || From.Any(string.IsNullOrWhiteSpace))) fail($"{at}: from is a list of maps, or left out");
        if (NotFrom is not null && (NotFrom.Count == 0 || NotFrom.Any(string.IsNullOrWhiteSpace))) fail($"{at}: notFrom is a list of maps, or left out");
        if (ByKingdom is not null)
        {
            foreach (var (name, point) in ByKingdom)
            {
                if (TeleporterFile.ParseEmpire(name) == EEmpire.NEUTRAL) fail($"{at}: byKingdom has shinsoo, chunjo and jinno");
                if (point is null || string.IsNullOrWhiteSpace(point.Map) || point.X < 0 || point.Y < 0) fail($"{at}: the point of {name} needs a map and coordinates");
            }
        }

        if (Price > TeleporterFile.MaxPrice) fail($"{at}: price is at most {TeleporterFile.MaxPrice}");
        if (PriceByLevel is { Count: > 0 } bands)
        {
            if (Price != 0) fail($"{at}: price or priceByLevel, not both");
            if (bands.Any(b => b.FromLevel is < 1 or > 250 || b.Price > TeleporterFile.MaxPrice)) fail($"{at}: a band is from level 1 to 250 and a price up to {TeleporterFile.MaxPrice}");
            for (var i = 1; i < bands.Count; i++)
                if (bands[i].FromLevel <= bands[i - 1].FromLevel) fail($"{at}: the bands of priceByLevel go up by fromLevel");
            if (bands[0].FromLevel > Math.Max(Lowest, 1)) fail($"{at}: the first band of priceByLevel starts at or below minLevel (or at 1), or a level would have no price");
        }
    }
}

internal sealed record TeleporterName(string Pt, string En);

internal sealed record TeleporterPriceBand(int FromLevel, uint Price);

internal sealed record TeleporterPoint(string Map, int X, int Y);

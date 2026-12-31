using System.Text.Json;
using System.Text.Json.Serialization;

#pragma warning disable CA1002 // plain lists: the file is read once, then only read
namespace Pallasite.Game.Fishing;

/// <summary>How long after the bite a fish is best pulled, and how the chance falls away from that moment (docs/design/items/fishing.md, section 3)</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Timing>))]
internal enum Timing
{
    /// <summary>Best 3 s after the bite</summary>
    Normal,

    /// <summary>Best 5 s after the bite</summary>
    Slow,

    /// <summary>Best 1 s after the bite</summary>
    Quick,

    /// <summary>As normal, 20 points more everywhere, never under 20</summary>
    Easy,

    /// <summary>Any moment inside the window</summary>
    Always,
}

/// <summary>The length of a live fish, in millimeters: most are between <see cref="Min"/> and <see cref="Max"/>, one in a hundred up to <see cref="Record"/></summary>
internal sealed class FishLength
{
    public int Min { get; init; }
    public int Max { get; init; }
    public int Record { get; init; }
}

/// <summary>A kind of fish: the item it gives, how hard it is to catch and when it is best pulled</summary>
internal sealed class FishKind
{
    public string Id { get; init; } = "";
    public uint Item { get; init; }

    /// <summary>The chance of the strength roll is (rod + bait) / difficulty, at most 100 %</summary>
    public int Difficulty { get; init; }

    public Timing Timing { get; init; } = Timing.Normal;

    /// <summary>A live fish has a length, kept in the socket 0 of the item; none for the rest</summary>
    public FishLength? Length { get; init; }
}

/// <summary>A fish of a place and how often it bites there</summary>
internal sealed class PlaceFish
{
    public string Fish { get; init; } = "";

    /// <summary>0: the fish exists and never bites</summary>
    public int Weight { get; init; }
}

/// <summary>The maps that share a list of fish. <see cref="Nothing"/> is the weight of a bite of nothing, which always fails</summary>
internal sealed class FishingPlace
{
    public string Id { get; init; } = "";
    public List<string> Maps { get; init; } = [];
    public int Nothing { get; init; }
    public List<PlaceFish> Fish { get; init; } = [];

    /// <summary>The list used by a player who has the Fishing Book; absent or empty: the usual list (the same <see cref="Nothing"/> weight)</summary>
    public List<PlaceFish>? FishWithBook { get; init; }

    /// <summary>The list a cast draws from</summary>
    public List<PlaceFish> ListFor(bool book) => book && FishWithBook is { Count: > 0 } ? FishWithBook : Fish;
}

/// <summary>A Fishing Marble: the item, and how long its effect lasts (one use of the item gives it)</summary>
internal sealed class MarbleKind
{
    public uint Item { get; init; }
    public int Minutes { get; init; } = 20;
}

/// <summary>A fish that is put on the campfire and what it becomes (the whole stack)</summary>
internal sealed class GrillRow
{
    public uint From { get; init; }
    public uint To { get; init; }
}

/// <summary>A bait: the item and the strength it adds to the rod while it is on it</summary>
internal sealed class BaitKind
{
    public uint Item { get; init; }
    public int Strength { get; init; }
}

/// <summary>
/// <c>fishing.json</c> of the data folder (docs/design/items/fishing.md). Read once at the start and checked there: a mistake stops the start with
/// the line that has it. The numbers of the rods are not here: they are the same for every server (<see cref="FishingRules"/>).
/// </summary>
internal sealed class FishingFile
{
    /// <summary>The NPC that upgrades rods; 0 for none</summary>
    public uint Fisherman { get; init; }

    /// <summary>The rods, the first is rod 1: the item numbers, from the weakest to the strongest (at most 20)</summary>
    public List<uint> Rods { get; init; } = [];

    public List<BaitKind> Baits { get; init; } = [];
    public List<FishKind> Fish { get; init; } = [];
    public List<FishingPlace> Places { get; init; } = [];

    /// <summary>The items that are a Fishing Marble</summary>
    public List<MarbleKind> Marbles { get; init; } = [];

    /// <summary>The item that puts a campfire in the world (needs <c>Game:Fishing:CampfireVnum</c>); 0 for none</summary>
    public uint CampfireItem { get; init; }

    /// <summary>What the campfire grills: the fish items and the grilled ones</summary>
    public List<GrillRow> Grill { get; init; } = [];

    public const int MaxRods = 20;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>The file as it stands, checked for everything that needs only the file; false and the line with the mistake otherwise</summary>
    public static bool TryParse(string text, out FishingFile file, out string error)
    {
        file = new FishingFile();
        try
        {
            file = JsonSerializer.Deserialize<FishingFile>(text, Options) ?? new FishingFile();
        }
        catch (JsonException e)
        {
            error = e.Message.Contains("'books'", StringComparison.OrdinalIgnoreCase)
                ? "books: the Fishing Book is now an item of Game:Special:Kinds with the effect FishingBook; take the list out of fishing.json"
                : e.Message;
            return false;
        }

        return file.Check(out error);
    }

    /// <summary>Every item number the file names</summary>
    internal IEnumerable<uint> Items() =>
        Rods.Concat(Baits.Select(b => b.Item)).Concat(Fish.Select(f => f.Item)).Concat(Marbles.Select(m => m.Item)).Concat(Grill.SelectMany(g => new[] { g.From, g.To })).Append(CampfireItem);

    internal FishKind? FishById(string id) => Fish.FirstOrDefault(f => f.Id == id);

    internal int RodNumber(uint item) => Rods.IndexOf(item) + 1;

    internal MarbleKind? MarbleOf(uint item) => Marbles.FirstOrDefault(m => m.Item == item);

    internal GrillRow? GrillOf(uint item) => Grill.FirstOrDefault(g => g.From == item);

    internal BaitKind? BaitOf(uint item) => Baits.FirstOrDefault(b => b.Item == item);

    internal FishingPlace? PlaceOf(string map) => Places.FirstOrDefault(p => p.Maps.Contains(map, StringComparer.OrdinalIgnoreCase));

    private bool Check(out string error)
    {
        error = "";
        if (Rods.Count > MaxRods || Rods.Contains(0) || Rods.Distinct().Count() != Rods.Count)
            return Fail(out error, $"rods: at most {MaxRods} item numbers, none 0, none twice");
        if (Baits.Any(b => b.Item == 0 || b.Strength is < 1 or > 1000) || Baits.Select(b => b.Item).Distinct().Count() != Baits.Count)
            return Fail(out error, "baits: each one an item number and a strength from 1 to 1000, no item twice");
        if (Baits.Any(b => Rods.Contains(b.Item))) return Fail(out error, "baits: an item cannot be a rod too");
        foreach (var fish in Fish)
        {
            if (fish.Id.Length == 0 || fish.Item == 0 || fish.Difficulty is < 1 or > 100_000)
                return Fail(out error, $"fish {fish.Id}: an id, an item number and a difficulty from 1 to 100000");
            if (fish.Length is { } l && !(l.Min > 0 && l.Min <= l.Max && l.Max <= l.Record))
                return Fail(out error, $"fish {fish.Id}: the length needs 0 < min <= max <= record");
        }

        if (Marbles.Any(m => m.Item == 0 || m.Minutes is < 1 or > 1440) || Marbles.Select(m => m.Item).Distinct().Count() != Marbles.Count)
            return Fail(out error, "marbles: each one an item number (none twice) and minutes from 1 to 1440");
        if (Grill.Any(g => g.From == 0 || g.To == 0 || g.From == g.To) || Grill.Select(g => g.From).Distinct().Count() != Grill.Count)
            return Fail(out error, "grill: each fish item once, going to another item");
        if (Fish.Select(f => f.Id).Distinct().Count() != Fish.Count) return Fail(out error, "fish: an id is used twice");
        foreach (var place in Places)
        {
            if (place.Id.Length == 0 || place.Maps.Count == 0 || place.Nothing is < 0 or > 100_000)
                return Fail(out error, $"place {place.Id}: an id, at least one map and a weight of nothing from 0 to 100000");
            if (place.Fish.Any(f => f.Weight is < 0 or > 100_000 || FishById(f.Fish) is null))
                return Fail(out error, $"place {place.Id}: every fish must be one of the list of fish, with a weight from 0 to 100000");
            if (place.Fish.Select(f => f.Fish).Distinct().Count() != place.Fish.Count) return Fail(out error, $"place {place.Id}: a fish is listed twice");
            if (place.Nothing + place.Fish.Sum(f => f.Weight) <= 0) return Fail(out error, $"place {place.Id}: no weight at all");
            if (place.FishWithBook is { } withBook)
            {
                if (withBook.Any(f => f.Weight is < 0 or > 100_000 || FishById(f.Fish) is null) || withBook.Select(f => f.Fish).Distinct().Count() != withBook.Count)
                    return Fail(out error, $"place {place.Id}: fishWithBook needs fish of the list, once each, with a weight from 0 to 100000");
                if (withBook.Count > 0 && place.Nothing + withBook.Sum(f => f.Weight) <= 0) return Fail(out error, $"place {place.Id}: no weight at all with the book");
            }

        }

        if (Places.Select(p => p.Id).Distinct().Count() != Places.Count) return Fail(out error, "places: an id is used twice");
        var twice = Places.SelectMany(p => p.Maps).GroupBy(m => m, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        return twice is null || Fail(out error, $"places: the map {twice.Key} is in two of them");
    }

    private static bool Fail(out string error, string text)
    {
        error = text;
        return false;
    }
}

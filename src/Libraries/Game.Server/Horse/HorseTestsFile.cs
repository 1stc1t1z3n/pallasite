using System.Text.Json;

#pragma warning disable CA1002 // plain lists: the file is read once, then only read
namespace Pallasite.Game.Horse;

/// <summary>A place of a ride test, in the world's coordinates, and how near counts as arrived</summary>
internal sealed class RidePoint
{
    public int X { get; init; }
    public int Y { get; init; }
}

/// <summary>A ride: the horse levels it can be given for, the map and the points to ride to (all on one map), in this order or in any</summary>
internal sealed class RideTest
{
    /// <summary>The levels this ride can be the test for (the level the horse gets): 2 to 10</summary>
    public List<int> Levels { get; init; } = [];

    public string Map { get; init; } = "";
    public bool Ordered { get; init; }
    public int Radius { get; init; } = 600;
    public List<RidePoint> Points { get; init; } = [];
}

/// <summary>A hunt: how many of a monster, killed by his own hand while he stays in the saddle, for the level the horse gets (12 to 20)</summary>
internal sealed class HuntTest
{
    public int Level { get; init; }
    public uint Monster { get; init; }
    public int Count { get; init; }
}

/// <summary>A big test (the level 11 or 21): its monsters (any of them counts, the party's kills too), how many, in how many minutes, the price and the rider's level</summary>
internal sealed class BigTest
{
    public int Level { get; init; }
    public List<uint> Monsters { get; init; } = [];
    public int Count { get; init; }
    public int Minutes { get; init; } = 30;
    public int Price { get; init; }
    public int RiderLevel { get; init; }
}

/// <summary>
/// The operator's file <c>horse_tests.json</c> (docs/docs/Configuration/horse-tests.md): the rides and hunts of the steps 2 to 10 and 12 to 20,
/// and, if it wants other numbers than the built-in ones, the two big tests. No file: no step is offered, and the big tests use the built-in numbers
/// </summary>
internal sealed class HorseTestsFile
{
    public List<RideTest> Rides { get; init; } = [];
    public List<HuntTest> Hunts { get; init; } = [];
    public List<BigTest> Tests { get; init; } = [];

    public const int MaxPoints = 16;

    /// <summary>The big tests of the classic numbers, used for a level the file does not name</summary>
    internal static readonly BigTest[] Classic =
    [
        new() { Level = 11, Monsters = [2105, 2107], Count = 100, Minutes = 30, Price = 500_000, RiderLevel = 35 },
        new() { Level = 21, Monsters = [1002], Count = 300, Minutes = 30, Price = 1_000_000, RiderLevel = 50 },
    ];

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>True for a level that has a step of the normal kind (not 1, not the big ones 11 and 21, not above 20: 22 to 30 are not built)</summary>
    internal static bool IsNormalLevel(int level) => level is >= 2 and <= 20 && level != 11;

    internal BigTest BigTestOf(int level) => Tests.FirstOrDefault(t => t.Level == level) ?? Classic.First(t => t.Level == level);

    internal IEnumerable<int> RideIndexesFor(int level) => Rides.Select((r, i) => (r, i)).Where(x => x.r.Levels.Contains(level)).Select(x => x.i);

    internal bool HasTestFor(int level) => level <= 10 ? RideIndexesFor(level).Any() : Hunts.Any(h => h.Level == level);

    internal static bool TryParse(string text, out HorseTestsFile file, out string error)
    {
        file = new HorseTestsFile();
        try
        {
            file = JsonSerializer.Deserialize<HorseTestsFile>(text, Options) ?? new HorseTestsFile();
        }
        catch (JsonException e)
        {
            error = e.Message;
            return false;
        }

        return file.Check(out error);
    }

    internal bool Check(out string error)
    {
        error = "";
        for (var i = 0; i < Rides.Count; i++)
        {
            var r = Rides[i];
            if (r.Levels.Count == 0 || r.Levels.Any(l => l is < 2 or > 10)) return Fail(out error, $"rides[{i}]: levels are 2 to 10, at least one");
            if (string.IsNullOrWhiteSpace(r.Map)) return Fail(out error, $"rides[{i}]: a map is needed");
            if (r.Points.Count is < 1 or > MaxPoints) return Fail(out error, $"rides[{i}]: 1 to {MaxPoints} points");
            if (r.Radius is < 100 or > 5000) return Fail(out error, $"rides[{i}]: the radius is 100 to 5000");
            if (r.Points.Any(p => p.X < 0 || p.Y < 0)) return Fail(out error, $"rides[{i}]: a point has a negative coordinate");
        }

        if (Hunts.Any(h => h.Level is < 12 or > 20 || h.Level == 11 || h.Monster == 0 || h.Count is < 1 or > 1000))
            return Fail(out error, "hunts: levels are 12 to 20 (not 11), a monster number and a count of 1 to 1000");
        if (Hunts.Select(h => h.Level).Distinct().Count() != Hunts.Count) return Fail(out error, "hunts: a level twice");
        if (Tests.Any(t => t.Level is not (11 or 21) || t.Monsters.Count == 0 || t.Monsters.Contains(0) || t.Count is < 1 or > 5000 ||
                           t.Minutes is < 1 or > 600 || t.Price < 0 || t.RiderLevel is < 1 or > 120))
            return Fail(out error, "tests: the level is 11 or 21, monsters (none 0), a count of 1 to 5000, minutes 1 to 600, a price of 0 or more, a rider level of 1 to 120");
        return Tests.Select(t => t.Level).Distinct().Count() == Tests.Count || Fail(out error, "tests: a level twice");
    }

    private static bool Fail(out string error, string text)
    {
        error = text;
        return false;
    }
}

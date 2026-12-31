using System.Text.Json;
using System.Text.Json.Serialization;
using Pallasite.API.Game.Guild;

namespace Pallasite.Game.Lands;

/// <summary>How far a building's ground goes from its middle, in centimetres, before it is turned</summary>
internal sealed record Ground(int Left, int Back, int Right, int Front);

internal sealed record Material(uint Item, int Count);

/// <summary>A building of the file. A plot holds one of each <c>Group</c>; <c>NeedsGroup</c> has to stand there first</summary>
internal sealed record Building(uint Number, string? Kind, Ground? Ground, uint Yang, IReadOnlyList<Material?>? Materials = null, string? Group = null,
    string? NeedsGroup = null, int AltarLevel = 0, int TurnX = 0, int TurnY = 0, bool Players = false, IReadOnlyList<Ground?>? Walls = null, uint Npc = 0);

/// <summary><c>buildings.json</c> (docs/guide/configuration/guild-land.md): what a guild may put on its plot</summary>
internal sealed record BuildingFile(IReadOnlyList<Building?>? Buildings)
{
    /// <summary>The movement check lets half a metre of blocked path pass, so a wall is twice that or more</summary>
    private const int ThinnestWall = 100;

    /// <summary>The kind of the guild's alchemists, one building number for each ore</summary>
    public const string AlchemistKind = "alchemist";

    private const int MostCentimetres = 100_000; // no building is a kilometre from its middle

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Reads the text and checks what needs no item table</summary>
    public static bool TryParse(string text, out BuildingFile file, out string error)
    {
        file = new BuildingFile([]);
        try
        {
            if (JsonSerializer.Deserialize<BuildingFile>(text, Options) is not { } read)
            {
                error = "the file is empty";
                return false;
            }

            file = read;
        }
        catch (JsonException e)
        {
            error = e.Message;
            return false;
        }

        error = Problem(file) ?? "";
        return error.Length == 0;
    }

    private static string? Problem(BuildingFile file)
    {
        if (file.Buildings is not { Count: > 0 }) return "buildings has no building";
        var seen = new HashSet<uint>();
        foreach (var building in file.Buildings)
        {
            if (building is null || building.Number is 0 or > ushort.MaxValue) return $"a building needs a number from 1 to {ushort.MaxValue}";
            var name = $"building {building.Number}";
            if (!seen.Add(building.Number)) return $"{name} is there twice";
            if (building.Ground is not { } g || !Side(g.Left) || !Side(g.Back) || !Side(g.Right) || !Side(g.Front) || g.Left + g.Right == 0 || g.Back + g.Front == 0)
                return $"{name}: the ground is left, back, right and front, 0 or more centimetres, with some width and depth";
            if (building.Yang > int.MaxValue) return $"{name}: yang is at most {int.MaxValue}";
            if (building.Materials?.Any(m => m is null || m.Item == 0 || m.Count < 1) == true) return $"{name}: a material is an item and a count above 0";
            if (building.Materials?.Select(m => m!.Item).Distinct().Count() < building.Materials?.Count) return $"{name}: the same material is there twice";
            // a wall is a piece of the ground, given as the ground is; a side may be negative for a piece away from the middle
            if (building.Walls?.Any(w => w is null || w.Left > g.Left || w.Back > g.Back || w.Right > g.Right || w.Front > g.Front ||
                                         (long)w.Left + w.Right < ThinnestWall || (long)w.Back + w.Front < ThinnestWall ||
                                         Math.Min(Math.Min(w.Left, w.Back), Math.Min(w.Right, w.Front)) < -MostCentimetres) == true)
                return $"{name}: a wall is left, back, right and front as the ground, inside the ground, at least {ThinnestWall} cm wide and deep " +
                       "(a thinner one can be walked across)";
            if (building.AltarLevel is < 0 or > GuildConstants.ALTAR_MAX_LEVEL) return $"{name}: an altar level goes from 1 to {GuildConstants.ALTAR_MAX_LEVEL}";
            var smith = building.Kind is "smith-weapon" or "smith-armor" or "smith-jewel";
            if (building.Kind?.StartsWith("smith-", StringComparison.Ordinal) == true && !smith) return $"{name}: a smith is smith-weapon, smith-armor or smith-jewel";
            if ((smith || building.Kind == AlchemistKind) != building.Npc > 0) return $"{name}: a smith needs an npc, an alchemist too, and no other building has one";
            if (building.TurnX is < -360 or > 360 || building.TurnY is < -360 or > 360) return $"{name}: a turn goes from -360 to 360";
        }

        // the owner changes the ore of his alchemist by changing its number in the row: it has to stand in the very same place
        var furnaces = file.Buildings.Where(b => b!.Kind == AlchemistKind).Select(b => b!).ToList();
        if (furnaces.Count > 0)
        {
            var first = furnaces[0];
            if (string.IsNullOrEmpty(first.Group) || furnaces.Exists(b => b.Group != first.Group || b.NeedsGroup != first.NeedsGroup))
                return "the alchemists are all of one group (a plot holds one) and need the same";
            if (furnaces.Exists(b => b.Ground != first.Ground || !(b.Walls ?? []).SequenceEqual(first.Walls ?? [])))
                return "the alchemists all have the same ground and walls";
            if (furnaces.Select(b => b.Npc).Distinct().Count() != furnaces.Count) return "each alchemist has an npc of its own: it says which ore is his";
        }

        return file.Buildings.FirstOrDefault(b => b!.NeedsGroup is { } needed && !file.Buildings.Any(o => o!.Group == needed)) is { } lost
            ? $"building {lost.Number} needs the group {lost.NeedsGroup}, which no building has"
            : null;

        static bool Side(int value) => value is >= 0 and <= MostCentimetres;
    }
}

/// <summary>
/// The ground a building covers: a rectangle round its middle, turned with it. At 0 degrees left is -x, back -y, right +x and front +y; a turn
/// takes the front from +y to +x, as the direction of a character does (our choice, no public source). Centimetres of the world.
/// </summary>
internal readonly record struct Footprint(int X, int Y, Ground Ground, int Turn)
{
    // worked out once: every monster that appears on a built plot asks
    private readonly (double Sin, double Cos) _turn = Math.SinCos(Turn * Math.PI / 180);

    /// <summary>A point given from the middle, before the turn, where it is in the world</summary>
    private (double X, double Y) At(double x, double y)
    {
        var (sin, cos) = _turn;
        return (X + x * cos + y * sin, Y - x * sin + y * cos);
    }

    public (double X, double Y)[] Corners() =>
        [At(-Ground.Left, -Ground.Back), At(Ground.Right, -Ground.Back), At(Ground.Right, Ground.Front), At(-Ground.Left, Ground.Front)];

    /// <summary>The point is on the ground, its edges too</summary>
    public bool Holds(int x, int y)
    {
        var (sin, cos) = _turn;
        double dx = x - X, dy = y - Y;
        var (lx, ly) = (dx * cos - dy * sin, dx * sin + dy * cos);
        return lx >= -Ground.Left - 0.5 && lx <= Ground.Right + 0.5 && ly >= -Ground.Back - 0.5 && ly <= Ground.Front + 0.5;
    }

    /// <summary>Points over the whole ground, its edges too, no farther apart than <paramref name="step"/></summary>
    public IEnumerable<(int X, int Y)> Points(int step)
    {
        for (var x = -Ground.Left; ; x = Math.Min(x + step, Ground.Right))
        {
            for (var y = -Ground.Back; ; y = Math.Min(y + step, Ground.Front))
            {
                var (px, py) = At(x, y);
                yield return ((int)Math.Round(px), (int)Math.Round(py));
                if (y == Ground.Front) break;
            }

            if (x == Ground.Right) break;
        }
    }

    /// <summary>Two rectangles cover some ground in common (edges that only touch do not)</summary>
    public bool Overlaps(in Footprint other)
    {
        var (mine, theirs) = (Corners(), other.Corners());
        return !Apart(mine, theirs, mine) && !Apart(mine, theirs, theirs);

        // separating axes: a gap along a side of either rectangle
        static bool Apart((double X, double Y)[] a, (double X, double Y)[] b, (double X, double Y)[] sides)
        {
            for (var i = 0; i < 2; i++)
            {
                var (ax, ay) = (sides[i + 1].X - sides[i].X, sides[i + 1].Y - sides[i].Y);
                var slack = Math.Sqrt(ax * ax + ay * ay) / 2; // half a centimetre, along this side
                double aMin = double.MaxValue, aMax = double.MinValue, bMin = double.MaxValue, bMax = double.MinValue;
                foreach (var (x, y) in a) (aMin, aMax) = (Math.Min(aMin, x * ax + y * ay), Math.Max(aMax, x * ax + y * ay));
                foreach (var (x, y) in b) (bMin, bMax) = (Math.Min(bMin, x * ax + y * ay), Math.Max(bMax, x * ax + y * ay));
                if (aMax <= bMin + slack || bMax <= aMin + slack) return true;
            }

            return false;
        }
    }
}

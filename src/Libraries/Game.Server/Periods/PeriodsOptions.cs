using System.Globalization;

namespace Pallasite.Game.Periods;

/// <summary><c>Game:Periods</c>: named periods with a start and an end, what only drops in one and who only stands in the world in one. None by default</summary>
public class PeriodsOptions
{
    /// <summary>The time zone of the dates (an id of the system, <c>Europe/Lisbon</c>)</summary>
    public string TimeZone { get; set; } = "Europe/Lisbon";

    /// <summary>The periods by name; a name is read without regard to case</summary>
    public Dictionary<string, PeriodDates> Dates { get; } = new(StringComparer.OrdinalIgnoreCase);

    public IList<PeriodDrop> Drops { get; } = [];

    public IList<PeriodPerson> People { get; } = [];

    /// <summary>What is wrong, or null. The items are checked when the server has read them</summary>
    internal string? Problem()
    {
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var zone))
            return "Game:Periods:TimeZone is not a time zone this machine knows (on Alpine they come with the package tzdata)";

        foreach (var (name, dates) in Dates)
        {
            if (!TryParse(dates.Start, zone, out var start) || !TryParse(dates.End, zone, out var end))
                return $"Game:Periods:Dates:{name}: Start and End are written \"yyyy-MM-dd HH:mm\", as \"2027-10-25 00:00\"";
            if (end <= start) return $"Game:Periods:Dates:{name}: End is not after Start";
        }

        for (var i = 0; i < Drops.Count; i++)
        {
            var drop = Drops[i];
            if (!Dates.ContainsKey(drop.Period))
                return $"Game:Periods:Drops:{i}: there is no period '{drop.Period}' in Game:Periods:Dates";
            if (drop.Chance is not (> 0 and <= 100))
                return $"Game:Periods:Drops:{i}: Chance is a percentage above 0 and up to 100";
            if (drop.MinLevel < 1 || drop.MaxLevel < drop.MinLevel)
                return $"Game:Periods:Drops:{i}: MinLevel is at least 1 and MaxLevel is not below it";
        }

        for (var i = 0; i < People.Count; i++)
        {
            var person = People[i];
            if (!Dates.ContainsKey(person.Period))
                return $"Game:Periods:People:{i}: there is no period '{person.Period}' in Game:Periods:Dates";
            if (person.Person == 0 || person.Map.Length == 0)
                return $"Game:Periods:People:{i}: Person is the number of an NPC and Map the name of a map";
            if (person.X < 0 || person.Y < 0 || person.Direction is < 0 or > 8 || person.DaysAfter is < 0 or > 366)
                return $"Game:Periods:People:{i}: X and Y are not below 0, Direction goes from 0 to 8 and DaysAfter from 0 to 366";
        }

        return null;
    }

    /// <summary>How long a period lasts, or null when there is none of this name or its dates cannot be read</summary>
    internal TimeSpan? LengthOf(string name) =>
        Dates.TryGetValue(name, out var dates) && TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out var zone) &&
        TryParse(dates.Start, zone, out var start) && TryParse(dates.End, zone, out var end) ? end - start : null;

    /// <summary>
    /// The instant of a wall clock time of the zone, read as the daily event reads its hours: of the hour that happens
    /// twice the second one, and the hour that is skipped counts as the one after it
    /// </summary>
    internal static bool TryParse(string? text, TimeZoneInfo zone, out DateTimeOffset instant)
    {
        var read = DateTime.TryParseExact(text, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var local);
        instant = read ? new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime() : default;
        return read;
    }
}

public class PeriodDates
{
    public string Start { get; set; } = "";
    public string End { get; set; } = "";
}

/// <summary>An NPC who stands in the world from the start of a period to its end</summary>
public class PeriodPerson
{
    public string Period { get; set; } = "";

    /// <summary>The number of the NPC in the monsters' table</summary>
    public uint Person { get; set; }

    public string Map { get; set; } = "";

    /// <summary>The place inside the map, as in its spawn files</summary>
    public int X { get; set; }

    public int Y { get; set; }

    /// <summary>As in the spawn files: 1 south, on to 8 south west; 0: any</summary>
    public int Direction { get; set; }

    /// <summary>He stays this many days after the period's end</summary>
    public int DaysAfter { get; set; }
}

/// <summary>An item every kill may drop while its period is on</summary>
public class PeriodDrop
{
    public string Period { get; set; } = "";
    public uint Item { get; set; }

    /// <summary>In percent, before what changes the chance of any common drop</summary>
    public double Chance { get; set; }

    /// <summary>The levels of the monsters that drop it, both included</summary>
    public byte MinLevel { get; set; } = 1;

    public byte MaxLevel { get; set; } = byte.MaxValue;
}

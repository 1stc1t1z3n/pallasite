namespace Pallasite.Game.Skills;

/// <summary>
/// What the server takes from a monster's motion files for its skills. A motion lists its events in groups (<c>Group EventNN</c>, each
/// with a <c>MotionEventType</c> and a <c>StartingTime</c>); the generic reader of the msa files ignores the groups and keeps the last
/// value of a key, which is not the first blow, so this one reads the groups.
/// </summary>
internal static class MotionEvents
{
    /// <summary>The event type of an area blow in a motion file</summary>
    internal const int AreaBlow = 4;

    /// <summary>Seconds of the first event of type <see cref="AreaBlow"/> in the lines of a motion file, or null when it has none</summary>
    internal static double? FirstBlowSeconds(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        int? type = null;
        double? start = null;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.StartsWith("Group", StringComparison.OrdinalIgnoreCase))
            {
                (type, start) = (null, null); // a new event begins
                continue;
            }

            var parts = line.Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length != 2) continue;
            if (parts[0].Equals("MotionEventType", StringComparison.OrdinalIgnoreCase) && int.TryParse(parts[1], out var t)) type = t;
            else if (parts[0].Equals("StartingTime", StringComparison.OrdinalIgnoreCase) &&
                     double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s))
            {
                start = s;
            }

            if (type == AreaBlow && start is { } at) return double.IsFinite(at) && at >= 0 ? at : null; // NaN or infinity: no time
        }

        return null;
    }

    /// <summary>The skill slot a motion name stands for: <c>SPECIAL</c> the first, <c>SPECIAL1</c> the second... (a few folders say <c>SPECIAL_ATTACK1</c> and 2 for the first two); -1 for any other</summary>
    internal static int SlotOf(string name) => name.ToUpperInvariant() switch
    {
        "SPECIAL" or "SPECIAL_ATTACK1" => 0,
        "SPECIAL1" or "SPECIAL_ATTACK2" => 1,
        "SPECIAL2" => 2,
        "SPECIAL3" => 3,
        "SPECIAL4" => 4,
        _ => -1
    };
}

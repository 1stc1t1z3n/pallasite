using Pallasite.API.Core.Models;

namespace Pallasite.Game.Mining;

/// <summary>What a monster that is a vein knows of itself (the tick only)</summary>
internal sealed class MiningVein
{
    public required VeinKind Kind { get; init; }
    public required VeinPlace Place { get; init; }

    /// <summary>The vein has gone (its life ended): a dig on it ends without a roll</summary>
    public bool Gone { get; set; }
}

/// <summary>
/// Everything one dig decides, drawn once when it starts from one source: the strokes, the roll of the ore, the two rolls of the amount and where the stack falls.
/// </summary>
internal readonly record struct DigDraw(int Strokes, int OreRoll, int BandRoll, int WithinRoll, int OffsetX, int OffsetY)
{
    /// <summary>Within 2 m of the player</summary>
    internal const int FallUnits = 200;

    public static DigDraw Make(Func<int, int, int> between)
    {
        ArgumentNullException.ThrowIfNull(between);
        return new DigDraw(MiningRules.Strokes(between(MiningRules.MinStrokes, MiningRules.MaxStrokes + 1)), between(1, 101), between(1, 101), between(1, 11),
            between(-FallUnits, FallUnits + 1), between(-FallUnits, FallUnits + 1));
    }
}

/// <summary>A dig that is going: kept in memory on the tick only (nothing of it is saved)</summary>
internal sealed class DigSession
{
    public required World.Entities.MonsterEntity Vein { get; init; }

    /// <summary>The map he and the vein were on when it started: warping or a vein moved to another map ends the dig</summary>
    public required Pallasite.API.Game.World.IMap Map { get; init; }
    public required ItemInstance Pickaxe { get; init; }
    public required int Grade { get; init; }
    public required DigDraw Draw { get; init; }
    public required long StartedAt { get; init; }

    /// <summary>Where he stood: moving ends the dig</summary>
    public required (int X, int Y) At { get; init; }

    /// <summary>His life at the last tick: less is a hit</summary>
    public uint Hp { get; set; }

    /// <summary>The strokes times the seconds of a stroke</summary>
    public required TimeSpan Length { get; init; }
}

/// <summary>The clicks of a player on veins, for the pace limit, and the text of a refusal told once a second at most</summary>
internal sealed class DigPace
{
    private long _last, _toldAt;

    /// <summary>True, and the click counted, when it is not too soon after the last</summary>
    public bool Allow(TimeProvider time, double minSeconds)
    {
        var now = time.GetTimestamp();
        if (_last != 0 && time.GetElapsedTime(_last, now).TotalSeconds < minSeconds) return false;
        _last = now;
        return true;
    }

    /// <summary>True, and the time noted, when no text of a refusal was told in the last second</summary>
    public bool MayTell(TimeProvider time)
    {
        var now = time.GetTimestamp();
        if (_toldAt != 0 && time.GetElapsedTime(_toldAt, now).TotalSeconds < 1) return false;
        _toldAt = now;
        return true;
    }
}

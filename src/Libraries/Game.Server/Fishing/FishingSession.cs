using Pallasite.API.Core.Models;

#pragma warning disable CA5394 // fishing draws are game draws from a seed, not secrets
namespace Pallasite.Game.Fishing;

/// <summary>
/// Everything one cast decides, drawn once when the line goes out from one seed, so a cast is exactly reproducible from it (docs/design/items/fishing.md, section 4):
/// the time to the bite, the shift of the best moment, which fish (or nothing), the two rolls, the training roll and the seed of the length.
/// </summary>
internal readonly record struct CastDraw(TimeSpan BiteAfter, int Shift, int FishRoll, int TimeRoll, int StrengthRoll, int TrainRoll, int LengthSeed)
{
    /// <summary>The draws of a cast, in a fixed order, from one random source</summary>
    public static CastDraw Make(Random random, FishingOptions options, int totalWeight)
    {
        var bite = TimeSpan.FromMilliseconds(random.NextInt64(options.BiteMinSeconds * 1000L, options.BiteMaxSeconds * 1000L + 1));
        var jitter = options.BestMomentJitterSteps;
        var shift = jitter == 0 ? 0 : random.Next(-jitter, jitter + 1);
        return new CastDraw(bite, shift, random.Next(Math.Max(1, totalWeight)), random.Next(100), random.Next(100), random.Next(), random.Next());
    }
}

/// <summary>A line that is out: the state of one player's fishing, kept in memory on the tick only (nothing of it is saved)</summary>
internal sealed class FishingSession
{
    public required ItemInstance Rod { get; init; }
    public required int RodNumber { get; init; }
    public required FishKind? Fish { get; init; }
    public required CastDraw Draw { get; init; }
    public required long CastAt { get; init; }
    public required byte Rotation { get; init; }

    /// <summary>Where he stood: moving ends the line</summary>
    public required (int X, int Y) At { get; init; }

    /// <summary>His life at the last tick: less is a hit</summary>
    public uint Hp { get; set; }

    /// <summary>The bite has come (the float moved)</summary>
    public bool Bitten { get; set; }

    public long BiteAt { get; set; }
}

/// <summary>A campfire a player lit: the NPC, its map, and the event that puts it out</summary>
internal sealed record Campfire(Pallasite.Game.World.Entities.MonsterEntity Fire, Pallasite.API.Game.World.IMap Map, long EventId);

/// <summary>The casts of a player, for the pace limit</summary>
internal sealed class FishingPace
{
    private readonly Queue<long> _casts = new();
    private long _last, _toldAt;

    /// <summary>True, and the cast counted, when it is not too soon after the last and not too many in the window</summary>
    public CastPace Allow(TimeProvider time, FishingOptions options)
    {
        var now = time.GetTimestamp();
        var tooSoon = _last != 0 && time.GetElapsedTime(_last, now).TotalSeconds < options.MinSecondsBetweenCasts;
        if (options.MaxCastsPerWindow > 0)
        {
            // a refused cast counts in the window too: a program that casts without end runs into the limit
            while (_casts.Count > 0 && time.GetElapsedTime(_casts.Peek(), now).TotalMinutes >= options.CastsWindowMinutes) _casts.Dequeue();
            if (_casts.Count >= options.MaxCastsPerWindow) return CastPace.TooMany;
            _casts.Enqueue(now);
        }

        if (tooSoon) return CastPace.TooSoon;
        _last = now;
        return CastPace.Ok;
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

internal enum CastPace { Ok, TooSoon, TooMany }

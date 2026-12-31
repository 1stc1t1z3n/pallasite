namespace Pallasite.Game.Dungeons;

/// <summary>The boss of a phase that ends by <c>{"killed": vnum}</c> and what it does by moves (docs/design/dungeons/dungeon-pieces.md, P17). Metres and seconds</summary>
/// <param name="PlainBlows">False: it hits only by moves</param>
/// <param name="MovesBelowPercent">No move while it has more life than this</param>
internal sealed record PhaseBoss(IReadOnlyList<BossMove>? Moves = null, bool PlainBlows = true, int MovesBelowPercent = 100, IReadOnlyList<BossBand>? Bands = null)
{
    public const int MaxMoves = 8;

    private static bool Range(IReadOnlyList<double>? r, double min, double max) => r is null || (r.Count == 2 && r[0] >= min && r[0] <= r[1] && r[1] <= max);

    public string? Why()
    {
        var moves = Moves ?? [];
        var bands = Bands ?? [];
        if (moves.Count > MaxMoves || bands.Count > MaxMoves) return "at most 8 moves and 8 bands";
        if (!PlainBlows && moves.Count == 0) return "a boss with no plain blows needs moves";
        if (moves.Count == 0 && bands.Count == 0) return "moves or bands";
        if (MovesBelowPercent is < 1 or > 100) return "movesBelowPercent is 1 to 100";
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in moves)
        {
            if (m is null || string.IsNullOrEmpty(m.Id) || !ids.Add(m.Id)) return "a move needs an id of its own";
            if (m.Slot is < 0 or > 4) return "a move's slot is 0 to 4";
            if (m.Kind is not ("melee" or "ranged" or "magic")) return "a move's kind is melee, ranged or magic";
            if (m.Pause is null || !Range(m.Pause, 1, 600)) return "a move's pause is [from, to], 1 to 600";
            if (m.Damage is null || !Range(m.Damage, 0, 1_000_000)) return "a move's damage is [from, to], 0 to 1000000";
            if (m.HitAfter is < 0 or > 10 || m.Hold is < 1 or > 60 || m.Hold < m.HitAfter) return "a move's hitAfter is 0 to 10 and its hold 1 to 60, not less than hitAfter";
            if (m.Reach is < 1 or > 100) return "a move's reach is 1 to 100";
            if (m.Throw is < 0 or > 30) return "a move's throw is 0 to 30";
            if (!Range(m.LifePercent, 0, 100) || !Range(m.Stun, 0, 10)) return "a move's lifePercent is [from, to] of 0 to 100 and its stun of 0 to 10";
            if (m.Match is { } match && (match.ClassDraws is < 0 or > 2 || match.SexPercent is < 0 or > 100 || !Range(match.LifePercent, 0, 100) || !Range(match.Stun, 0, 10)))
                return "a match has classDraws 0 to 2, sexPercent 0 to 100, lifePercent [from, to] of 0 to 100 and stun of 0 to 10";
        }

        var lives = new HashSet<int>();
        foreach (var b in bands)
        {
            if (b is null || b.BelowPercent is < 1 or > 100 || !lives.Add(b.BelowPercent)) return "a band needs a belowPercent of its own, 1 to 100";
            if (b.LifeBackPlus is < 0 or > 100) return "a band's lifeBackPlus is 0 to 100";
            if (b.PausePercent is < 10 or > 500 || b.DamagePercent is < 10 or > 500 || b.TakenPercent is < 10 or > 500) return "a band's percents are 10 to 500";
            if ((b.Order ?? []).Any(id => !ids.Contains(id)) || (b.Order ?? []).Distinct(StringComparer.Ordinal).Count() != (b.Order?.Count ?? 0))
                return "a band's order names moves, each once";
            if ((b.LifePlus ?? new Dictionary<string, double>()).Any(p => !ids.Contains(p.Key) || p.Value is < 0 or > 100)) return "a band's lifePlus is 0 to 100 for a move";
        }

        // the band that changes nothing is the life above all of them
        foreach (var band in bands.Append(new BossBand(100)))
        {
            foreach (var m in moves)
            {
                if (m.Pause[0] * band.PausePercent / 100 < 1) return "a move's pause after a band's pausePercent is at least 1 s";
                var matches = m.Match is { } match ? match.ClassDraws + (match.SexPercent > 0 ? 1 : 0) : 0;
                var share = (m.LifePercent?[1] ?? 0) + (band.LifePlus?.GetValueOrDefault(m.Id) ?? 0) + matches * (m.Match?.LifePercent?[1] ?? 0);
                if (share * band.DamagePercent / 100 > 100) return "a move's share of life, with what matches and the band add, is at most 100";
            }
        }

        return null;
    }
}

/// <param name="Slot">Which of the monster's skill motions the client plays, 0 to 4</param>
/// <param name="Pause">Seconds until this move again, drawn at each use</param>
/// <param name="Hold">Seconds until any move may start again</param>
/// <param name="LifePercent">Of the victim's maximum life, on top of <c>Damage</c></param>
internal sealed record BossMove(string Id, int Slot, IReadOnlyList<double> Pause, double Reach, IReadOnlyList<double> Damage, string Kind = "melee", double HitAfter = 1, double Hold = 1,
    IReadOnlyList<double>? LifePercent = null, IReadOnlyList<double>? Stun = null, double Throw = 0, bool ThrowToBoss = false, bool ThenFarthest = false, BossMatch? Match = null);

/// <summary>Drawn at each use: classes (the same one may come twice) and, some of the times, a sex. A player adds these once for each that fits</summary>
internal sealed record BossMatch(int ClassDraws = 0, int SexPercent = 0, IReadOnlyList<double>? LifePercent = null, IReadOnlyList<double>? Stun = null);

/// <summary>How the boss is at or below a share of its life; the lowest that fits counts</summary>
internal sealed record BossBand(int BelowPercent, IReadOnlyList<string>? Order = null, int PausePercent = 100, int DamagePercent = 100, int TakenPercent = 100,
    IReadOnlyDictionary<string, double>? LifePlus = null, int LifeBackPlus = 0);

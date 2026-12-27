using System.Text.Json;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// A step of a dungeon (docs/design/instances.md section 5). <c>At</c> is where the floor starts (units of 100, as <c>/goto</c>): a phase whose <c>At</c> is not the
/// one before moves the players there. <c>Spawn</c> is put when the phase begins; <c>Waves</c> are put again and again until it ends. It ends by <c>Until</c>:
/// <c>{"killed":"all"}</c> (what it put at the start), <c>{"killed":vnum}</c> (every monster of that vnum), or <c>{"kills":[min,max]}</c> (any kills,
/// the number drawn when the phase begins). <c>TrueOne</c> instead of <c>Spawn</c> ends by <c>{"killed":"true"}</c>. With <c>LimitSeconds</c>
/// the run is lost when the time runs out. <c>RestSeconds</c> pass before the next one.
/// </summary>
internal sealed record DungeonPhase(DungeonPoint At, IReadOnlyList<PhaseSpawn>? Spawn, PhaseWaves? Waves, PhaseEnd Until, int RestSeconds = 0,
    IReadOnlyList<PhaseThreshold>? Thresholds = null, TextPair? Say = null, PhaseTrueOne? TrueOne = null, int? LimitSeconds = null)
{
    public const int MaxTrueOnePlaces = 12;

    /// <summary>What is put when the phase begins: the spawns, or one monster at each place of the true one among false ones</summary>
    public IReadOnlyList<PhaseSpawn> AtStart() =>
        TrueOne is { Places: { } places } t ? places.Select(p => new PhaseSpawn(t.Monster, p.X, p.Y)).ToList() : Spawn ?? [];

    /// <summary>What is wrong with this phase, or null</summary>
    /// <param name="most">Monsters at once (<c>Game:Dungeons:MaxMonstersAtOnce</c>)</param>
    public string? Why(int most = DungeonFile.MaxMonstersAtOnce)
    {
        if (At is null) return "at is missing";
        if (At.X < 0 || At.Y < 0) return "at is not negative";
        if (Until is null) return "until is missing";
        if (Say?.Why() is { } sayWhy) return $"say: {sayWhy}";
        if (RestSeconds is < 0 or > DungeonFile.MaxRestSeconds) return $"restSeconds is 0 to {DungeonFile.MaxRestSeconds}";
        foreach (var s in (IEnumerable<PhaseSpawn>)(Spawn ?? []).Concat(Waves?.Spawn ?? []))
        {
            if (s is null || (s.Monster == 0) == (s.Group == 0) || s.Count < 1 || s.Count > most || s.X < 0 || s.Y < 0)
                return $"a spawn needs a monster or a group (one of them), a count of 1 to {most} and a place that is not negative";
            if (s.BackAfterSeconds is < 1 or > 3600) return "a spawn's backAfterSeconds is 1 to 3600";
            if (s.LifePerMemberPercent is < 0 or > 500) return "a spawn's lifePerMemberPercent is 0 to 500";
        }

        if ((Spawn ?? []).Sum(s => s.Count) > most || (Waves?.Spawn ?? []).Sum(s => s.Count) > most)
            return $"more than {most} monsters in one step";
        if ((Waves?.Spawn ?? []).Any(s => s.BackAfterSeconds is not null)) return "backAfterSeconds is for the lines of spawn: waves come by their own clock";
        if (LimitSeconds is < 30 or > 3600) return "limitSeconds is 30 to 3600";
        if (TrueOne is { } hidden)
        {
            if (hidden.Monster == 0 || hidden.Places is not { Count: >= 2 and <= MaxTrueOnePlaces } || hidden.Places.Any(p => p is null || p.X < 0 || p.Y < 0))
                return $"trueOne needs a monster and 2 to {MaxTrueOnePlaces} places that are not negative";
            if (hidden.FalseGoesAtPercent is < 1 or > 99) return "trueOne.falseGoesAtPercent is 1 to 99";
            if (Spawn is not null || Waves is not null) return "trueOne puts the monsters itself: no spawn or waves beside it";
            if (hidden.SayFalse?.Why() is { } falseWhy) return $"trueOne.sayFalse: {falseWhy}";
            if (Thresholds is { Count: > 0 }) return "a phase with trueOne has no thresholds: they are for a boss";
            if (Until.Kind != PhaseEnd.EndKind.True) return "a phase with trueOne ends by {\"killed\":\"true\"}";
        }
        else if (Until.Kind == PhaseEnd.EndKind.True)
        {
            return "killed true needs trueOne";
        }

        if (Spawn is not { Count: > 0 } && Waves is null && TrueOne is null) return "it puts nothing: spawn, waves or trueOne";
        if (Waves is { ExperiencePercent: < 0 or > 1000 }) return "waves.experiencePercent is 0 to 1000";
        if (Waves is { } w && (w.Spawn is not { Count: > 0 } || w.EverySeconds is < 5 or > 600 || w.MaxAlive < 1 || w.MaxAlive > most))
            return $"waves need a spawn, everySeconds 5 to 600 and maxAlive 1 to {most}";
        var kind = Until.Kind;
        if (kind == PhaseEnd.EndKind.Bad) return "until is {\"killed\":\"all\"}, {\"killed\":vnum}, {\"killed\":\"true\"} or {\"kills\":[min,max]}";
        if (Waves is not null && kind != PhaseEnd.EndKind.Kills) return "a phase with waves ends by kills: nothing else could ever come";
        if (kind == PhaseEnd.EndKind.All && Spawn is not { Count: > 0 }) return "killed all needs a spawn";
        if (kind == PhaseEnd.EndKind.Vnum && !(Spawn ?? []).Concat(Waves?.Spawn ?? []).Any(s => s.Monster == Until.Vnum || s.Group != 0))
            return "killed names a monster that the phase does not put";
        var back = (Spawn ?? []).Where(s => s.BackAfterSeconds is not null).ToList();
        if (back.Count > 0 && (kind == PhaseEnd.EndKind.All || (kind == PhaseEnd.EndKind.Vnum && back.Any(s => s.Monster == Until.Vnum))))
            return "a phase cannot end by the death of monsters that come back: end it by kills, or by a monster of a line with no backAfterSeconds";
        // what comes back gives its experience and drops in full: without a clock the phase would never have to end
        if (back.Count > 0 && LimitSeconds is null) return "a phase with backAfterSeconds needs limitSeconds";
        if (kind == PhaseEnd.EndKind.Kills && (Until.Kills![0] < 1 || Until.Kills[0] > Until.Kills[1] || Until.Kills[1] > 100_000)) return "kills is [min, max], 1 up";
        if (Thresholds is { Count: > 0 } list)
        {
            if (kind != PhaseEnd.EndKind.Vnum) return "thresholds are for the boss: the phase ends by {\"killed\":vnum}";
            if (list.Count > 10) return "at most 10 thresholds";
            foreach (var t in list)
            {
                if (t is null || t.BelowPercent is < 1 or > 99 || (t.Group == 0) == (t.Monster == 0) || t.Count < 1 || t.Count > most)
                    return $"a threshold needs belowPercent 1 to 99, a monster or a group (one of them) and a count of 1 to {most}";
                if (t.Say?.Why() is { } thresholdSay) return $"a threshold's say: {thresholdSay}";
                if (t.Monster != 0 && t.Monster == Until.Vnum) return "a threshold cannot call the boss's own kind";
            }
        }

        return null;
    }
}

/// <summary>When the boss is hurt below <c>belowPercent</c> of its life, once: a group of group.txt, or <c>count</c> monsters, appear where it stands</summary>
internal sealed record PhaseThreshold(int BelowPercent, uint Group = 0, uint Monster = 0, int Count = 1, TextPair? Say = null);

internal sealed record DungeonPoint(int X, int Y);

/// <summary>The true one among false ones: the same monster at every place, and only the server knows which one ends the phase</summary>
/// <param name="FalseGoesAtPercent">A false one that has lost this much of its life goes away, and the false ones leave no loot and no experience. Null: they fall as any monster</param>
internal sealed record PhaseTrueOne(uint Monster, IReadOnlyList<DungeonPoint>? Places, TextPair? SayFalse = null, int? FalseGoesAtPercent = null);

/// <summary>A monster (<c>monster</c>) or a group of group.txt (<c>group</c>: its leader and members), <c>count</c> times, near (x, y)</summary>
/// <param name="BackAfterSeconds">The line comes back this long after the last monster it put has fallen (lines of <c>spawn</c> only). Null: it is put once</param>
/// <param name="LifePerMemberPercent">The life of what it puts grows with the party: this many percent of the monster's life for each member after the first (the cave of three uses 60), by who is in at the start of the floor. 0: not at all</param>
internal sealed record PhaseSpawn(uint Monster, int X, int Y, int Count = 1, uint Group = 0, int LifePerMemberPercent = 0, int? BackAfterSeconds = null);

/// <summary>More monsters every <c>everySeconds</c>; <c>drops</c> true lets them leave what they carry (not by default: a wave that never ends is a farm)</summary>
internal sealed record PhaseWaves(IReadOnlyList<PhaseSpawn>? Spawn, int EverySeconds, int MaxAlive, bool Drops = false, int ExperiencePercent = PhaseWaves.DefaultExperiencePercent)
{
    /// <summary>What a monster of a wave or of a call gives, in percent of its experience, by default: a wave that never ends is not the way to level</summary>
    public const int DefaultExperiencePercent = 25;
}

internal sealed record PhaseEnd(JsonElement? Killed = null, int[]? Kills = null)
{
    public enum EndKind { Bad, All, Vnum, Kills, True }

    public EndKind Kind =>
        Kills is { Length: 2 } && Killed is null ? EndKind.Kills
        : Kills is null && Killed is { ValueKind: JsonValueKind.String } k && k.ValueEquals("all") ? EndKind.All
        : Kills is null && Killed is { ValueKind: JsonValueKind.String } word && word.ValueEquals("true") ? EndKind.True
        : Kills is null && Killed is { ValueKind: JsonValueKind.Number } n && n.TryGetUInt32(out var v) && v > 0 ? EndKind.Vnum
        : EndKind.Bad;

    public uint Vnum => Killed is { ValueKind: JsonValueKind.Number } n && n.TryGetUInt32(out var v) ? v : 0;
}

using System.Text.Json;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// A step of a dungeon (docs/design/dungeons/instances.md section 5). <c>At</c> is where the floor starts (units of 100, as <c>/goto</c>): a phase whose <c>At</c> is not the
/// one before moves the players there. <c>Spawn</c> is put when the phase begins; <c>Waves</c> are put again and again until it ends. It ends by <c>Until</c>:
/// <c>{"killed":"all"}</c> (what it put at the start), <c>{"killed":vnum}</c> (every monster of that vnum), or <c>{"kills":[min,max]}</c> (any kills,
/// the number drawn when the phase begins). <c>TrueOne</c> instead of <c>Spawn</c> ends by <c>{"killed":"true"}</c>. With <c>LimitSeconds</c>
/// the run is lost when the time runs out. <c>RestSeconds</c> pass before the next one.
/// </summary>
internal sealed record DungeonPhase(DungeonPoint At, IReadOnlyList<PhaseSpawn>? Spawn, PhaseWaves? Waves, PhaseEnd Until, int RestSeconds = 0,
    IReadOnlyList<PhaseThreshold>? Thresholds = null, TextPair? Say = null, PhaseTrueOne? TrueOne = null, int? LimitSeconds = null,
    IReadOnlyList<PhaseObject>? Objects = null, IReadOnlyList<PhaseKey>? Keys = null, int MostInBag = 5, PhaseGoOn? GoOn = null, PhaseSmiths? Smiths = null,
    IReadOnlyList<PhaseBossAid>? BossAids = null, PhaseBoss? Boss = null, IReadOnlyList<PhaseLifeBack>? LifeBack = null, IReadOnlyList<PhaseDoor>? Doors = null)
{
    public const int MaxTrueOnePlaces = 12;
    public const int MaxDoors = 40;
    public const int MaxDoorLayouts = 8;

    /// <summary>What is put when the phase begins: the spawns, or one monster at each place of the true one among false ones</summary>
    public IReadOnlyList<PhaseSpawn> AtStart() =>
        TrueOne is { Places: { } places } t ? [.. places.Select(p => new PhaseSpawn(t.Monster, p.X, p.Y)), .. Spawn ?? []] : Spawn ?? [];

    /// <summary>
    /// The phase ends by this one thing: used with a right click, or dragged onto the one object that takes it when it falls at the first kill.
    /// Nothing uses it up before that, so it never goes from the ground while the phase runs: a boss that does not come back may drop it only once
    /// </summary>
    public bool EndsByTheOne(uint item) =>
        Until?.Used is { } used && used.Item == item &&
        (used.On == 0 || (Objects?.Count(o => o?.Npc == used.On) == 1 && Keys?.Any(k => k?.Item == item && k.EveryKills is [1, 1]) == true));

    /// <summary>What is wrong with this phase, or null</summary>
    /// <param name="most">Monsters at once (<c>Game:Dungeons:MaxMonstersAtOnce</c>)</param>
    public string? Why(int most = DungeonFile.MaxMonstersAtOnce)
    {
        if (At is null) return "at is missing";
        if (At.X < 0 || At.Y < 0) return "at is not negative";
        if (Say?.Why() is { } sayWhy) return $"say: {sayWhy}";
        if (RestSeconds is < 0 or > DungeonFile.MaxRestSeconds) return $"restSeconds is 0 to {DungeonFile.MaxRestSeconds}";
        if (Doors is { } doors && (doors.Count > MaxDoors || doors.Any(o => o is null || o.X < 0 || o.Y < 0 || o.To is not { Count: >= 1 and <= MaxDoorLayouts }
                || o.To.Count != doors[0].To.Count || o.To.Any(e => e is null || e.X < 0 || e.Y < 0))))
            return $"doors is at most {MaxDoors}, each a place with 1 to {MaxDoorLayouts} places in to: the same number for all, not negative";
        foreach (var s in (IEnumerable<PhaseSpawn>)(Spawn ?? []).Concat(Waves?.Spawn ?? []))
        {
            if (s is null || (s.Monster != 0 ? 1 : 0) + (s.Group != 0 ? 1 : 0) + (s.OneOf is not null ? 1 : 0) != 1 || s.Count < 1 || s.Count > most || s.X < 0 || s.Y < 0)
                return $"a spawn needs a monster, a group or oneOf (one of them), a count of 1 to {most} and a place that is not negative";
            if (s.Places is { } spots && (spots.Count is < 2 or > MaxTrueOnePlaces || spots.Any(p => p is null || p.X < 0 || p.Y < 0) || s.Closes is not null || s.BackAfterSeconds is not null))
                return $"a spawn's places is 2 to {MaxTrueOnePlaces} places that are not negative, on a line with no closes and no backAfterSeconds";
            if (s.BackAfterSeconds is < 1 or > 3600) return "a spawn's backAfterSeconds is 1 to 3600";
            if (s.LifePerMemberPercent is < 0 or > 500) return "a spawn's lifePerMemberPercent is 0 to 500";
            if (s.Closes is { } gate && (gate is not [{ X: >= 0, Y: >= 0 } a, { X: >= 0, Y: >= 0 } b] || a == b || s.Group != 0 || s.OneOf is not null || s.Count != 1 || s.BackAfterSeconds is not null))
                return "closes is two different places that are not negative, on a line of one monster with no backAfterSeconds";
            if (s.OneOf is { } drawn && (drawn.Count is < 2 or > 8 || drawn.Contains(0u) || drawn.Distinct().Count() != drawn.Count || drawn.Any(v => Until?.Names(v) == true)))
                return "a spawn's oneOf is 2 to 8 different monsters, none of them the one the phase ends by";
        }

        if ((Spawn ?? []).Sum(s => s.Count) > most || (Waves?.Spawn ?? []).Sum(s => s.Count) > most)
            return $"more than {most} monsters in one step";
        if ((Waves?.Spawn ?? []).Any(s => s.OneOf is not null || s.Places is not null)) return "oneOf and places are for the lines of spawn";
        if ((Waves?.Spawn ?? []).Any(s => s.BackAfterSeconds is not null)) return "backAfterSeconds is for the lines of spawn: waves come by their own clock";
        if ((Waves?.Spawn ?? []).Any(s => s.Closes is not null)) return "closes is for the lines of spawn";
        if (GoOn is not null) return WhyRest(GoOn);
        if (Smiths is not null) return "smiths stand on a rest phase (goOn) only";
        if (Until is null) return "until is missing";
        if (LimitSeconds is < 30 or > 3600) return "limitSeconds is 30 to 3600";
        if (TrueOne is { } hidden)
        {
            if (hidden.Monster == 0 || hidden.Places is not { Count: >= 2 and <= MaxTrueOnePlaces } || hidden.Places.Any(p => p is null || p.X < 0 || p.Y < 0))
                return $"trueOne needs a monster and 2 to {MaxTrueOnePlaces} places that are not negative";
            if (hidden.FalseGoesAtPercent is < 1 or > 99) return "trueOne.falseGoesAtPercent is 1 to 99";
            // what spawn puts beside the stones is round them: it is no end of the phase, and it is put once
            if (Waves is not null || (Spawn ?? []).Any(s => s.BackAfterSeconds is not null || s.Kinds.Contains(hidden.Monster)))
                return "beside trueOne: no waves, and lines of spawn with no backAfterSeconds that do not put its monster";
            if (AtStart().Sum(s => s.Count) > most) return $"more than {most} monsters in one step";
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
        if (kind == PhaseEnd.EndKind.Bad) return "until is {\"killed\":\"all\"}, {\"killed\":vnum}, {\"killed\":[vnum,...]}, {\"killed\":\"true\"}, {\"kills\":[min,max]} or {\"used\":{\"item\":n}}";
        // with a boss, he is put at the start: else the phase would be over before the first wave
        if (Waves is not null && kind is not (PhaseEnd.EndKind.Kills or PhaseEnd.EndKind.Used) &&
            !(kind == PhaseEnd.EndKind.Vnum && (Spawn ?? []).Any(s => s.Monster == Until.Vnum || s.Group != 0)))
            return "a phase with waves ends by kills, used, or a monster that spawn puts: nothing else could ever come";
        if (Waves is { ExperienceFor: < 1 or > 10_000 }) return "waves.experienceFor is 1 to 10000";
        if (Waves is { Around: not 0 } helpers && (kind != PhaseEnd.EndKind.Vnum || helpers.Around != Until.Vnum || helpers.Drops || helpers.Spawn?.Any(s => s?.Monster == helpers.Around) == true))
            return "waves.around is the monster the phase ends by ({\"killed\":vnum}), not one of the waves, and such waves drop nothing";
        if (kind == PhaseEnd.EndKind.All && Spawn is not { Count: > 0 }) return "killed all needs a spawn";
        if (kind == PhaseEnd.EndKind.Vnum && !(Spawn ?? []).Concat(Waves?.Spawn ?? []).Any(s => s.Monster == Until.Vnum || s.Group != 0))
            return "killed names a monster that the phase does not put";
        if (kind == PhaseEnd.EndKind.Vnums && Until.Listed().Any(v => !(Spawn ?? []).Any(s => s.Monster == v || s.Group != 0)))
            return "killed names a monster that the phase does not put";
        var back = (Spawn ?? []).Where(s => s.BackAfterSeconds is not null).ToList();
        if (back.Count > 0 && (kind == PhaseEnd.EndKind.All || back.Any(s => Until.Names(s.Monster))))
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

        if (Boss is not null && Until.Kind != PhaseEnd.EndKind.Vnum) return "boss is for a phase that ends by {\"killed\":vnum}";
        return Boss?.Why() ?? WhyAids() ?? WhyLifeBack() ?? WhyKeys();
    }

    private string? WhyAids()
    {
        if (BossAids is not { } aids) return null;
        if (Until.Kind != PhaseEnd.EndKind.Vnum) return "bossAids are for the boss: the phase ends by {\"killed\":vnum}";
        if (aids.Count is < 1 or > 8) return "1 to 8 bossAids";
        foreach (var a in aids)
        {
            if (a is null || a.Monster == 0 || a.Monster == Until.Vnum || !(Spawn ?? []).Any(s => s.Kinds.Contains(a.Monster)))
                return "a boss aid needs a monster that a line of spawn puts, and it is not the boss";
            if (a.LifeBackPercent is < 0 or > 20) return "a boss aid's lifeBackPercent is 0 to 20";
            if (a.DefencePercent is < -100 or > 90) return "a boss aid's defencePercent is -100 to 90";
            if (a.DamagePercent is < -50 or > 200) return "a boss aid's damagePercent is -50 to 200";
            if (a.Shields && a.Fallen) return "shields is for monsters that stand, not for fallen ones";
            if (a.LifeBackSooner is < 0 or > 600 || a.LifeBackPlus is < 0 or > 100) return "a boss aid's lifeBackSooner is 0 to 600 and lifeBackPlus 0 to 100";
            if (a.StrengthOf != 0 && a.StrengthOf is < 2 or > 20) return "a boss aid's strengthOf is 2 to 20";
            if (a.Fallen && (a.StrengthOf != 0 || (Spawn ?? []).Any(s => s.OneOf?.Contains(a.Monster) == true))) return "fallen is not for strengthOf, nor for a monster drawn by oneOf";
            if (!a.Shields && a.LifeBackPercent == 0 && a.DefencePercent == 0 && a.DamagePercent == 0 && a is { LifeBackSooner: 0, LifeBackPlus: 0, StrengthOf: 0 }) return "a boss aid that does nothing";
            if (a.StrengthOf != 0 && BossAids!.Any(o => o is { StrengthOf: not 0 } && o.StrengthOf != a.StrengthOf)) return "the strengthOf of a phase's aids is one number";
            if (a.StrengthOf != 0 && BossAids!.Count(o => o is { StrengthOf: not 0 } && o.Monster == a.Monster) > 1) return "one aid with strengthOf for a monster";
        }

        return null;
    }

    private string? WhyLifeBack()
    {
        var lines = LifeBack ?? [];
        if (lines.Count > 8) return "at most 8 lines of lifeBack";
        var put = (Spawn ?? []).Concat(Waves?.Spawn ?? []).ToList();
        foreach (var line in lines)
        {
            if (line is null || line.Percent is < 1 or > 100 || line.Every is < 1 or > 600) return "a lifeBack line has percent 1 to 100 and every 1 to 600";
            if (line.Monster == 0 || (line.Monster != Until.Vnum && !put.Any(s => s.Kinds.Contains(line.Monster) || s.Group != 0)))
                return "a lifeBack line names a monster that the phase puts";
        }

        if (lines.Select(l => l.Monster).Distinct().Count() != lines.Count) return "one lifeBack line for each monster";
        var changed = (BossAids ?? []).Any(a => a.LifeBackSooner != 0 || a.LifeBackPlus != 0) || (Boss?.Bands ?? []).Any(b => b.LifeBackPlus != 0);
        return changed && !lines.Any(l => l.Monster == Until.Vnum) ? "lifeBackSooner and lifeBackPlus change the lifeBack line of the boss: there is none" : null;
    }

    /// <summary>A rest phase puts nothing and ends by its NPC or its pause, so it may hold nothing else</summary>
    private string? WhyRest(PhaseGoOn goOn)
    {
        if (goOn.X < 0 || goOn.Y < 0 || goOn.MinLevel is < 0 or > 250) return "goOn needs a place that is not negative and a minLevel of 0 to 250";
        if (goOn.Takes is { } takes && (takes.Why() ?? (takes.LeaderOnly ? "it is taken from each: leave from out" : null)) is { } takesWhy) return $"goOn.takes: {takesWhy}";
        if ((goOn.Npc == 0) != (Smiths is not null)) return "goOn needs an npc, or smiths one of whom stands there: not both";
        if (Smiths is { } s && (s.DrawnFrom is not { Count: >= 1 and <= 10 } || s.DrawnFrom.Any(w => w is null || w.Npc == 0 || w.Takes is not ("weapon" or "armor" or "jewel"))))
            return "smiths.drawnFrom is 1 to 10, each an npc and what he takes: weapon, armor or jewel";
        if (Smiths is { TriesEach: < 1 or > 10 } or { ChancePlus: < 0 or > 100 }) return "smiths.triesEach is 1 to 10 and chancePlus 0 to 100";
        if (goOn.NoClock != (RestSeconds == 0)) return goOn.NoClock ? "goOn.noClock takes no restSeconds" : "a phase with goOn needs restSeconds, the longest wait, or goOn.noClock";
        // what spawn puts is only there: it is no end of the rest, and it is put once
        if ((Spawn ?? []).Any(s => s.BackAfterSeconds is not null)) return "a phase with goOn has no backAfterSeconds";
        return Waves is null && TrueOne is null && Until is null && LimitSeconds is null && Thresholds is null && Objects is null && Keys is null && BossAids is null && Boss is null && LifeBack is null
            ? null
            : "a phase with goOn is a rest: no waves, trueOne, until, limitSeconds, thresholds, objects, keys, bossAids, boss or lifeBack";
    }

    private string? WhyKeys()
    {
        if (MostInBag is < 1 or > 45) return "mostInBag is 1 to 45";
        var objects = Objects ?? [];
        var keys = Keys ?? [];
        if (objects.Count > 45 || objects.Any(o => o is null || o.Npc == 0 || o.X < 0 || o.Y < 0)) return "an object needs an npc and a place that is not negative, and there are at most 45";
        if (keys.Count > 10) return "at most 10 keys";
        foreach (var k in keys)
        {
            if (k is null || k.Item == 0 || k.From is not { Length: > 0 } || k.From.Contains(0u)) return "a key needs an item and the monsters it falls from";
            if (k.EveryKills is not { Length: 2 } || k.EveryKills[0] < 1 || k.EveryKills[0] > k.EveryKills[1] || k.EveryKills[1] > 500) return "everyKills is [min, max], 1 to 500";
            if ((k.OpensInto == 0) != (k.EveryOpened is null)) return "opensInto and everyOpened go together";
            if (k.EveryOpened is { } opened && (opened.Length != 2 || opened[0] < 1 || opened[0] > opened[1] || opened[1] > 20)) return "everyOpened is [min, max], 1 to 20";
            if (k.False && k.OpensInto != 0) return "a false key opens nothing";
        }

        if (keys.Select(k => k.Item).Distinct().Count() != keys.Count) return "two keys have the same item";
        if (keys.Any(k => k.OpensInto != 0 && keys.Any(o => o.Item == k.OpensInto))) return "opensInto names an item that falls by itself";
        if (Until.Used is not { } used)
            return objects.Count > 0 ? "objects need until {\"used\":{\"item\":...,\"on\":npc}}" : null;
        if (keys.Any(k => k.False && k.Item == used.Item)) return "until used names a false key";
        if (!keys.Any(k => (k.Item == used.Item && k.OpensInto == 0) || k.OpensInto == used.Item)) return "until used names an item that no key of the phase gives";
        if (used.On == 0) return objects.Count > 0 ? "objects need until used with on" : null;
        return objects.Any(o => o.Npc == used.On) ? null : "until used on an npc that no object of the phase is";
    }
}

/// <summary>
/// What a monster of <c>spawn</c> does for the boss, once for each one standing, or with <c>fallen</c> for each one that is not (docs/design/dungeons/dungeon-pieces.md, P15)
/// </summary>
/// <param name="Shields">While one stands a blow does nothing to the boss</param>
/// <param name="LifeBackPercent">Of his whole life, given back every 5 seconds</param>
/// <param name="DefencePercent">He takes this much less damage (below zero: more)</param>
/// <param name="DamagePercent">His blows do this much more</param>
internal sealed record PhaseBossAid(uint Monster, bool Fallen = false, bool Shields = false, int LifeBackPercent = 0, int DefencePercent = 0, int DamagePercent = 0,
    int LifeBackSooner = 0, int LifeBackPlus = 0, int StrengthOf = 0);

/// <summary>Each living one of this kind that has been hurt gets <c>Percent</c> of its whole life back every <c>Every</c> seconds (docs/design/dungeons/dungeon-pieces.md, P18)</summary>
internal sealed record PhaseLifeBack(uint Monster, int Percent, int Every);

/// <summary>A rest phase: the NPC at (x, y) asks whether to go on; only who has <c>minLevel</c> may say (0: anybody)</summary>
/// <param name="Takes">Taken from each member who goes up; who has none leaves (docs/design/dungeons/catacomb-pieces.md, M4). Null: nothing is asked</param>
/// <param name="NoClock">The rest has no clock of its own (and no <c>restSeconds</c>): only the NPC, or the end of the copy's time</param>
internal sealed record PhaseGoOn(uint Npc, int X, int Y, int MinLevel = 0, DungeonTakes? Takes = null, bool NoClock = false);

/// <summary>One of <c>drawnFrom</c> stands at the place of <c>goOn</c> and raises a piece of his kind for each member</summary>
/// <param name="ChancePlus">Points on top of the chance of the refine table</param>
/// <param name="Materials">False: the materials of the table are not asked</param>
/// <param name="Yang">False: the yang of the table is not asked</param>
internal sealed record PhaseSmiths(IReadOnlyList<PhaseSmith>? DrawnFrom, int TriesEach = 1, int ChancePlus = 0, bool Materials = true, bool Yang = true);

/// <param name="Takes">weapon, armor (body, helmet, shield) or jewel (every other piece that is worn)</param>
internal sealed record PhaseSmith(uint Npc, string? Takes);

/// <summary>An NPC of the copy that takes keys (a seal), at (x, y)</summary>
internal sealed record PhaseObject(uint Npc, int X, int Y);

/// <summary>A one-way door at X and Y (docs/design/dungeons/catacomb-pieces.md, M6): <c>To</c> has its other end in each layout</summary>
internal sealed record PhaseDoor(int X, int Y, IReadOnlyList<DungeonPoint> To);

/// <summary>A key: an item that falls from the monsters of <c>from</c>, after a number of their kills drawn between the two of <c>everyKills</c></summary>
/// <param name="False">Lost when it is dragged onto an object</param>
/// <param name="OpensInto">Used with a right click it turns into this item at the one drawn between the two of <c>everyOpened</c>; the others are empty</param>
internal sealed record PhaseKey(uint Item, uint[]? From, int[]? EveryKills, bool False = false, uint OpensInto = 0, int[]? EveryOpened = null);

/// <summary><c>{"used":{"item":1,"on":101}}</c>: every object of that NPC has taken one; with no <c>on</c>, the item is used with a right click</summary>
internal sealed record PhaseUsed(uint Item, uint On = 0);

/// <summary>When the boss is hurt below <c>belowPercent</c> of its life, once: a group of group.txt, or <c>count</c> monsters, appear where it stands</summary>
internal sealed record PhaseThreshold(int BelowPercent, uint Group = 0, uint Monster = 0, int Count = 1, TextPair? Say = null);

internal sealed record DungeonPoint(int X, int Y);

/// <summary>The true one among false ones: the same monster at every place, and only the server knows which one ends the phase</summary>
/// <param name="FalseGoesAtPercent">A false one that has lost this much of its life goes away, and the false ones leave no loot and no experience. Null: they fall as any monster</param>
internal sealed record PhaseTrueOne(uint Monster, IReadOnlyList<DungeonPoint>? Places, TextPair? SayFalse = null, int? FalseGoesAtPercent = null);

/// <summary>A monster (<c>monster</c>) or a group of group.txt (<c>group</c>: its leader and members), <c>count</c> times, near (x, y)</summary>
/// <param name="BackAfterSeconds">The line comes back this long after the last monster it put has fallen (lines of <c>spawn</c> only). Null: it is put once</param>
/// <param name="Closes">Two places: the line a player does not cross while this monster, which does not move, lives. Null: no gate</param>
/// <param name="LifePerMemberPercent">The life of what it puts grows with the party: this many percent of the monster's life for each member after the first (the cave of three uses 60), by who is in at the start of the floor. 0: not at all</param>
/// <param name="Places">The line stands at one of these, drawn when the phase begins (its own x and y are not read). Null: at x and y</param>
internal sealed record PhaseSpawn(uint Monster, int X, int Y, int Count = 1, uint Group = 0, int LifePerMemberPercent = 0, int? BackAfterSeconds = null, IReadOnlyList<uint>? OneOf = null,
    IReadOnlyList<DungeonPoint>? Closes = null, IReadOnlyList<DungeonPoint>? Places = null)
{
    /// <summary>The monsters a line without a group may put: <c>monster</c>, or those <c>oneOf</c> is drawn from</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<uint> Kinds => OneOf ?? [Monster];
}

/// <summary>More monsters every <c>everySeconds</c>; <c>drops</c> true lets them leave what they carry (not by default: a wave that never ends is a farm)</summary>
/// <param name="Around">The boss the phase ends by: the waves begin when he is first hurt, come next to him (their own x and y are not read) and end with him. 0: by the clock, at their places</param>
/// <param name="ExperienceFor">Only so many monsters of the waves give their share of experience; those after give none. Null: no limit</param>
internal sealed record PhaseWaves(IReadOnlyList<PhaseSpawn>? Spawn, int EverySeconds, int MaxAlive, bool Drops = false, int ExperiencePercent = PhaseWaves.DefaultExperiencePercent,
    uint Around = 0, int? ExperienceFor = null)
{
    /// <summary>What a monster of a wave or of a call gives, in percent of its experience, by default: a wave that never ends is not the way to level</summary>
    public const int DefaultExperiencePercent = 25;
}

internal sealed record PhaseEnd(JsonElement? Killed = null, int[]? Kills = null, PhaseUsed? Used = null)
{
    public enum EndKind { Bad, All, Vnum, Kills, True, Used, Vnums }

    public EndKind Kind =>
        Used is not null ? (Killed is null && Kills is null && Used.Item != 0 ? EndKind.Used : EndKind.Bad)
        : Kills is { Length: 2 } && Killed is null ? EndKind.Kills
        : Kills is null && Killed is { ValueKind: JsonValueKind.String } k && k.ValueEquals("all") ? EndKind.All
        : Kills is null && Killed is { ValueKind: JsonValueKind.String } word && word.ValueEquals("true") ? EndKind.True
        : Kills is null && Killed is { ValueKind: JsonValueKind.Number } n && n.TryGetUInt32(out var v) && v > 0 ? EndKind.Vnum
        : Kills is null && Killed is { ValueKind: JsonValueKind.Array } list && AreVnums(list) ? EndKind.Vnums
        : EndKind.Bad;

    // loops, not Linq: the kind is asked every tick
    private static bool AreVnums(JsonElement list)
    {
        foreach (var e in list.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Number || !e.TryGetUInt32(out var vnum) || vnum == 0) return false;
        }

        return list.GetArrayLength() > 0;
    }

    /// <summary>The vnums of a list in <c>killed</c></summary>
    public IEnumerable<uint> Listed() => Kind == EndKind.Vnums ? Killed!.Value.EnumerateArray().Select(e => e.GetUInt32()) : [];

    /// <summary>The phase ends by the death of monsters of this vnum, alone or in a list</summary>
    public bool Names(uint vnum) => vnum != 0 && (Vnum == vnum || Listed().Contains(vnum));

    public uint Vnum => Killed is { ValueKind: JsonValueKind.Number } n && n.TryGetUInt32(out var v) ? v : 0;
}

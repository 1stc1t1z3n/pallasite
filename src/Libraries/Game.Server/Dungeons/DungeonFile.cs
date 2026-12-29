using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.Networking;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Pallasite.Game.Content;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// A dungeon, as <c>dungeons/&lt;id&gt;.json</c> says it (docs/design/instances.md section 5). This step knows the way in, the way out and the
/// longest life of the copy; the phases come with DG-05. Coordinates are those of <c>/goto</c>: units of 100 from the corner of the map.
/// </summary>
internal sealed record DungeonFile(string Id, string Map, DungeonEntry Entry, DungeonExit Exit, int TimeLimitSeconds, int Deaths = 0,
    int ExperiencePercent = 100, IReadOnlyList<uint>? NoDrops = null, IReadOnlyList<DungeonPhase>? Phases = null, DungeonPrize? Prize = null,
    TextPair? Name = null, TextPair? SayWon = null, TextPair? SayLost = null, int? DeathLossPercent = null, bool Enabled = true, bool RiseOnTheSpot = false, DungeonSharedFloor? SharedFloor = null, bool NoHorses = false,
    IReadOnlyDictionary<string, uint>? Rises = null, int? WonSeconds = null, int? MonstersAtOnce = null, int? AbsentSeconds = null)
{
    public const int MaxPhases = 30;
    public const int MaxMonstersAtOnce = 60; // by default: Game:Dungeons:MaxMonstersAtOnce
    public const int MaxMonstersAtOnceLimit = 1500;
    public const int MaxRestSeconds = 600;
    public const int MaxRises = 50;

    /// <summary><c>rises</c> by number (docs/design/catacomb-pieces.md, M1): a monster of a key that dies gets up as the value. A key that is no number is left out: the check refuses it</summary>
    public Dictionary<uint, uint> RisesByVnum() =>
        (Rises ?? new Dictionary<string, uint>()).Where(r => uint.TryParse(r.Key, out _)).ToDictionary(r => uint.Parse(r.Key, System.Globalization.CultureInfo.InvariantCulture), r => r.Value);

    /// <summary>The phases, empty when the file has none (a dungeon of one open room: it ends by the clock)</summary>
    public IReadOnlyList<DungeonPhase> PhaseList => Phases ?? [];

    /// <summary>The map where the guard stands and the party gathers: <c>entry.map</c>, else the map that is copied</summary>
    public string GuardMap => Entry.Map ?? Map;

    /// <summary>The name the party reads when it is asked to go in and in the finder's chat, in the language of each; the id made readable when the file has none</summary>
    public string NameIn(Language language) => Name?.For(language) ?? Readable(Id);

    /// <summary>An id as a player can read it: <c>monkeys_easy</c> is "Monkeys easy"; never the raw id</summary>
    internal static string Readable(string id)
    {
        var text = id.Replace('_', ' ').Replace('-', ' ').Trim();
        return text.Length == 0 ? id : char.ToUpperInvariant(text[0]) + text[1..];
    }

    /// <summary>The name stands in the question to the party: a short one</summary>
    public const int NameMaxLength = 40;

    public const int MaxTimeLimitSeconds = 6 * 3600;

    /// <summary>The seconds before the end at which the players are told (and a half of the whole, when the whole is shorter)</summary>
    public const int WarnSeconds = 60;

    private static readonly Regex IdPattern = new("^[a-z0-9_.]{1,28}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Reads and checks one file and adds every fault to <paramref name="report"/> (<see cref="ContentReport"/>: the JSON of <c>--check-dungeons</c>). Null when
    /// the file cannot be used; a file with <c>enabled: false</c> is checked in full all the same (its prize and its exit are still used), and the caller keeps it off
    /// </summary>
    public static DungeonFile? Read(string fileName, string json, DungeonLimits limits, ContentReport report)
    {
        var node = ContentFiles.Parse(fileName, json, report);
        if (node is null) return null;
        var before = report.Faults.Count;
        ContentShape.Strip(node, typeof(DungeonFile), fileName, report);
        DungeonFile? file;
        try
        {
            file = node.Deserialize<DungeonFile>(Options);
        }
        catch (JsonException e)
        {
            report.Error(fileName, Pointer(e.Path), ContentCodes.BadValue, "a value is of the wrong kind or missing");
            return null;
        }

        if (file is null)
        {
            report.Error(fileName, "", ContentCodes.MissingField, "the file is empty");
            return null;
        }

        file.Check(fileName, limits, report);
        return report.Faults.Count > before && report.Of(fileName).Any(f => f.Severity == ContentFault.Error) ? null : file;
    }

    private static string Pointer(string? path) => (path ?? "$").Replace("$", "", StringComparison.Ordinal).Replace('.', '/').Replace("[", "/", StringComparison.Ordinal).Replace("]", "", StringComparison.Ordinal);

    /// <summary>For the tests and the callers that want the first fault as an exception: the whole file is read and the first error stops it (<see cref="FatalLoadException"/>)</summary>
    public static DungeonFile Parse(string fileName, string json)
    {
        var report = new ContentReport();
        var file = Read(fileName, json, new DungeonLimits(), report);
        if (report.Faults.FirstOrDefault(f => f.Severity == ContentFault.Error) is { } fault)
            throw new FatalLoadException($"dungeons/{fileName}{(fault.Pointer.Length > 0 ? " " + fault.Pointer : "")}: {fault.Message}");
        return file ?? throw new FatalLoadException($"dungeons/{fileName}: the file is empty");
    }

    private void Check(string fileName, DungeonLimits limits, ContentReport report)
    {
        void Fail(string pointer, string why, string code = ContentCodes.BadValue) => report.Error(fileName, pointer, code, why);
        if (Id is null || !IdPattern.IsMatch(Id)) Fail("/id", "id is lower case letters, digits, _ or ., up to 28 characters");
        if (string.IsNullOrWhiteSpace(Map)) Fail("/map", "map is missing", ContentCodes.MissingField);
        if (Entry is null) Fail("/entry", "entry is missing", ContentCodes.MissingField);
        if (Exit is null) Fail("/exit", "exit is missing", ContentCodes.MissingField);
        if (Exit is not null && string.IsNullOrWhiteSpace(Exit.Map)) Fail("/exit/map", "exit.map is missing", ContentCodes.MissingField);
        if (Entry is not null)
        {
            if (Entry.Map is { } guardMap && string.IsNullOrWhiteSpace(guardMap)) Fail("/entry/map", "entry.map is empty: leave it out to stand on map");
            if (Entry.Npc == 0) Fail("/entry/npc", "entry.npc is the vnum of the guard");
            if (Entry.MinLevel is < 1 or > 250 || Entry.MaxLevel is < 1 or > 250 || Entry.MinLevel > Entry.MaxLevel)
                Fail("/entry", "entry.minLevel and maxLevel are 1 to 250, the first not above the second");
            if (Entry.MinPlayers is < 1 or > 8 || Entry.MaxPlayers is < 1 or > 8 || Entry.MinPlayers > Entry.MaxPlayers)
                Fail("/entry", "entry.minPlayers and maxPlayers are 1 to 8, the first not above the second");
            if (Entry.X < 0 || Entry.Y < 0 || (Exit?.X ?? 0) < 0 || (Exit?.Y ?? 0) < 0) Fail("/entry", "a coordinate is not negative");
            if (Entry.Guard is { } at && (at.X < 0 || at.Y < 0)) Fail("/entry/guard", "a coordinate is not negative");
            if (Entry.Takes?.Why() is { } takesWhy) Fail("/entry/takes", $"entry.takes: {takesWhy}");
            if (Entry.Takes is not null && SharedFloor is not null) Fail("/entry/takes", "entry.takes is not for a dungeon with sharedFloor: nobody talks to the guard there");
            if (Entry.NeedsQuest is not null && SharedFloor is { At: null }) Fail("/entry/needsQuest", "entry.needsQuest is not for a dungeon with sharedFloor: nobody talks to the guard there");
            if (Entry.EveryHours is < 1 or > 168) Fail("/entry/everyHours", "entry.everyHours is 1 to 168");
            if (Entry.WaitMinutes is < 1 or > 1440) Fail("/entry/waitMinutes", "entry.waitMinutes is 1 to 1440");
            if (Entry.WaitMinutes is not null && (Entry.EveryHours is not null || SharedFloor is { At: null }))
                Fail("/entry/waitMinutes", "entry.waitMinutes is not for a dungeon with everyHours or sharedFloor");
            if (Entry.EveryHours is not null && SharedFloor is not null) Fail("/entry/everyHours", "entry.everyHours is not for a dungeon with sharedFloor: nobody talks to the guard there");
            if (Entry.EveryHoursFor is not (null or "each" or "leader")) Fail("/entry/everyHoursFor", "entry.everyHoursFor is each or leader");
            if (Entry.EveryHoursFor is not null && Entry.EveryHours is null) Fail("/entry/everyHoursFor", "entry.everyHoursFor needs entry.everyHours");
            if (Entry.ShutSeconds is < 1 or > DungeonEntry.MaxShutSeconds) Fail("/entry/shutSeconds", $"entry.shutSeconds is 1 to {DungeonEntry.MaxShutSeconds}");
            if (Entry.ShutSeconds is not null && SharedFloor is not null) Fail("/entry/shutSeconds", "entry.shutSeconds is not for a dungeon with sharedFloor: nobody talks to the guard there");
        }

        if (SharedFloor?.At is not null && (Entry?.Map is null || string.Equals(Entry.Map, Map, StringComparison.OrdinalIgnoreCase)))
            Fail("/entry/map", "a sharedFloor with at is reached through a guard of another map: entry.map");
        if (SharedFloor?.Why() is { } floorWhy) Fail("/sharedFloor", $"sharedFloor: {floorWhy}");
        if (TimeLimitSeconds is < 10 or > MaxTimeLimitSeconds)
            Fail("/timeLimitSeconds", $"timeLimitSeconds is 10 to {MaxTimeLimitSeconds}: no copy lives for ever");
        if (Id is not null && Id.Length != Id.Trim().Length) Fail("/id", "id has spaces");
        if (AbsentSeconds is < 30 or > 1800) Fail("/absentSeconds", "absentSeconds is 30 to 1800");
        if (WonSeconds is < 1 or > 600) Fail("/wonSeconds", "wonSeconds is 1 to 600");
        // the ceiling is the server's: no file puts more, whatever Game:Dungeons:MaxMonstersAtOnce says
        if (MonstersAtOnce is < 1 or > MaxMonstersAtOnceLimit) Fail("/monstersAtOnce", $"monstersAtOnce is 1 to {MaxMonstersAtOnceLimit}");
        if (Deaths is < 0 or > 50) Fail("/deaths", "deaths is 0 (no limit) to 50 for each character");
        if (ExperiencePercent is < 1 or > 1000) Fail("/experiencePercent", "experiencePercent is 1 to 1000");
        if (DeathLossPercent is < 0 or > 100) Fail("/deathLossPercent", "deathLossPercent is 0 to 100");
        if (Name?.Why(NameMaxLength) is { } nameWhy) Fail("/name", $"name: {nameWhy}");
        if (SayWon?.Why() is { } wonWhy) Fail("/sayWon", $"sayWon: {wonWhy}");
        if (SayLost?.Why() is { } lostWhy) Fail("/sayLost", $"sayLost: {lostWhy}");
        if (Prize?.Why() is { } prizeWhy) Fail("/prize", prizeWhy);
        else if (Prize?.CountsAs is { } countsAs && !IdPattern.IsMatch(countsAs)) Fail("/prize/countsAs", "prize.countsAs is lower case letters, digits, _ or ., up to 28 characters, like an id");
        else if (Prize is not null) limits.Check(Prize, fileName, report);
        if (Prize is not null && PhaseList.Count == 0) Fail("/prize", "a dungeon with a prize has phases: with none nothing ever wins it");
        if (WhyRises() is { } risesWhy) Fail("/rises", $"rises: {risesWhy}");
        if (PhaseList.Count > MaxPhases) Fail("/phases", $"at most {MaxPhases} phases", ContentCodes.OverLimit);
        if ((MonstersAtOnce ?? limits.MaxMonsters) > limits.MaxOfCopies)
            Fail("/monstersAtOnce", $"{MonstersAtOnce ?? limits.MaxMonsters} monsters at once pass Game:Dungeons:MaxMonstersOfCopies ({limits.MaxOfCopies}): no copy could ever open");
        for (var i = 0; i < PhaseList.Count; i++)
        {
            if (PhaseList[i] is not { } phase) { Fail($"/phases/{i}", $"phases[{i}] is empty"); continue; }
            if (phase.Why(MonstersAtOnce ?? limits.MaxMonsters) is { } why) Fail($"/phases/{i}", $"phases[{i}]: {why}");
            else if (phase.GoOn?.MinLevel > Entry?.MaxLevel) Fail($"/phases/{i}", $"phases[{i}]: goOn.minLevel is above entry.maxLevel: nobody could say");
            else if (phase.GoOn is not null && i == PhaseList.Count - 1) Fail($"/phases/{i}", $"phases[{i}]: a rest is not the last phase: there is nowhere to go on to");
        }
    }

    private string? WhyRises()
    {
        if (Rises is null) return null;
        var rises = RisesByVnum();
        if (rises.Count != Rises.Count || rises.Count is < 1 or > MaxRises || rises.ContainsKey(0) || rises.ContainsValue(0))
            return $"1 to {MaxRises} monsters, each the vnum of who falls and of who gets up";
        if (rises.Values.Any(rises.ContainsKey)) return "who gets up does not get up again: a vnum is not on both sides";
        // the end of a phase, the help of a boss and the keys count by vnum: the one that gets up is another
        return PhaseList.Any(p => p is not null && ((p.Until is { } until && rises.Keys.Any(until.Names)) ||
                                                    (p.BossAids ?? []).Any(a => a is not null && rises.ContainsKey(a.Monster)) ||
                                                    (p.Keys ?? []).Any(k => k?.From?.Any(rises.ContainsKey) == true)))
            ? "a phase cannot end by the death of, lean on as a boss aid, or take a key from a monster that gets up"
            : null;
    }
}

/// <summary>
/// The guard and who may pass; X and Y are where they land on <c>map</c>. <c>Map</c> is where the guard stands: the map of the dungeon when not said.
/// <c>Guard</c> is where on that map, for a file that wants only the one there: a click on the same NPC elsewhere is not the dungeon's
/// </summary>
internal sealed record DungeonEntry(uint Npc, int MinLevel, int MaxLevel, int MinPlayers, int MaxPlayers, int X, int Y, string? Map = null, DungeonPoint? Guard = null,
    DungeonTakes? Takes = null, int? EveryHours = null, string? NeedsQuest = null, int? WaitMinutes = null, string? EveryHoursFor = null, int? ShutSeconds = null)
{
    /// <summary>The minutes a character waits for the next entry, by either word; null: none</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int? Wait => WaitMinutes ?? EveryHours * 60;

    public const int MaxShutSeconds = 86_400;

    /// <summary><c>everyHoursFor</c> <c>leader</c>: only who starts is asked about the wait, and only he begins to wait</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool LeaderWaits => EveryHoursFor == "leader";
}

/// <summary>What is taken when the party goes up (docs/design/dungeon-pieces.md, P13): <c>Count</c> of <c>Item</c>, <c>From</c> <c>each</c> member or the <c>leader</c> alone</summary>
internal sealed record DungeonTakes(uint Item, int Count = 1, string From = "each")
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool LeaderOnly => From == "leader";

    public string? Why() =>
        Item == 0 ? "item is the vnum of the item"
        : Count is < 1 or > 200 ? "count is 1 to 200"
        : From is not ("each" or "leader") ? "from is each or leader"
        : null;
}

internal sealed record DungeonExit(string Map, int X, int Y);

/// <summary>
/// A first floor that everybody shares (docs/design/dungeon-pieces.md, P12): the guard's map itself, with a stone at X and Y every
/// <c>EverySeconds</c>. <c>AfterSeconds</c> after it falls, a copy of its own takes up who <c>Goes</c> says: <c>party</c>, the group of whoever
/// broke it (at most <c>entry.maxPlayers</c>), or <c>floor</c>, everybody on the map (at most <c>Most</c>).
/// With <c>At</c> (docs/design/catacomb-pieces.md, M8) the floor is the dungeon's <c>map</c>, where the guard of another map takes one player, and in
/// place of the stone and its clock stands <c>Npc</c>: the party goes up when a member drags <c>Item</c> onto it
/// </summary>
internal sealed record DungeonSharedFloor(int X, int Y, uint Stone = 0, int EverySeconds = 1000, int RetrySeconds = 60, int AfterSeconds = 6,
    string Goes = "party", int Most = 0, DungeonPoint? At = null, uint Npc = 0, uint Item = 0)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool WholeFloor => Goes == "floor";

    public string? Why() =>
        Goes is not ("party" or "floor") ? "goes is party or floor"
        : Goes == "floor" && Most is < 1 or > 32 ? "with goes floor, most is 1 to 32"
        : Goes == "party" && Most != 0 ? "most is for goes floor: a party has entry.maxPlayers"
        : At is null && (Stone == 0 || Npc != 0 || Item != 0) ? "stone is the vnum of the stone; npc and item are for a floor with at"
        : At is not null && (Stone != 0 || Npc == 0 || Item == 0 || Goes != "party" || At.X < 0 || At.Y < 0) ? "with at: npc and item, no stone, goes party, and a place that is not negative"
        : X < 0 || Y < 0 ? "a coordinate is not negative"
        : EverySeconds is < 10 or > 86_400 ? "everySeconds is 10 to 86400"
        : RetrySeconds < 1 || RetrySeconds > EverySeconds ? "retrySeconds is 1 to everySeconds"
        : AfterSeconds is < 0 or > 60 ? "afterSeconds is 0 to 60" : null;
}

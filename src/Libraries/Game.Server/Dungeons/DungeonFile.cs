using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.Networking;
using System.Collections.Immutable;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// A dungeon, as <c>dungeons/&lt;id&gt;.json</c> says it (docs/design/instances.md section 5). This step knows the way in, the way out and the
/// longest life of the copy; the phases come with DG-05. Coordinates are those of <c>/goto</c>: units of 100 from the corner of the map.
/// </summary>
internal sealed record DungeonFile(string Id, string Map, DungeonEntry Entry, DungeonExit Exit, int TimeLimitSeconds, int Deaths = 0,
    int ExperiencePercent = 100, IReadOnlyList<uint>? NoDrops = null, IReadOnlyList<DungeonPhase>? Phases = null, DungeonPrize? Prize = null,
    DungeonText? Name = null, DungeonText? SayWon = null, DungeonText? SayLost = null, int? DeathLossPercent = null)
{
    public const int MaxPhases = 30;
    public const int MaxMonstersAtOnce = 60;
    public const int MaxRestSeconds = 600;

    /// <summary>The phases, empty when the file has none (a dungeon of one open room: it ends by the clock)</summary>
    public IReadOnlyList<DungeonPhase> PhaseList => Phases ?? [];

    /// <summary>The map where the guard stands and the party gathers: <c>entry.map</c>, else the map that is copied</summary>
    public string GuardMap => Entry.Map ?? Map;

    /// <summary>The name the party reads when it is asked to go in, in the language of each; the id when the file has none</summary>
    public string NameIn(Language language) => Name?.For(language) ?? Id;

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

    /// <summary>Reads and checks one file. Anything that is wrong stops the start (<see cref="FatalLoadException"/>), with the file, the line and the reason</summary>
    public static DungeonFile Parse(string fileName, string json)
    {
        DungeonFile? file;
        try
        {
            file = JsonSerializer.Deserialize<DungeonFile>(json, Options);
        }
        catch (JsonException e)
        {
            var line = e.LineNumber is { } n ? $" line {n + 1}" : "";
            throw new FatalLoadException($"dungeons/{fileName}{line}: {e.Message}");
        }

        if (file is null) throw new FatalLoadException($"dungeons/{fileName}: the file is empty");
        return file.Check(fileName);
    }

    private DungeonFile Check(string fileName)
    {
        void Fail(string why) => throw new FatalLoadException($"dungeons/{fileName}: {why}");
        if (Id is null || !IdPattern.IsMatch(Id)) Fail("id is lower case letters, digits, _ or ., up to 28 characters");
        if (string.IsNullOrWhiteSpace(Map)) Fail("map is missing");
        if (Entry is null) Fail("entry is missing");
        if (Exit is null) Fail("exit is missing");
        if (string.IsNullOrWhiteSpace(Exit!.Map)) Fail("exit.map is missing");
        if (Entry!.Map is { } guardMap && string.IsNullOrWhiteSpace(guardMap)) Fail("entry.map is empty: leave it out to stand on map");
        if (Entry.Npc == 0) Fail("entry.npc is the vnum of the guard");
        if (Entry.MinLevel is < 1 or > 250 || Entry.MaxLevel is < 1 or > 250 || Entry.MinLevel > Entry.MaxLevel)
            Fail("entry.minLevel and maxLevel are 1 to 250, the first not above the second");
        if (Entry.MinPlayers is < 1 or > 8 || Entry.MaxPlayers is < 1 or > 8 || Entry.MinPlayers > Entry.MaxPlayers)
            Fail("entry.minPlayers and maxPlayers are 1 to 8, the first not above the second");
        if (Entry.X < 0 || Entry.Y < 0 || Exit.X < 0 || Exit.Y < 0) Fail("a coordinate is not negative");
        if (TimeLimitSeconds is < 10 or > MaxTimeLimitSeconds)
            Fail($"timeLimitSeconds is 10 to {MaxTimeLimitSeconds}: no copy lives for ever");
        if (Id!.Length != Id.Trim().Length) Fail("id has spaces");
        if (Deaths is < 0 or > 50) Fail("deaths is 0 (no limit) to 50 for each character");
        if (ExperiencePercent is < 1 or > 1000) Fail("experiencePercent is 1 to 1000");
        if (DeathLossPercent is < 0 or > 100) Fail("deathLossPercent is 0 to 100");
        if (Name?.Why(NameMaxLength) is { } nameWhy) Fail($"name: {nameWhy}");
        if (SayWon?.Why() is { } wonWhy) Fail($"sayWon: {wonWhy}");
        if (SayLost?.Why() is { } lostWhy) Fail($"sayLost: {lostWhy}");
        if (Prize?.Why() is { } prizeWhy) Fail(prizeWhy);
        if (Prize is not null && PhaseList.Count == 0) Fail("a dungeon with a prize has phases: with none nothing ever wins it");
        if (PhaseList.Count > MaxPhases) Fail($"at most {MaxPhases} phases");
        for (var i = 0; i < PhaseList.Count; i++)
        {
            if (PhaseList[i] is not { } phase) { Fail($"phases[{i}] is empty"); continue; }
            if (phase.Why() is { } why) Fail($"phases[{i}]: {why}");
        }

        return this;
    }
}

/// <summary>
/// A line the players read, in both languages of the game (both are required). It is sent as an announcement: at most <see cref="MaxLength"/>
/// characters, which a chat packet of the client takes whole, and no braces or control characters (the text is not a template)
/// </summary>
internal sealed record DungeonText(string Pt, string En)
{
    public const int MaxLength = ChatOutcoming.MaxMessageLength;

    public string For(Language language) => language == Language.En ? En : Pt;

    public string? Why(int maxLength = MaxLength)
    {
        foreach (var (name, text) in new[] { ("pt", Pt), ("en", En) })
        {
            if (string.IsNullOrWhiteSpace(text)) return $"{name} is missing: every line is in both languages";
            if (text.Length > maxLength) return $"{name} has {text.Length} characters, at most {maxLength}";
            if (text.Any(c => char.IsControl(c) || c is '{' or '}')) return $"{name} has a control character or a brace";
            if (SerializerExtensions.FirstUnwritable(text) is var bad and >= 0) return $"{name} has '{text[bad]}' at {bad}, which the chat of the client (Windows-1252) cannot write";
        }

        return null;
    }
}

/// <summary>The guard and who may pass; X and Y are where they land on <c>map</c>. <c>Map</c> is where the guard stands: the map of the dungeon when not said</summary>
internal sealed record DungeonEntry(uint Npc, int MinLevel, int MaxLevel, int MinPlayers, int MaxPlayers, int X, int Y, string? Map = null);

internal sealed record DungeonExit(string Map, int X, int Y);

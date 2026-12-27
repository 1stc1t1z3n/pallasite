using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pallasite.Game.KingdomWar;

/// <summary>A point of a map, in meters from its corner</summary>
internal sealed record WarSpot(int X = -1, int Y = -1); // one left out is refused, as out of range

/// <summary>A monster (or the person of <c>seal</c>) and where it stands</summary>
internal sealed record WarNpc(uint Npc, int X = -1, int Y = -1);

/// <summary><see cref="Count"/> monsters of one kind at a point</summary>
internal sealed record WarSpawn(uint Monster, int X = -1, int Y = -1, int Count = 1);

/// <summary>The access ground of one kingdom</summary>
internal sealed record AccessGround(string? Map, WarSpot? Entry, IReadOnlyList<WarSpawn?>? Monsters, WarSpawn? Boss, WarNpc? Seal);

internal sealed record KingdomSpots<T>(T? Shinsoo, T? Chunjo, T? Jinno) where T : class;

internal sealed record HolyLand(string? Map, KingdomSpots<WarSpot>? Start, IReadOnlyList<WarSpawn?>? Monsters, int RespawnSeconds, WarSpawn? Boss);

/// <summary><c>kingdom-war.json</c>, the operator's grounds</summary>
internal sealed record KingdomWarFile(uint Npc, uint KeyItem, KingdomSpots<AccessGround>? Access, HolyLand? HolyLand)
{
    /// <summary>The most monsters one ground may be given</summary>
    internal const int MostMonsters = 1000;

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>The access grounds with the name of their kingdom</summary>
    internal IEnumerable<(string Name, AccessGround? Ground)> Grounds =>
        [("access.shinsoo", Access?.Shinsoo), ("access.chunjo", Access?.Chunjo), ("access.jinno", Access?.Jinno)];

    /// <summary>The file, checked for what it says by itself (the realm is checked by the service); false and the mistake otherwise</summary>
    internal static bool TryParse(string text, out KingdomWarFile? file, out string error)
    {
        try
        {
            file = JsonSerializer.Deserialize<KingdomWarFile>(text, Options);
        }
        catch (JsonException e)
        {
            file = null;
            error = e.Message;
            return false;
        }

        error = file?.Why() ?? (file is null ? "it is empty" : "");
        return error.Length == 0;
    }

    private string? Why()
    {
        if (Npc == 0) return "npc, the Battle Administrator, is missing";
        if (KeyItem == 0) return "keyItem is missing";
        foreach (var (name, ground) in Grounds)
        {
            if (ground is null) return $"{name} is missing";
            if (string.IsNullOrWhiteSpace(ground.Map)) return $"{name}.map is missing";
            if (Spot($"{name}.entry", ground.Entry?.X, ground.Entry?.Y) is { } entry) return entry;
            if (ground.Monsters is not null && Spawns($"{name}.monsters", ground.Monsters) is { } monsters) return monsters; // left out: the map's own regen
            if (Spawn($"{name}.boss", ground.Boss) is { } boss) return boss;
            if (ground.Boss!.Count != 1) return $"{name}.boss is one monster: leave count out";
            if (ground.Seal is not { Npc: > 0 } seal) return $"{name}.seal.npc is missing";
            if (Spot($"{name}.seal", seal.X, seal.Y) is { } at) return at;
        }

        if (HolyLand is not { } land) return "holyLand is missing";
        if (string.IsNullOrWhiteSpace(land.Map)) return "holyLand.map is missing";
        if (Spot("holyLand.start.shinsoo", land.Start?.Shinsoo?.X, land.Start?.Shinsoo?.Y) is { } shinsoo) return shinsoo;
        if (Spot("holyLand.start.chunjo", land.Start?.Chunjo?.X, land.Start?.Chunjo?.Y) is { } chunjo) return chunjo;
        if (Spot("holyLand.start.jinno", land.Start?.Jinno?.X, land.Start?.Jinno?.Y) is { } jinno) return jinno;
        if (Spawns("holyLand.monsters", land.Monsters) is { } more) return more;
        if (land.RespawnSeconds is < 1 or > 3600) return "holyLand.respawnSeconds goes from 1 to 3600";
        if (Spawn("holyLand.boss", land.Boss) is { } last) return last;
        return land.Boss!.Count != 1 ? "holyLand.boss is one monster: leave count out" : null;
    }

    private static string? Spot(string name, int? x, int? y) =>
        x is null ? $"{name} is missing" : x is < 0 or > 100_000 || y is < 0 or > 100_000 ? $"{name}: x and y go from 0 to 100000" : null;

    private static string? Spawn(string name, WarSpawn? spawn)
    {
        if (spawn is not { Monster: > 0 }) return $"{name}.monster is missing";
        if (spawn.Count is < 1 or > MostMonsters) return $"{name}.count goes from 1 to {MostMonsters}";
        return Spot(name, spawn.X, spawn.Y);
    }

    private static string? Spawns(string name, IReadOnlyList<WarSpawn?>? spawns)
    {
        if (spawns is not { Count: > 0 }) return $"{name} has no monster";
        for (var i = 0; i < spawns.Count; i++)
        {
            if (Spawn($"{name}[{i}]", spawns[i]) is { } why) return why;
        }

        return spawns.Sum(s => (long)s!.Count) > MostMonsters ? $"{name} has more than {MostMonsters} monsters" : null;
    }
}

using System.Globalization;
using Microsoft.Extensions.Configuration;
using Pallasite.API.Game.Types.Entities;

namespace Pallasite.Game.Extensions;

/// <summary>
/// The settings that have built-in defaults (class stats and the stones of a metin), as an owner may set them: each fault names its key. What is
/// written is read from the configuration itself, because the binder leaves out, without a word, an entry of a list that it cannot read
/// </summary>
internal static class BuiltInSettingsCheck
{
    private const int Classes = 5;

    private static readonly (string Name, uint Least, uint Most)[] JobNumbers =
    [
        ("St", 0, byte.MaxValue), ("Ht", 0, byte.MaxValue), ("Dx", 0, byte.MaxValue), ("Iq", 0, byte.MaxValue),
        ("StartHp", 1, 1_000_000), ("StartSp", 0, 1_000_000), ("HpPerHt", 0, 10_000), ("SpPerIq", 0, 10_000),
        ("HpPerLevelMin", 0, 100_000), ("HpPerLevelMax", 0, 100_000), ("SpPerLevelMin", 0, 100_000), ("SpPerLevelMax", 0, 100_000)
    ];

    public static List<string> Faults(DropOptions drops, IConfiguration? configuration)
    {
        var faults = new List<string>();
        foreach (var job in configuration?.GetSection("job").GetChildren() ?? []) Job(job, faults);
        foreach (var entry in configuration?.GetSection("Game:Drops:MetinStones").GetChildren() ?? []) Written(entry, faults);
        foreach (var stone in configuration?.GetSection("Game:Drops:SpiritStones").GetChildren() ?? [])
            if (Number(stone.Value) is null or 0) faults.Add($"{stone.Path} is an item number");

        // sorted at load: the same monster stands beside itself
        for (var i = 1; i < drops.MetinStones.Count; i++)
            if (drops.MetinStones[i].MonsterProtoId == drops.MetinStones[i - 1].MonsterProtoId)
                faults.Add($"Game:Drops:MetinStones has the monster {drops.MetinStones[i].MonsterProtoId} twice");
        return faults;
    }

    private static void Job(IConfigurationSection job, List<string> faults)
    {
        if (Number(job.Key) is not < Classes)
        {
            faults.Add($"{job.Path}: the classes are job:0 to job:{Classes - 1}");
            return;
        }

        foreach (var (name, least, most) in JobNumbers)
            if (job[name] is { } value && (Number(value) is not { } n || n < least || n > most))
                faults.Add($"{job.Path}:{name} is a whole number from {least} to {most}");
        foreach (var draw in (string[])["HpPerLevel", "SpPerLevel"])
            if (Number(job[draw + "Min"]) > Number(job[draw + "Max"]))
                faults.Add($"{job.Path}:{draw}Min is not above {draw}Max");
        if (job["AttackStatus"] is { } stat && !(Enum.TryParse<EPoint>(stat, true, out var point) && Enum.IsDefined(point)))
            faults.Add($"{job.Path}:AttackStatus is the name of a stat, as ST or DX");
    }

    private static void Written(IConfigurationSection entry, List<string> faults)
    {
        if (Number(entry["MonsterProtoId"]) is null or 0) faults.Add($"{entry.Path}:MonsterProtoId is a monster number");
        if (Number(entry["DropChance"]) is not <= 100) faults.Add($"{entry.Path}:DropChance is 0 to 100");
        // the draw of the grade is 0 to 100: with less than 100 in all, a roll passes the last grade written
        var chances = entry.GetSection("RankChance").GetChildren().Select(c => Number(c.Value)).ToList();
        if (chances.Count == 0 || chances.Any(c => c is not <= 100) || chances.Sum(c => (long)(c ?? 0)) < 100)
            faults.Add($"{entry.Path}:RankChance is the chance of each grade from +0, each 0 to 100 and at least 100 in all");
    }

    private static uint? Number(string? text) => uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
}

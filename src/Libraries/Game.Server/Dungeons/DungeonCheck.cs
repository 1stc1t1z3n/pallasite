using Microsoft.Extensions.Configuration;
using System.Text.Json;
using Pallasite.Game.Content;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// The dungeons of a set of files, read the way the server reads them at the start and <c>--check-dungeons</c> does: every fault of every file goes to
/// the report, a file with faults is left out, <c>enabled: false</c> leaves one out in silence, and a second file with the id or the guard of another
/// is the one that is left out (the fault names both).
/// </summary>
internal static class DungeonCheck
{
    public const int MaxBytes = 128 * 1024;

    /// <summary>The files that are right, by name, those with <c>enabled: false</c> too (they are checked in full; the manager keeps them off)</summary>
    public static List<(string Name, DungeonFile File)> Run(IEnumerable<(string Name, byte[] Bytes)> files, DungeonLimits limits, ContentReport report)
    {
        var good = new List<(string Name, DungeonFile File)>();
        foreach (var (name, bytes) in files)
        {
            var text = ContentFiles.Decode(name, bytes, report);
            if (text is null) continue;
            var file = DungeonFile.Read(name, text, limits, report);
            if (file is null) continue;

            // the name is what players read in the party's question and in the search: without it they read the id made readable
            if (file.Name is null)
                report.Warn(name, "/name", ContentCodes.MissingField, $"name is missing: players will read \"{file.NameIn(Pallasite.API.Language.En)}\", made from the id; give the name in pt and en");

            for (var i = 0; i < file.PhaseList.Count; i++)
            {
                if (file.PhaseList[i].Smiths is { Materials: false, Yang: false })
                    report.Warn(name, $"/phases/{i}/smiths", ContentCodes.BadValue, $"phases[{i}]: with materials and yang both off the smith raises a piece for nothing");
            }

            if (good.FirstOrDefault(g => g.File.Id == file.Id) is { File: not null } sameId)
            {
                report.Error(name, "/id", ContentCodes.DuplicateId, $"the id {file.Id} is in {sameId.Name} already: this file is left out");
                continue;
            }

            if (good.FirstOrDefault(g => g.File.Entry.Npc == file.Entry.Npc) is { File: not null } sameGuard)
            {
                report.Error(name, "/entry/npc", ContentCodes.DuplicateId, $"the guard {file.Entry.Npc} is the guard of {sameGuard.File.Id} in {sameGuard.Name} already: this file is left out");
                continue;
            }

            good.Add((name, file));
        }

        // the files that share the count of the day's prizes ask the same number of prizes a day: else the count would mean two things
        var perDay = new Dictionary<string, (string Name, int PerDay)>(StringComparer.Ordinal);
        foreach (var (name, file) in good.ToList())
        {
            if (file.Prize is not { } prize) continue;
            var key = prize.CountKey(file.Id);
            if (!perDay.TryGetValue(key, out var first)) perDay[key] = (name, prize.PerDay);
            else if (first.PerDay != prize.PerDay)
            {
                report.Error(name, "/prize/perDay", ContentCodes.OverLimit, $"the prize counts with the one of {first.Name} (\"{key}\"), which gives {first.PerDay} a day, and this one {prize.PerDay}: they must be the same. This file is left out");
                good.RemoveAll(g => g.Name == name);
            }
        }

        return good;
    }

    /// <summary>The faults, one a line, the way <c>--check-dungeons</c> words them, for the exception that stops the start</summary>
    public static string Describe(ContentReport report) =>
        $"dungeons: {report.Faults.Count(f => f.Severity == ContentFault.Error)} fault(s) (run --check-dungeons <folder> to see them as JSON):\n  " +
        string.Join("\n  ", report.Faults.Where(f => f.Severity == ContentFault.Error).Select(f => $"{f.File}{(f.Pointer.Length > 0 ? " " + f.Pointer : "")}: {f.Message}"));
}

/// <summary><c>Pallasite.Game --check-dungeons &lt;file|folder&gt;</c>: the faults as JSON, exit code 1 on an error, without starting the server</summary>
public static class ContentCommands
{
    private static readonly JsonSerializerOptions LimitOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Null when <paramref name="args"/> is not a check; else the exit code, with the JSON written to <paramref name="output"/></summary>
    public static int? TryRun(string[] args, TextWriter? output = null, TextWriter? info = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        // the limits are the realm's: --settings <file> (default appsettings.json beside the program or in the folder it runs from), section Game:Dungeons:Limits
        // a start is not a check: its settings, faults and all, are the server's to read
        if (Array.IndexOf(args, "--check-dungeons") < 0) return null;
        var limits = new DungeonLimits();
        var at = Array.IndexOf(args, "--settings");
        var settings = at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
        settings ??= new[] { "appsettings.json", Path.Combine(AppContext.BaseDirectory, "appsettings.json") }.FirstOrDefault(File.Exists);
        if (at >= 0 && (settings is null || !File.Exists(settings)))
        {
            var missing = new ContentReport();
            missing.Error(settings is null ? "" : Path.GetFileName(settings), "", ContentCodes.FileUnreadable, "--settings needs a settings file that exists");
            (output ?? Console.Out).WriteLine(missing.ToJson());
            return missing.ExitCode;
        }

        if (Array.IndexOf(args, "--check-dungeons") >= 0) (info ?? Console.Error).WriteLine(settings is not null && File.Exists(settings) ? $"limits: from {Path.GetFullPath(settings)} (Game:Dungeons:Limits)" : "limits: built-in (no settings file)");
        if (settings is not null && File.Exists(settings))
        {
            try
            {
                // as the server reads them: appsettings.local.json beside the file wins
                var read = new ConfigurationBuilder().AddJsonFile(Path.GetFullPath(settings)).AddJsonFile(LocalSettings.Beside(settings), optional: true).Build();
                var dungeons = read.GetSection("Game:Dungeons");
                dungeons.GetSection("Limits").Bind(limits);
                if (int.TryParse(dungeons["MaxMonstersAtOnce"], out var n) && n is >= 1 and <= DungeonFile.MaxMonstersAtOnceLimit) limits.MaxMonsters = n;
                if (int.TryParse(dungeons["MaxMonstersOfCopies"], out var m) && m >= 1) limits.MaxOfCopies = m;
            }
            catch (Exception e) when (e is InvalidDataException or InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                var report = new ContentReport();
                report.Error(Path.GetFileName(settings), "", ContentCodes.FileUnreadable, "the settings file cannot be read");
                (output ?? Console.Out).WriteLine(report.ToJson());
                return report.ExitCode;
            }
        }

        if (Array.IndexOf(args, "--check-dungeons") >= 0) (info ?? Console.Error).WriteLine($"limits used: {JsonSerializer.Serialize(limits, LimitOptions)} and the built-in never-given items {string.Join(", ", DungeonLimits.NeverGiven.Order())}");
        return ContentCommand.Run(args, "--check-dungeons", ".json", DungeonCheck.MaxBytes, (files, report) => DungeonCheck.Run(files, limits, report), output);
    }
}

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

    /// <summary>The files that are good and on, by name; <paramref name="off"/> gets the base map of each one that is left out, so nobody walks in by the front door</summary>
    public static List<(string Name, DungeonFile File)> Run(IEnumerable<(string Name, byte[] Bytes)> files, DungeonLimits limits, ContentReport report, ISet<string>? off = null)
    {
        var good = new List<(string Name, DungeonFile File)>();
        foreach (var (name, bytes) in files)
        {
            var text = ContentFiles.Decode(name, bytes, report);
            if (text is null) continue;
            var file = DungeonFile.Read(name, text, limits, report);
            if (file is null)
            {
                if (MapOf(text) is { } broken) off?.Add(broken);
                continue;
            }

            if (!file.Enabled)
            {
                off?.Add(file.Map);
                continue;
            }

            if (good.FirstOrDefault(g => g.File.Id == file.Id) is { File: not null } sameId)
            {
                report.Error(name, "/id", ContentCodes.DuplicateId, $"the id {file.Id} is in {sameId.Name} already: this file is left out");
                off?.Add(file.Map);
                continue;
            }

            if (good.FirstOrDefault(g => g.File.Entry.Npc == file.Entry.Npc) is { File: not null } sameGuard)
            {
                report.Error(name, "/entry/npc", ContentCodes.DuplicateId, $"the guard {file.Entry.Npc} is the guard of {sameGuard.File.Id} in {sameGuard.Name} already: this file is left out");
                off?.Add(file.Map);
                continue;
            }

            good.Add((name, file));
        }

        return good;
    }

    // the map a file that is left out would have copied: it stays closed to walkers
    private static string? MapOf(string text)
    {
        try
        {
            return System.Text.Json.Nodes.JsonNode.Parse(text, null, new System.Text.Json.JsonDocumentOptions { MaxDepth = ContentFiles.MaxDepth, CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true })?["map"]?.GetValue<string>();
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}

/// <summary><c>Pallasite.Game --check-dungeons &lt;file|folder&gt;</c>: the faults as JSON, exit code 1 on an error, without starting the server</summary>
public static class ContentCommands
{
    /// <summary>Null when <paramref name="args"/> is not a check; else the exit code, with the JSON written to <paramref name="output"/></summary>
    public static int? TryRun(string[] args, TextWriter? output = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        var at = Array.IndexOf(args, "--check-dungeons");
        if (at < 0) return null;
        output ??= Console.Out;
        var report = new ContentReport();
        if (at + 1 >= args.Length)
        {
            report.Error("", "", ContentCodes.FileUnreadable, "--check-dungeons needs a file or a folder");
        }
        else
        {
            var path = Path.GetFullPath(args[at + 1]);
            var root = Directory.Exists(path) ? path : Path.GetDirectoryName(path)!;
            var paths = Directory.Exists(path) ? ContentFiles.List(path, ".json", report) : [path];
            var files = new List<(string, byte[])>();
            foreach (var p in paths)
                if (ContentFiles.Read(root, p, DungeonCheck.MaxBytes, report) is { } bytes) files.Add((Path.GetFileName(p), bytes));
            DungeonCheck.Run(files, new DungeonLimits(), report);
        }

        output.WriteLine(report.ToJson());
        return report.ExitCode;
    }
}

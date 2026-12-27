namespace Pallasite.Game.Content;

/// <summary>
/// The shape of every <c>--check-&lt;kind&gt; &lt;file|folder&gt;</c> command: the files are listed (a folder) or taken (one file) from inside their folder
/// the safe way, each kind checks them, and the faults are printed as a JSON array; the exit code is 1 on an error
/// </summary>
internal static class ContentCommand
{
    /// <summary>Null when <paramref name="args"/> does not hold <paramref name="flag"/>; else the exit code. <paramref name="check"/> gets the (name, bytes) of each file.
    /// <paramref name="also"/>: a second extension. <c>--text</c> on the command line gives lines for a person in the place of the JSON</summary>
    public static int? Run(string[] args, string flag, string extension, int maxBytes, Action<IReadOnlyList<(string Name, byte[] Bytes)>, ContentReport> check, TextWriter? output = null, string? also = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(check);
        var at = Array.IndexOf(args, flag);
        if (at < 0) return null;
        output ??= Console.Out;
        var report = new ContentReport();
        if (at + 1 >= args.Length || args[at + 1].StartsWith("--", StringComparison.Ordinal))
        {
            report.Error("", "", ContentCodes.FileUnreadable, $"{flag} needs a file or a folder");
        }
        else
        {
            var path = Path.GetFullPath(args[at + 1]);
            var root = Directory.Exists(path) ? path : Path.GetDirectoryName(path)!;
            IReadOnlyList<string> paths = Directory.Exists(path) ? [.. ContentFiles.List(path, extension, report), .. also is null ? [] : ContentFiles.List(path, also, report)] : [path];
            var files = new List<(string Name, byte[] Bytes)>();
            foreach (var p in paths)
            {
                if (ContentFiles.Read(root, p, maxBytes, report) is { } bytes) files.Add((Path.GetFileName(p), bytes));
            }

            check(files, report);
        }

        if (!args.Contains("--text")) output.WriteLine(report.ToJson());
        else if (report.Faults.Count > 0) output.WriteLine(report.ToText());
        return report.ExitCode;
    }
}

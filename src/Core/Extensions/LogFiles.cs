using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Sinks.File;

namespace Pallasite.Extensions;

/// <summary>
/// A file a day, and another one when it is full: a single file with a size limit stops writing at the limit, and what happens after it is lost. A
/// file goes when its day is older than <see cref="LogFileOptions.KeepDays"/>, because lines can have addresses of players.
/// </summary>
internal static partial class LogFiles
{
    [GeneratedRegex(@"^api\d*-(\d{8})(_\d+)?\.log$")]
    private static partial Regex Name();

    public static LoggerConfiguration AddTo(LoggerConfiguration config, string folder, LogFileOptions options, string template)
    {
        var (name, hold) = Take(folder);
        config.WriteTo.File(Path.Combine(folder, name + "-.log"),
            rollingInterval: RollingInterval.Day,
            fileSizeLimitBytes: Math.Max(1, options.MaxFileMegabytes) * 1024L * 1024,
            rollOnFileSizeLimit: true,
            retainedFileTimeLimit: TimeSpan.FromDays(options.KeepDays),
            // of all the days: a flood of lines fills this and not the disk of the database
            retainedFileCountLimit: Math.Max(1, options.MaxFiles),
            buffered: true,
            flushToDiskInterval: TimeSpan.FromSeconds(1), // a crash loses a second and not a buffer
            hooks: new DeleteOld(folder, options.KeepDays),
            outputTemplate: template);
#pragma warning disable CA2000 // the logger disposes its sinks, this one after the file
        if (hold is not null) config.WriteTo.Sink(new Held(hold));
#pragma warning restore CA2000
        return config;
    }

    /// <summary>
    /// A name for this process alone: <c>api</c>, or <c>api2</c>, <c>api3</c>... when another server already writes in the folder. Two processes in one file
    /// write over each other: Windows does not let the second open it, but on Linux nothing stops it. A file that is held while the process lives says which
    /// names are taken, so they are the same after a restart.
    /// </summary>
    private static (string Name, FileStream? Hold) Take(string folder)
    {
        for (var n = 1; n <= 100; n++)
        {
            var name = n == 1 ? "api" : "api" + n.ToString(CultureInfo.InvariantCulture);
            try
            {
                Directory.CreateDirectory(folder);
                return (name, new FileStream(Path.Combine(folder, name + ".lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
            }
            catch (IOException)
            {
                // taken by a server that is running
            }
            catch (UnauthorizedAccessException)
            {
                break; // nothing can be written here, the log neither: the console has it
            }
        }

        return ("api" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture), null);
    }

    /// <summary>The sink only looks at the files of its own name; those of a server that no longer runs would stay for ever. At the start and once a day.</summary>
    private sealed class DeleteOld(string folder, int keepDays) : FileLifecycleHooks
    {
        public override Stream OnFileOpened(string path, Stream underlyingStream, Encoding encoding)
        {
            var oldest = DateTime.Now.Date.AddDays(-keepDays);
            foreach (var file in new DirectoryInfo(folder).EnumerateFiles("api*.log"))
            {
                // api.log is of the versions that had a single file
                var day = Name().Match(file.Name) is { Success: true } match &&
                          DateTime.TryParseExact(match.Groups[1].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var named) ? named
                    : file.Name == "api.log" ? file.LastWriteTime : (DateTime?)null;
                if (day is null || day >= oldest) continue;
                try
                {
                    file.Delete();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // open somewhere: tomorrow
                }
            }

            return underlyingStream;
        }
    }

    /// <summary>Lets go of the name when the logger is disposed, after the file of the log is closed</summary>
    private sealed class Held(FileStream stream) : ILogEventSink, IDisposable
    {
        public void Emit(LogEvent logEvent)
        {
        }

        public void Dispose() => stream.Dispose();
    }
}

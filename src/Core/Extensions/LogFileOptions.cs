namespace Pallasite.Extensions;

/// <summary>The log files, section <c>LogFiles</c></summary>
public sealed class LogFileOptions
{
    public const string Section = "LogFiles";

    /// <summary>From the working directory, if it is not a full path</summary>
    public string Folder { get; set; } = "logs";

    /// <summary>A file older than this many days is deleted; the lines can have addresses of players, so it is also a promise to them. 0 writes no files</summary>
    public int KeepDays { get; set; } = 30;

    /// <summary>A file that gets to this size goes on in another one</summary>
    public int MaxFileMegabytes { get; set; } = 50;

    /// <summary>The most files there are, whatever their age: when a flood of lines gets there, the oldest go</summary>
    public int MaxFiles { get; set; } = 200;
}

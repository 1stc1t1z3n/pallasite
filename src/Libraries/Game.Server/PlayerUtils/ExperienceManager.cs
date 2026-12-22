using System.Diagnostics;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;

namespace Pallasite.Game.PlayerUtils;

internal sealed class ExperienceManager : IExperienceManager, ILoadable
{
    private readonly ILogger<ExperienceManager> _logger;
    private readonly IFileProvider _fileProvider;
    private readonly List<uint> _experienceTable = new();

    public byte MaxLevel => (byte)_experienceTable.Count;

    public uint GetNeededExperience(byte level)
    {
        Debug.Assert(level > 0);
        return level > MaxLevel ? 0 : _experienceTable[level - 1];
    }

    public ExperienceManager(ILogger<ExperienceManager> logger, IFileProvider fileProvider)
    {
        _logger = logger;
        _fileProvider = fileProvider;
    }

    /// <summary>The name of the table built into the server (<c>Data/exp.csv</c>)</summary>
    internal const string EmbeddedName = "Pallasite.Game.Data.exp.csv";

    /// <summary>
    /// The table of the data folder (<c>exp.csv</c>) if it has one, else the one built into the server, which is our own curve
    /// of 99 levels. The log says which one it is and how many levels it has.
    /// </summary>
    public async Task LoadAsync(CancellationToken token = default)
    {
        var file = _fileProvider.GetFileInfo("exp.csv");
        _experienceTable.Clear();
        if (file.Exists)
        {
            await using var fs = file.CreateReadStream();
            using var reader = new StreamReader(fs);
            if (!await ReadAsync(reader, token).ConfigureAwait(false)) return;
            _logger.LogInformation("Experience table: {Path} (from the data folder), {Levels} levels", file.PhysicalPath, MaxLevel);
            return;
        }

        await using var embedded = typeof(ExperienceManager).Assembly.GetManifestResourceStream(EmbeddedName)
                                   ?? throw new InvalidOperationException("The built-in experience table is missing");
        using var builtIn = new StreamReader(embedded);
        if (!await ReadAsync(builtIn, token).ConfigureAwait(false)) return;
        _logger.LogInformation("Experience table: the one built into the server (no exp.csv in the data folder), {Levels} levels", MaxLevel);
    }

    private async Task<bool> ReadAsync(StreamReader sr, CancellationToken token)
    {
        var i = 0;
        while (await sr.ReadLineAsync(token).ConfigureAwait(false) is { } line)
        {
            if (!uint.TryParse(line, out var experience))
            {
                _logger.LogError("Failed to parse experience table!. Invalid value on line {Line}: {Value}", i + 1, line);
                _experienceTable.Clear();
                return false;
            }

            _experienceTable.Add(experience);
            i++;
        }

        return true;
    }
}

using System.Globalization;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;

namespace Pallasite.Game.Jewellery;

/// <summary>
/// The operator's table of which ore fits which piece, <c>jewellery_ores.txt</c> in the data folder: one ore a line, its item number and then the numbers
/// or ranges of the pieces (<c>50601 14000-14009 16000</c>). No file: no ore fits. Read once at the start.
/// </summary>
internal sealed class JewelleryOres(ILogger<JewelleryOres> logger, IFileProvider files) : ILoadable
{
    private const string FileName = "jewellery_ores.txt";

    private List<(uint Ore, uint From, uint To)> _rows = [];

    internal bool Fits(uint ore, uint piece)
    {
        foreach (var row in _rows)
        {
            if (row.Ore == ore && piece >= row.From && piece <= row.To) return true;
        }

        return false;
    }

    /// <summary>For tests: the table, instead of the data folder's</summary>
    internal void Set(string text) =>
        _rows = TryParse(text, out var rows, out var error) ? rows : throw new FatalLoadException($"{FileName}: {error}");

    public async Task LoadAsync(CancellationToken token = default)
    {
        var info = files.GetFileInfo(FileName);
        if (info is not { Exists: true })
        {
            logger.LogInformation("No {File}: no ore fits any piece of jewellery", FileName);
            return;
        }

        string text;
        try
        {
            await using var stream = info.CreateReadStream();
            using var reader = new StreamReader(stream);
            text = await reader.ReadToEndAsync(token);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new FatalLoadException($"{FileName}: the file cannot be read: {e.Message}");
        }

        Set(text);
    }

    internal static bool TryParse(string text, out List<(uint Ore, uint From, uint To)> rows, out string? error)
    {
        rows = [];
        error = null;
        var number = 0;
        foreach (var line in text.Split('\n'))
        {
            number++;
            var parts = line.Split('#')[0].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            if (parts.Length < 2 || !Number(parts[0], out var ore))
            {
                error = $"line {number}: an ore's item number and then the pieces";
                return false;
            }

            foreach (var part in parts.AsSpan(1))
            {
                var dash = part.IndexOf('-');
                if (!Number(dash < 0 ? part : part[..dash], out var from) || !Number(dash < 0 ? part : part[(dash + 1)..], out var to) || to < from)
                {
                    error = $"line {number}: '{part}' is not an item number or a range";
                    return false;
                }

                rows.Add((ore, from, to));
            }
        }

        return true;
    }

    private static bool Number(string text, out uint value) => uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) && value > 0;
}

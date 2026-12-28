using System.Globalization;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.Jewellery;

/// <summary>
/// The operator's table of which ore fits which piece, <c>jewellery_ores.txt</c> in the data folder: one ore a line, its item number and then the numbers
/// or ranges of the pieces (<c>50601 14000-14009 16000</c>). No file: no ore fits. Read once at the start.
/// </summary>
internal sealed class JewelleryOres(ILogger<JewelleryOres> logger, IFileProvider files) : ILoadable
{
    private const string FileName = "jewellery_ores.txt";

    private List<(uint Ore, uint From, uint To)> _rows = [];

    /// <summary>Every ore of the table</summary>
    internal IEnumerable<uint> NamedItems => _rows.Select(r => r.Ore);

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

    /// <summary>What only the loaded item data can say about the table and the Mining Guide: a line for each thing that is wrong</summary>
    internal List<string> Problems(IItemManager items, SkillsOptions skills)
    {
        var problems = new List<string>();
        foreach (var (ore, from, to) in _rows)
        {
            if (items.GetItem(ore) is not { } gem || !gem.IsType(EItemType.USE) || gem.Subtype != JewelleryRules.UseOre)
            {
                problems.Add($"{FileName}: {ore} is not an ore of the item data (use subtype {JewelleryRules.UseOre})");
            }

            // ponytail: only the first thousand numbers of a range are looked at
            var (found, wrong) = (false, false);
            for (var piece = from; piece <= to && piece - from < 1000; piece++)
            {
                if (items.GetItem(piece) is not { } proto) continue;
                found = true;
                wrong |= !JewelleryRules.Takes(proto);
            }

            if (wrong || !found)
            {
                var range = from == to ? $"{from}" : $"{from}-{to}";
                problems.Add($"{FileName}: {range} (ore {ore}) is not jewellery without a time limit");
            }
        }

        var guide = skills.MiningGuideId;
        if (guide != 0)
        {
            // free: an item the data gives no other job (books are of the plain use kind), and no other book's number
            if (items.GetItem(guide) is not { } book)
            {
                problems.Add($"Game:Skills:MiningGuideId {guide} is not in the item data: there is no Mining Guide");
            }
            else if (!(book.IsType(EItemType.SKILLBOOK) || book.IsType(EItemType.USE) && book.Subtype == 0) ||
                     guide - skills.LeadershipBookStartId < 3 || guide - skills.ComboBookStartId < 3 || guide - skills.LanguageBookStartId < 3 || guide == skills.GenericSkillBookId)
            {
                problems.Add($"Game:Skills:MiningGuideId {guide} is already something else");
            }
        }

        return problems;
    }

    /// <summary>Said once at the start, after the item data is read</summary>
    internal void Validate(IItemManager items, SkillsOptions skills)
    {
        foreach (var problem in Problems(items, skills)) logger.LogWarning("{Problem}", problem);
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

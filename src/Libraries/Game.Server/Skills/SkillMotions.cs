using System.Globalization;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.Skills;

/// <summary>
/// What the server knows about the motion of each skill: the number the move packet of a cast carries (the skill's own plus 25 for each
/// grade) and how long after the use its last hit comes. Read from the optional file <c>skill_motions.csv</c> of the data folder, a realm's
/// own data (see docs/guide/configuration/skill-motions.md for the format). Without it the server knows no lengths: every cast has the
/// generous window of <see cref="SkillsOptions.CastWindowMs"/> and a motion number is not checked against the skills of the player.
/// </summary>
public sealed class SkillMotions(IFileProvider files, ILogger<SkillMotions> logger, IOptions<SkillsOptions> options, ISkillManager? skillManager = null) : ILoadable
{
    /// <summary>The motion numbers the guild's skills (101 to 106) and the horse's (121 to 123) use; below it, the ones of the class skills</summary>
    internal const int FirstSharedMotion = 101;

    /// <summary>The window of a listed skill is never shorter than this (ms)</summary>
    internal const int CastWindowMinMs = 1500;

    /// <summary>What a grade adds to the motion number</summary>
    internal const int GradeStep = 25;

    private readonly SkillsOptions _options = options.Value;
    private Dictionary<(ESkill Skill, int Grade), int> _lastHit = new();
    private Dictionary<int, List<ESkill>> _bySkillNumber = new();
    private HashSet<ESkill> _listed = [];

    /// <summary>The file was read and has rows</summary>
    public bool Loaded => _lastHit.Count > 0;

    public async Task LoadAsync(CancellationToken token = default)
    {
        var file = files.GetFileInfo("skill_motions.csv");
        if (!file.Exists)
        {
            logger.LogInformation("No skill_motions.csv in the data folder: the casts have a window of {Ms} ms and the motion numbers are not checked", _options.CastWindowMs);
            return;
        }

        await using var stream = file.CreateReadStream();
        using var reader = new StreamReader(stream);
        var text = await reader.ReadToEndAsync(token).ConfigureAwait(false);
        Parse(text.Split('\n'), file.PhysicalPath ?? "skill_motions.csv");
        await NameUnlistedAsync(token).ConfigureAwait(false);
    }

    /// <summary>One log line with the class skills of the skill table that the file has no row for: they keep the default window and their motion number is not checked</summary>
    private async Task NameUnlistedAsync(CancellationToken token)
    {
        if (skillManager is null || !Loaded) return;
        if (skillManager is ILoadable loadable) await loadable.LoadAsync(token).ConfigureAwait(false); // the table first, whatever the order of the loadables
        var missing = new List<string>();
        for (var id = 1; id <= byte.MaxValue; id++)
        {
            if (skillManager.GetSkill((ESkill)id) is { Type: >= ESkillCategoryType.WARRIOR_SKILLS and <= ESkillCategoryType.SHAMAN_SKILLS } skill && !IsListed(skill.Id))
                missing.Add($"{id} {skill.Name}");
        }

        if (missing.Count > 0)
            logger.LogWarning("skill_motions.csv has no row for {Count} skills of the table: {Skills}. They keep the window of {Ms} ms and their motion is not checked", missing.Count, string.Join(", ", missing), _options.CastWindowMs);
    }

    /// <summary>Reads the rows <c>skill,grade,motion,last_hit_ms</c>; a line that starts with # or has letters in its first field is a comment or the header</summary>
    internal void Parse(IEnumerable<string> lines, string name)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var lastHit = new Dictionary<(ESkill, int), int>();
        var numbers = new Dictionary<int, List<ESkill>>();
        var bad = 0;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split(',', StringSplitOptions.TrimEntries);
            if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var skill)) continue; // the header
            if (parts.Length < 4 || skill is < 1 or > 255 ||
                !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var grade) || grade > 3 ||
                !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var motion) || motion is < 1 or > 127 ||
                !int.TryParse(parts[3], NumberStyles.None, CultureInfo.InvariantCulture, out var ms) || ms > 60_000)
            {
                bad++;
                continue;
            }

            lastHit[((ESkill)skill, grade)] = ms;
            if (!numbers.TryGetValue(motion, out var list)) numbers[motion] = list = [];
            if (!list.Contains((ESkill)skill)) list.Add((ESkill)skill);
        }

        (_lastHit, _bySkillNumber) = (lastHit, numbers);
        _listed = [.. lastHit.Keys.Select(k => k.Item1)];
        logger.LogInformation("Skill motions: {Rows} rows from {Name}{Bad}", lastHit.Count, name, bad == 0 ? "" : $", {bad} lines skipped");
    }

    /// <summary>
    /// How long after its use the hits of a cast still count: the time of its last hit plus the margin for the network, 1500 ms at least; a skill
    /// the file does not list has the generous <see cref="SkillsOptions.CastWindowMs"/>. 0 (the option) turns the window off.
    /// </summary>
    public int WindowMs(ESkill skill, int grade)
    {
        if (_options.CastWindowMs <= 0) return 0;
        for (var g = Math.Min(grade, 3); g >= 0; g--) // a grade the file lacks takes the nearest lower one
        {
            if (_lastHit.TryGetValue((skill, g), out var ms)) return Math.Max(CastWindowMinMs, ms + _options.CastWindowMarginMs);
        }

        return _options.CastWindowMs;
    }

    /// <summary>The file has at least one row for the skill</summary>
    internal bool IsListed(ESkill skill) => _listed.Contains(skill);

    /// <summary>The skills whose motion at grade 0 is <paramref name="motion"/> (a number of the skill's class: two classes can share it), empty if the file has none</summary>
    internal IReadOnlyList<ESkill> SkillsOf(int motion) => _bySkillNumber.TryGetValue(motion, out var list) ? list : [];
}

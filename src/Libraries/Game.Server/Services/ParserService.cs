using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using EnumsNET;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Core.Utils;
using Pallasite.Game.Drops;
using Pallasite.Game.World;

namespace Pallasite.Game.Services;

public partial class ParserService : IParserService
{
    private readonly IFileProvider _fileProvider;
    private static readonly NumberFormatInfo InvNum = NumberFormatInfo.InvariantInfo;
    private const StringComparison INV_CUL = StringComparison.InvariantCultureIgnoreCase;

    private readonly ILogger<ParserService> _logger;

    public ParserService(ILoggerFactory loggerFactory, IFileProvider fileProvider)
    {
        _fileProvider = fileProvider;
        _logger = loggerFactory.CreateLogger<ParserService>();
    }


    public SpawnPoint? GetSpawnFromLine(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return null;
        var splitted = SplitByWhitespaceRegex().Split(line.Trim());
        if (string.IsNullOrWhiteSpace(splitted[0]) || splitted[0].StartsWith("//")) return null;
        var count = long.Parse(splitted[9], CultureInfo.InvariantCulture);
        if (count is < 1 or > SpawnPoint.MostAtOnce)
        {
            _logger.LogWarning("The spawn line '{Line}' has a count of {Count}: it is 1 to {Most}, cut to {Used}",
                line, count, SpawnPoint.MostAtOnce, Math.Clamp(count, 1, SpawnPoint.MostAtOnce));
        }

        return new SpawnPoint
        {
            Type = Enums.Parse<ESpawnPointType>(splitted[0].AsSpan()[..1], true, EnumFormat.EnumMemberValue),
            IsAggressive = splitted[0].Length > 1 &&
                           splitted[0].AsSpan()[1..2].Equals("a", StringComparison.InvariantCultureIgnoreCase),
            X = int.Parse(splitted[1]),
            Y = int.Parse(splitted[2]),
            RangeX = int.Parse(splitted[3]),
            RangeY = int.Parse(splitted[4]),
            Direction = (ESpawnPointDirection)int.Parse(splitted[6]),
            RespawnTime = ParseSecondsFromTimespanString(splitted[7].Trim()),
            Chance = short.Parse(splitted[8]),
            MaxAmount = (short)Math.Clamp(count, 1, SpawnPoint.MostAtOnce),
            Monster = uint.Parse(splitted[10])
        };
    }

    public async Task<ImmutableArray<CommonDropEntry>> GetCommonDropsAsync(TextReader sr,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sr);
        var list = new List<CommonDropEntry>();
        while (await sr.ReadLineAsync(cancellationToken) is { } line)
        {
            ParseCommonDropAndAdd(line, list);
        }

        return [.. list];
    }

    public async Task<ImmutableArray<SkillData>> GetSkillsAsync(string path, CancellationToken token = default)
    {
        var file = _fileProvider.GetFileInfo(path);
        if (!file.Exists)
        {
            _logger.LogWarning("{Path} does not exist, skills information not loaded", path);
            return [];
        }

        var list = new List<SkillData>();
        await using var fs = file.CreateReadStream();
        using var sr = new StreamReader(fs);
        while (await sr.ReadLineAsync(token).ConfigureAwait(false) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line) || !StartsWithNumberRegex().IsMatch(line)) continue;

            // parse line
            var split = line.Split('\t');

            try
            {
                // a number above 255 is a skill of the monsters: no ESkill (a byte) for it, the row keeps its Number
                var monsterSkill = int.TryParse(split[0], out var number) && number > byte.MaxValue;
                var id = ESkill.UNKNOWN;
                if (!monsterSkill && !Enum.TryParse(split[0], true, out id))
                {
                    _logger.LogWarning("Failed to parse Skill with Id({Id}) from line: {Line}", split[0], line);
                    continue;
                }

                var data = new SkillData
                {
                    Id = id,
                    Number = monsterSkill ? number : (int)id,
                    Name = split[1],
                    Type = (ESkillCategoryType)short.Parse(split[2]),
                    LevelStep = short.Parse(split[3]),
                    MaxLevel = short.Parse(split[4]),
                    LevelLimit = short.Parse(split[5]),
                    PointOn = split[6],
                    PointOnType = PointWord(split[6], split[0]),
                    PointPoly = split[7],
                    SpCostPoly = split[8],
                    DurationPoly = split[9],
                    DurationSpCostPoly = split[10],
                    CooldownPoly = split[11],
                    MasterBonusPoly = split[12],
                    AttackGradePoly = split[13],
                    Flags = ExtractSkillFlags(split[14]),
                    AffectFlag = ExtractAffectFlags(split[15]),
                    PointOn2 = split[16],
                    PointOnType2 = PointWord(split[16], split[0]),
                    PointPoly2 = split[17],
                    DurationPoly2 = split[18],
                    AffectFlag2 = ExtractAffectFlags(split[19]),
                    PrerequisiteSkillVnum = int.Parse(split[20]),
                    PrerequisiteSkillLevel = int.Parse(split[21]),
                    SkillType =
                        Enum.TryParse<ESkillType>(split[22], true, out var result) ? result : ESkillType.NORMAL,
                    MaxHit = short.Parse(split[23]),
                    SplashAroundDamageAdjustPoly = split[24],
                    TargetRange = int.Parse(split[25]),
                    SplashRange = uint.Parse(split[26]),
                    // not in the client's skilltable.txt; an optional extra column carries skill_proto's
                    // the grand master SP cost polynomial
                    GrandMasterAddSpCostPoly = split.Length > 27 ? split[27] : ""
                };

                list.Add(data);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Failed to parse skill data from line: {Line}", line);
            }
        }

        _logger.LogInformation("Loaded {Count} skills", list.Count);

        return [.. list];
    }

    public async Task<ImmutableArray<DataFileGroup>> ParseFileGroupsAsync(StreamReader sr,
        CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(sr);
        var groups = new List<DataFileGroup>();
        DataFileGroup? currentGroup = null;

        while (await sr.ReadLineAsync(token) is { } line)
        {
            if (line.Trim().All(c => c == '\t') || string.IsNullOrWhiteSpace(line.Trim()))
            {
                continue;
            }

            if (line.StartsWith("Group", INV_CUL))
            {
                line = line.Trim();
                if (currentGroup is not null)
                {
                    groups.Add(currentGroup);
                }

                // remove empty or whitespace entries
                line = SplitByWhitespaceOrTabRegex().Replace(line, " ");
                currentGroup = new DataFileGroup { Name = line.Split()[1] };
            }
            else if (!string.IsNullOrWhiteSpace(line) && currentGroup is not null)
            {
                var parts = SplitByWhitespaceOrTabRegex().Split(line).ToList();

                parts.RemoveAll(IsEmptyOrContainsNewlineOrTab);

                if (parts.Count == 0) continue; // can happen due to filtering

                for (var i = 0; i < parts.Count; i++)
                {
                    parts[i] = parts[i].Trim();
                }

                if (!StartsWithNumberRegex().IsMatch(parts[0])) // Assuming all fields do not start with a number
                {
                    currentGroup.Fields[parts[0].Trim()] = parts[^1].Trim();
                }
                else
                {
                    if (parts.Count == 0) continue; // can happen due to filtering
                    currentGroup.Data.Add(parts);
                }
            }
        }

        if (currentGroup is not null)
        {
            groups.Add(currentGroup);
        }

        return [.. groups];
    }

    public MonsterDropContainer? ParseMobGroup(DataFileGroup group, IItemManager itemManager)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(itemManager);
        uint minKillCount = 0;
        uint levelLimit = 0;

        var type = group.GetField<string>("Type");
        if (type is null)
        {
            throw new MissingRequiredFieldException("Type");
        }

        var monsterProtoId = group.GetField<uint>("Mob");
        if (monsterProtoId == default)
        {
            throw new MissingRequiredFieldException("Mob");
        }

        if (type.Equals("Kill", INV_CUL))
        {
            minKillCount = group.GetField<uint>("kill_drop");
        }
        else
        {
            minKillCount = 1;
        }

        if (type.Equals("Limit", INV_CUL))
        {
            levelLimit = group.GetField<uint>("Level_limit");
            if (levelLimit == default)
            {
                throw new MissingRequiredFieldException("Level_limit");
            }
        }
        else
        {
            levelLimit = 0;
        }

        if (minKillCount == 0)
        {
            return null;
        }

        if (type.Equals("Kill", INV_CUL)) // MobItemGroup
        {
            var entry = new MonsterItemGroup { MonsterProtoId = monsterProtoId, MinKillCount = minKillCount, };
            long weights = 0;

            foreach (var dropData in group.Data)
            {
                var itemProtoId = uint.TryParse(dropData[1], InvNum, out var id) ? id : 0;
                if (itemProtoId < 1)
                {
                    var item = itemManager.GetItemByName(dropData[1]); // Some entries are the names instead of the id
                    if (item is null)
                    {
                        throw new MissingRequiredFieldException("ItemProtoId");
                    }

                    itemProtoId = item.Id;
                }

                var count = uint.Parse(dropData[2], InvNum);
                if (count < 1)
                {
                    throw new MissingRequiredFieldException("Count");
                }

                var chance = uint.TryParse(dropData[3], InvNum, out var ch) ? ch : 0;
                if (chance <= 0)
                {
                    throw new MissingRequiredFieldException("Chance");
                }

                var rareChance = int.Parse(dropData[4], InvNum);
                rareChance = MathUtils.MinMax(0, rareChance, 100);

                weights += chance;
                if (weights > int.MaxValue)
                {
                    // the draw is an int: such a group would throw on every kill
                    _logger.LogWarning("Drop group {Group} of monster {Monster} refused: its weights add up to more than {Max}",
                        group.Name, monsterProtoId, int.MaxValue);
                    return null;
                }

                entry.AddDrop(itemProtoId, count, chance, (uint)rareChance);
            }

            if (weights == 0)
            {
                _logger.LogWarning("Drop group {Group} of monster {Monster} refused: no weights", group.Name,
                    monsterProtoId);
                return null;
            }

            return entry;
        }

        if (type.Equals("Drop", INV_CUL)) // DropItemGroup
        {
            var drops = new List<DropItemGroup.Drop>();

            foreach (var dropData in group.Data)
            {
                var itemProtoId = uint.Parse(dropData[1], InvNum);
                if (itemProtoId < 1)
                {
                    throw new MissingRequiredFieldException("ItemProtoId");
                }

                var count = uint.Parse(dropData[2], InvNum);
                if (count < 1)
                {
                    throw new MissingRequiredFieldException("Count");
                }

                var chance = float.Parse(dropData[3], InvNum);
                if (chance <= 0)
                {
                    throw new MissingRequiredFieldException("Chance");
                }

                chance *= 10000.0f; // to make it 0-1000

                drops.Add(new DropItemGroup.Drop { ItemProtoId = itemProtoId, Amount = count, Chance = chance });
            }

            return new DropItemGroup
            {
                MonsterProtoId = monsterProtoId,
                Drops = [.. drops]
            };
        }

        if (type.Equals("Limit", INV_CUL)) // LevelItemGroup
        {
            var drops = new List<LevelItemGroup.Drop>();
            foreach (var dropData in group.Data)
            {
                uint itemProtoId = uint.TryParse(dropData[1], InvNum, out var id) ? id : 0;
                if (itemProtoId < 1)
                {
                    var item = itemManager.GetItemByName(dropData[1]); // Some entries are the names instead of the id
                    if (item is null)
                    {
                        throw new MissingRequiredFieldException("ItemProtoId");
                    }

                    itemProtoId = item.Id;
                }

                var count = uint.Parse(dropData[2], InvNum);
                if (count < 1)
                {
                    throw new MissingRequiredFieldException("Count");
                }

                var chance = float.Parse(dropData[3], InvNum);
                if (chance <= 0)
                {
                    throw new MissingRequiredFieldException("Chance");
                }

                chance *= 10000.0f; // to make it 0-1000

                drops.Add(new LevelItemGroup.Drop { ItemProtoId = itemProtoId, Amount = count, Chance = chance });
            }

            return new LevelItemGroup
            {
                MonsterProtoId = monsterProtoId,
                LevelLimit = levelLimit,
                Drops = [.. drops]
            };
        }

        return null;
    }

    private static int ParseSecondsFromTimespanString(ReadOnlySpan<char> str)
    {
        var value = int.Parse(str[..^1]);
        if (str.EndsWith("s", StringComparison.InvariantCultureIgnoreCase))
        {
            return value;
        }

        if (str.EndsWith("m", StringComparison.InvariantCultureIgnoreCase))
        {
            return value * 60;
        }

        if (str.EndsWith("h", StringComparison.InvariantCultureIgnoreCase))
        {
            return value * 3600;
        }

        throw new ArgumentOutOfRangeException(nameof(str), $"Don't know how to parse \"{str}\" to TimeSpan");
    }

    private static ESkillFlags ExtractSkillFlags(string value)
    {
        ESkillFlags result = 0;

        if (string.IsNullOrWhiteSpace(value))
        {
            return result;
        }

        var flags = value.Split(',');

        foreach (var flag in flags)
        {
            if (!EnumUtils.TryParseEnum<ESkillFlags>(flag, out var parsed)) continue;
            result |= parsed;
        }

        return result;
    }

    /// <summary>What a skill changes, by the word of its table; a word the server does not know changes nothing, and says so</summary>
    private EApplyType PointWord(string word, string skill)
    {
        if (SkillPointWords.TryParse(word, out var apply)) return apply;
        _logger.LogWarning("Skill {Skill} changes {Word}, a word the server does not know: it changes nothing", skill, word);
        return EApplyType.NONE;
    }

    private static EAffectFlags ExtractAffectFlags(string value)
    {
        EAffectFlags result = 0;

        if (string.IsNullOrWhiteSpace(value))
        {
            return result;
        }

        var flags = value.Split(',');

        foreach (var flag in flags)
        {
            if (!EnumUtils.TryParseEnum<EAffectFlags>(flag, out var parsed)) continue;
            result |= parsed;
        }

        return result;
    }

    private const byte MAX_COMMON_DROP_RANK = 3;

    /// <summary>Name, minimum level, maximum level, percent, item and one column that is not used</summary>
    private const int COMMON_DROP_COLUMNS = 6;

    /// <summary>
    /// A line has one section for each rank: pawn, super pawn, knight and super knight. They are read by column, as an empty section is empty columns: a
    /// line trimmed first gave each section to the rank before it
    /// </summary>
    private static void ParseCommonDropAndAdd(string line, List<CommonDropEntry> list)
    {
        if (line.TrimStart().StartsWith("PAWN", StringComparison.Ordinal)) return; // the line of headers
        var columns = line.Split('\t');
        // a line may begin with the level, with no column for a name
        var at = columns[0].Length > 0 && columns[0].All(char.IsAsciiDigit) ? -1 : 0;
        for (byte rank = 0; rank <= MAX_COMMON_DROP_RANK; rank++)
        {
            string Column(int i) => at + i >= 0 && at + i < columns.Length ? columns[at + i].Trim() : "";
            var (min, max, percent, item) = (Column(1), Column(2), Column(3), Column(4));

            // real tables write an empty section with two columns only: no minimum level, yet what follows is there already
            if (min.Length == 0 && (max.Length > 0 || percent.Length > 0 || item.Length > 0))
            {
                at += 2;
                continue;
            }

            at += COMMON_DROP_COLUMNS;
            if (min.Length == 0 || max.Length == 0 || percent.Length == 0 || item.Length == 0) continue;

            var minLevel = byte.Parse(min, CultureInfo.InvariantCulture);
            var chance = float.Parse(percent, CultureInfo.InvariantCulture);
            if (minLevel == 0 || chance <= 0) continue; // never drops

            list.Add(new CommonDropEntry(minLevel, byte.Parse(max, CultureInfo.InvariantCulture), uint.Parse(item, CultureInfo.InvariantCulture),
                chance * 10000.0f) // the percent of the file, in the units of the draw
            { Rank = rank });
        }
    }

    private static bool IsEmptyOrContainsNewlineOrTab(string str)
    {
        return string.IsNullOrEmpty(str)
               || str.Contains('\n')
               || str.Contains('\t')
               || str.Contains('{')
               || str.Contains('}');
    }

    [DebuggerDisplay("{Name} | {Fields.Count} - {Data.Count}")]
    public class DataFileGroup
    {
        public string Name { get; set; } = "";
        public Dictionary<string, string> Fields { get; } = new(StringComparer.InvariantCultureIgnoreCase);
#pragma warning disable CA1002 // do not use lists - hard to implement correctly right now
        public List<List<string>> Data { get; } = new();
#pragma warning restore CA1002

        public T? GetField<T>(string key)
        {
            var foundKey = Fields.Keys.FirstOrDefault(k => k.Equals(key, StringComparison.InvariantCultureIgnoreCase));
            if (foundKey is null)
            {
                return default;
            }

            var value = Fields[foundKey];
            return (T)Convert.ChangeType(value, typeof(T));
        }

        public override string ToString()
        {
            var result = $"Group {Name}\n{{\n";
            foreach (var field in Fields)
            {
                result += $"\t{field.Key}\t{field.Value}\n";
            }

            foreach (var datum in Data)
            {
                result += $"\t{string.Join("\t", datum)}\n";
            }

            result += "}\n";
            return result;
        }
    }

    [GeneratedRegex("(?: {2,}|\\t+)")]
    private static partial Regex SplitByWhitespaceRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex SplitByWhitespaceOrTabRegex();

    [GeneratedRegex(@"^\d")]
    private static partial Regex StartsWithNumberRegex();
}
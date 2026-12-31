using System.Collections.Immutable;
using System.Text;
using BinarySerialization;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.Threading;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.Game.Extensions;
using Pallasite.Game.Types;

namespace Pallasite.Game;

/// <summary>
/// Manage all static data related to monster
/// </summary>
internal sealed class MonsterManager : IMonsterManager, ILoadable
{
    private readonly ILogger<MonsterManager> _logger;
    private readonly IFileProvider _fileProvider;
    private ImmutableArray<MonsterData> _proto = [];

    private readonly AsyncLazy<Task> _loader;

    static MonsterManager()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); // register korean locale
    }

    private readonly string? _nameEncoding;

    public MonsterManager(ILogger<MonsterManager> logger, IFileProvider fileProvider, Microsoft.Extensions.Options.IOptions<GameOptions>? options = null)
    {
        _logger = logger;
        _fileProvider = fileProvider;
        _nameEncoding = options?.Value.Data.NameEncoding;

        _loader = new AsyncLazy<Task>(async delegate
        {
            await Task.Yield();
            return LoadMobProtoAsync();
        }, null);
    }

    /// <summary>
    /// Try to load mob_proto file - idempotent and thread-safe due to Lazy usage
    /// </summary>
    public async Task LoadAsync(CancellationToken token = default)
    {
        var task = await _loader.GetValueAsync(token);
        await task.WaitAsync(token);
    }

    private async Task LoadMobProtoAsync()
    {
        var file = _fileProvider.GetFileInfo("mob_proto");
        if (!file.Exists)
        {
            _logger.LogWarning("{Path} does not exist, mobs not loaded", file.PhysicalPath);
            _proto = [];
            return;
        }

        _logger.LogInformation("Loading mob_proto");

        await using var fs = file.CreateReadStream();
        var bs = new BinarySerializer { Options = SerializationOptions.ThrowOnEndOfStream };
        var result = await bs.DeserializeAsync<MonsterDataContainer>(fs);
        var items = new LzoXtea(result.Payload.RealSize, result.Payload.EncryptedSize, 0x497446, 0x4A0B, 0x86EB7,
            0x68189D);
        var itemsRaw = items.Decode([.. result.Payload.EncryptedPayload]);
        var names = DataNames.Of(_nameEncoding, _logger);
        _proto = [.. await bs.DeserializeAsync<MonsterData[]>(itemsRaw)];
        foreach (var monster in _proto)
        {
            monster.Name = DataNames.Decode(monster.Name, DataNames.Internal); // before: ASCII; nothing finds a monster by it
            monster.TranslatedName = DataNames.Decode(monster.TranslatedName, names); // the name the players read
        }

        _logger.LogDebug("Loaded {Count} monsters", _proto.Length);
        DropBrokenResurrections(_logger, _proto);
        WarnIfNoYang(_logger, _proto);
        WarnIfAggressiveWithoutSight(_logger, _proto);
        WarnIfStateValuesAbove100(_logger, _proto);
    }

    /// <summary>
    /// A resurrection number that names no monster, the monster itself or a loop back to it would fail at a death or never end: it is dropped, with
    /// one warning for each such monster. A chain that ends is kept.
    /// </summary>
    internal static void DropBrokenResurrections(ILogger logger, ImmutableArray<MonsterData> monsters)
    {
        ArgumentNullException.ThrowIfNull(logger);
        var byId = new Dictionary<uint, MonsterData>();
        foreach (var monster in monsters) byId.TryAdd(monster.Id, monster);

        var broken = new List<MonsterData>(); // all are found before any is dropped: dropping one opens its loop
        var seen = new HashSet<uint>();
        foreach (var monster in monsters)
        {
            if (monster.ResurrectionId == 0) continue;
            seen.Clear();
            var next = monster.ResurrectionId;
            while (next != monster.Id && seen.Add(next) && byId.TryGetValue(next, out var data)) next = data.ResurrectionId;
            if (next == monster.Id || !byId.ContainsKey(monster.ResurrectionId)) broken.Add(monster);
        }

        foreach (var monster in broken)
        {
            logger.LogWarning("Monster {Id} ({Name}): resurrection number {Number} is unknown, its own or part of a loop; dropped",
                monster.Id, monster.TranslatedName, monster.ResurrectionId);
            monster.ResurrectionId = 0;
        }
    }

    /// <summary>
    /// One warning, at the start, when no monster at all gives yang (the min and max gold of every monster are 0): the server runs in
    /// silence and nobody earns yang from kills. The guide says what to do (docs/design/items/drop-tables.md, the <c>--yang</c> option).
    /// </summary>
    internal static bool WarnIfNoYang(ILogger logger, ImmutableArray<MonsterData> monsters)
    {
        ArgumentNullException.ThrowIfNull(logger);
        if (monsters.IsDefaultOrEmpty || monsters.Any(m => m.MaxGold > 0 || m.MinGold > 0)) return false;
        logger.LogWarning("No monster in mob_proto gives yang (min and max gold are 0 for all {Count}): kills will not drop yang. " +
                          "See docs/design/items/drop-tables.md (option --yang) for what to do", monsters.Length);
        return true;
    }

    /// <summary>
    /// One warning, at the start, when aggressive monsters have a sight of 0: as in the classic game they never attack first (they fight
    /// back when hit), which is usually a hole in the data. How many, and a few ids to look at; not one line per monster.
    /// </summary>
    internal static int WarnIfAggressiveWithoutSight(ILogger logger, ImmutableArray<MonsterData> monsters)
    {
        ArgumentNullException.ThrowIfNull(logger);
        if (monsters.IsDefaultOrEmpty) return 0;
        var blind = monsters.Where(m => m.AiFlag.HasFlag(EAiFlags.AGGRESSIVE) && m.AggressiveSight == 0).ToList();
        if (blind.Count == 0) return 0;
        logger.LogWarning("{Count} aggressive monsters of mob_proto have a sight of 0: they never attack first, they only fight back (for example: {Ids}). " +
                          "Give them a sight in the data if they should", blind.Count, string.Join(", ", blind.Take(5).Select(m => m.Id)));
        return blind.Count;
    }

    /// <summary>One warning, at the start, for each monster with a state, death blow or revive value above 100: it counts as 100</summary>
    internal static int WarnIfStateValuesAbove100(ILogger logger, ImmutableArray<MonsterData> monsters)
    {
        ArgumentNullException.ThrowIfNull(logger);
        var rows = 0;
        foreach (var m in monsters.IsDefault ? [] : monsters)
        {
            if (m is { BerserkPoint: <= 100, StoneSkinPoint: <= 100, GodSpeedPoint: <= 100, DeathBlowPoint: <= 100, RevivePoint: <= 100 }) continue;
            logger.LogWarning("Monster {Id} of mob_proto has a value above 100 (berserk {Berserk}, stone skin {Stone}, god speed {God}, death blow {DeathBlow}, revive {Revive}): it counts as 100",
                m.Id, m.BerserkPoint, m.StoneSkinPoint, m.GodSpeedPoint, m.DeathBlowPoint, m.RevivePoint);
            rows++;
        }

        return rows;
    }

    public MonsterData? GetMonster(uint id)
    {
        return _proto.FirstOrDefault(monster => monster.Id == id);
    }

    public ImmutableArray<MonsterData> GetMonsters()
    {
        return _proto;
    }
}
using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.Core.Utils;
using Pallasite.Game.Drops;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;


// the DI's Random: SecureRandom (crypto) in production, a seeded one in tests (S1-81)
#pragma warning disable CA5394
namespace Pallasite.Game.Services;

internal sealed class DropProvider : IDropProvider, ILoadable
{
    private static readonly Encoding FileEncoding = CodePagesEncodingProvider.Instance.GetEncoding("EUC-KR")!;
    private readonly Dictionary<uint, MonsterItemGroup> _monsterDrops = new();
    private readonly Dictionary<uint, DropItemGroup> _itemDrops = new();

    private readonly PlayerUtils.CreationBonuses? _creation;

    private const string COMMON_DROP_ITEM_FILE = "common_drop_item.txt";
    private const string ETC_DROP_ITEM_FILE = "etc_drop_item.txt";
    private const string MOB_DROP_ITEM_FILE = "mob_drop_item.txt";

    /// <summary>What the chance of a drop is drawn against (1 to this), without bonuses</summary>
    internal const int DropRange = 4_000_000;

    /// <summary>The same for the drops of a level group, which no bonus and no level difference changes</summary>
    internal const int LevelDropRange = 1_000_000;

    /// <summary>The grade of a spirit stone is drawn from 0 to this, less one; each grade is <see cref="StoneGradeStep"/> item numbers up</summary>
    internal const int StoneGradeRolls = 101, StoneGradeStep = 100;

    private readonly ILogger<DropProvider> _logger;
    private readonly IItemManager _itemManager;
    private readonly IParserService _parserService;
    private readonly IFileProvider _fileProvider;
    private readonly DropOptions _options;
    private readonly RatesOptions _rates;
    private readonly Features.GameEvents _events;
    private readonly Periods.EventPeriods? _periods; // none for the tools that only read the tables
    private readonly Random _random; // the DI's Random: SecureRandom in production, a fixed one in tests

    public DropProvider(ILogger<DropProvider> logger, IOptions<GameOptions> gameOptions, IItemManager itemManager,
        IParserService parserService, IFileProvider fileProvider, Random random,
        Features.GameEvents? events = null, Periods.EventPeriods? periods = null,
        PlayerUtils.CreationBonuses? creation = null)
    {
        _creation = creation;
        ArgumentNullException.ThrowIfNull(gameOptions);
        _random = random;
        _events = events ?? new Features.GameEvents();
        _periods = periods;
        _logger = logger;
        _options = gameOptions.Value.Drops;
        _rates = gameOptions.Value.Rates;
        _itemManager = itemManager;
        _parserService = parserService;
        _fileProvider = fileProvider;
    }

    public MonsterItemGroup? GetMonsterDropsForMob(uint monsterProtoId)
    {
        return _monsterDrops.TryGetValue(monsterProtoId, out var arr) ? arr : null;
    }

    public DropItemGroup? GetDropItemsGroupForMob(uint monsterProtoId)
    {
        return _itemDrops.TryGetValue(monsterProtoId, out var arr) ? arr : null;
    }

    public ImmutableArray<CommonDropEntry> CommonDrops { get; private set; } = ImmutableArray<CommonDropEntry>.Empty;

    public ImmutableArray<EtcItemDropEntry> EtcDrops { get; private set; } = ImmutableArray<EtcItemDropEntry>.Empty;
    /// <summary>Every item that a drop table names (monsters, groups, common, etc, level)</summary>
    internal IEnumerable<uint> NamedItems =>
        _monsterDrops.Values.SelectMany(g => g.Drops).Select(d => d.ItemProtoId)
            .Concat(_itemDrops.Values.SelectMany(g => g.Drops).Select(d => d.ItemProtoId))
            .Concat(LevelDrops.SelectMany(g => g.Drops).Select(d => d.ItemProtoId))
            .Concat(CommonDrops.Select(d => d.ItemProtoId)).Concat(EtcDrops.Select(d => d.ItemProtoId))
            .Concat(_periods?.NamedItems ?? []);

    public ImmutableArray<LevelItemGroup> LevelDrops { get; private set; } = ImmutableArray<LevelItemGroup>.Empty;

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await _itemManager.LoadAsync(cancellationToken); // ensure _itemManager ready
        await Task.WhenAll(
            LoadCommonMobDropsAsync(cancellationToken),
            LoadSimpleMobDropsAsync(cancellationToken),
            LoadDropsForMonstersAsync(cancellationToken)
        );
    }

    #region Loading

    private async Task LoadCommonMobDropsAsync(CancellationToken cancellationToken)
    {
        var file = _fileProvider.GetFileInfo(COMMON_DROP_ITEM_FILE);
        if (!file.Exists) return;

        _logger.LogDebug("Loading common drops from {FilePath}", file);

        await using var fs = file.CreateReadStream();
        using var sr = new StreamReader(fs, FileEncoding);

        CommonDrops = await _parserService.GetCommonDropsAsync(sr, cancellationToken);

        _logger.LogDebug("Found {Count:D} common drops", CommonDrops.Length);
    }

    /// <summary>
    /// The parsed file contains an additional multiplier drop chance for some items.
    /// </summary>
    private async Task LoadSimpleMobDropsAsync(CancellationToken cancellationToken)
    {
        var file = _fileProvider.GetFileInfo(ETC_DROP_ITEM_FILE);
        if (!file.Exists) return;

        _logger.LogDebug("Loading item drop modifiers from {FilePath}", file);

        await using var fs = file.CreateReadStream();
        using var sr = new StreamReader(fs, FileEncoding);

        var lineIndex = 0;
        var missing = 0;
        // loop while line is not null
        var etcDrops = new List<EtcItemDropEntry>();
        while ((await sr.ReadLineAsync(cancellationToken))! is { } line)
        {
            var result = ParseCommonLine(line, lineIndex, file, ref missing);

            if (result is not null)
            {
                etcDrops.Add(new EtcItemDropEntry(result.Value.Key, result.Value.Value));
            }

            lineIndex++;
        }

        EtcDrops = etcDrops.ToImmutableArray();
        // one line for the file, not one for each item: a file that names items the item_proto does not have drops them without a sound otherwise
        if (missing > 0) _logger.LogWarning("{File}: {Count} item names are not in item_proto (read as EUC-KR, the internal Name): their drops are left out", ETC_DROP_ITEM_FILE, missing);

        _logger.LogDebug("Found simple drops for {Count:D} items", EtcDrops.Length);
    }

    private KeyValuePair<uint, float>? ParseCommonLine(ReadOnlySpan<char> line, int lineIndex, IFileInfo file, ref int missing)
    {
        var i = line.IndexOf('\t');

        if (i == -1)
        {
            _logger.LogDebug("Line {LineNumber} of the file {FilePath} is not valid", lineIndex + 1, file.PhysicalPath);
            return null;
        }

        var itemName = line[..i];
        var chance = line[(i + 1)..];

        var item = _itemManager.GetItemByName(itemName);

        if (item is null)
        {
            _logger.LogDebug("Could not find item for name {ItemName}", itemName.ToString());
            missing++;
            return null;
        }

        if (!float.TryParse(chance, CultureInfo.InvariantCulture, out var multiplierValue))
        {
            _logger.LogDebug("Cannot parse multiplier value {Value} of item {ItemName}", chance.ToString(),
                itemName.ToString());
            return null;
        }

        return new KeyValuePair<uint, float>(item.Id, multiplierValue * 10000.0f); // 1 to 1000
    }

    private async Task LoadDropsForMonstersAsync(CancellationToken token)
    {
        var file = _fileProvider.GetFileInfo(MOB_DROP_ITEM_FILE);
        if (!file.Exists) return;
        _logger.LogDebug("Loading drops from {FilePath}", file);

        await using var fs = file.CreateReadStream();
        using var sr = new StreamReader(fs, FileEncoding);
        var parsedGroups = new List<MonsterDropContainer>();
        var mobGroups = await _parserService.ParseFileGroupsAsync(sr, token);

        foreach (var mobGroup in mobGroups)
        {
            var container = _parserService.ParseMobGroup(mobGroup, _itemManager);
            if (container is not null)
            {
                parsedGroups.Add(container);
            }
            else
            {
                // a kill group of "no kills" (kill_drop 0) is skipped; a malformed one throws in the parser
                _logger.LogDebug("Skipping drop group {Group}", mobGroup.Name);
            }
        }

        var monsters = parsedGroups.OfType<MonsterItemGroup>();
        foreach (var monster in monsters)
        {
            if (!_monsterDrops.TryAdd(monster.MonsterProtoId, monster))
            {
                _logger.LogWarning("Duplicate monster drop entry for {MonsterProtoId}", monster.MonsterProtoId);
            }
        }

        var dropItems = parsedGroups.OfType<DropItemGroup>();
        foreach (var dropItem in dropItems)
        {
            if (_itemDrops.TryGetValue(dropItem.MonsterProtoId, out var drop))
            {
                // the drops of a repeated group join the first one's (ImmutableArray.AddRange returns a new array)
                _logger.LogWarning("Duplicate drop group for {MonsterProtoId}: its items join the first one's",
                    dropItem.MonsterProtoId);
                _itemDrops[dropItem.MonsterProtoId] = new DropItemGroup
                {
                    MonsterProtoId = drop.MonsterProtoId, Drops = [.. drop.Drops, .. dropItem.Drops]
                };
                continue;
            }

            _itemDrops[dropItem.MonsterProtoId] = dropItem;
        }

        // one limit group per monster, the first one: a repeated one is ignored
        var levelGroups = new List<LevelItemGroup>();
        foreach (var level in parsedGroups.OfType<LevelItemGroup>())
        {
            if (levelGroups.Exists(x => x.MonsterProtoId == level.MonsterProtoId))
            {
                _logger.LogWarning("Duplicate limit drop group for {MonsterProtoId}: the first one is kept",
                    level.MonsterProtoId);
                continue;
            }

            levelGroups.Add(level);
        }

        LevelDrops = [.. levelGroups];

        _logger.LogDebug("Found {Count:D} group drops", parsedGroups.Count);
    }

    #endregion

    public (int deltaPercentage, int dropRange, int yangDelta) CalculateDropPercentages(IPlayerEntity player, MonsterEntity monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        ArgumentNullException.ThrowIfNull(player);

        // long: the rate, the bonuses and the premium multiply it, and a configured rate can be large
        long deltaPercentage = LevelDeltaPercent(player, monster, DropChances.IsBoss(monster.Proto.Type, monster.Rank));

        if (1 == _random.Next(1, 50001))
            deltaPercentage += 1000;
        else if (1 == _random.Next(1, 10001))
            deltaPercentage += 500;

        _logger.LogDebug("CalculateDropPercentages for level: {Level} rank: {Rank} percentage: {DeltaPercentage}",
            player.GetPoint(EPoint.LEVEL), monster.Rank.ToString(), deltaPercentage);

        deltaPercentage = deltaPercentage * player.GetMobItemRate() / 100;

        // the rank of the one who owns the kill joins the mall bonus: both are percentages of the same chance, added together, not one on the other
        long itemBonus = player.GetPoint(EPoint.MALL_ITEM_BONUS) + ((player as PlayerEntity)?.WarDropBonus ?? 0);
        if (_options.RankBonus) itemBonus += AlignmentRules.DropBonusPercent(player.Alignment);
        if (itemBonus > 0)
        {
            deltaPercentage += deltaPercentage * itemBonus / 100;
        }

        deltaPercentage = _events.ItemDrop.Apply(deltaPercentage, new(player, monster));

        const int UNIQUE_GROUP_DOUBLE_ITEM = 10002; // todo: magic numbers

        // The chance is doubled once, whatever gives it: a bought status, the gloves of a kind with the effect DropChance, or both
        if (player.GetPremiumRemainSeconds(EPremiumType.ITEM) > 0 || GainsOf(player).DropChance ||
            player.HasUniqueGroupItemEquipped(UNIQUE_GROUP_DOUBLE_ITEM))
        {
            deltaPercentage += deltaPercentage;
        }

        var itemDropBonus = (int)Math.Min(100, player.GetPoint(EPoint.ITEM_DROP_BONUS));

        var empireBonusDrop = 0; // todo: implement server / empire rates

        var dropRange = DropRange * 100 / (100 + empireBonusDrop + itemDropBonus);

        // The server rate (Game:Rates:Item) multiplies the chance last, after the player's own bonuses: the one place for every
        // item a monster or a stone drops by chance (docs/design/items/drop-rates.md)
        // yangDelta: the same chance without that rate, for an item number 1 in a table (see TableDelta)
        return (Delta(deltaPercentage, _rates.Item), dropRange, Delta(deltaPercentage, 100));
    }

    /// <summary>
    /// The delta of a table entry: the kill's with the server rate of the items, but the kill's without it
    /// (<paramref name="yangDelta"/>) for an item number 1, which is yang. The yang of a table follows <c>GoldAmount</c> in its
    /// amount (<see cref="TableYangAmount"/>); its chance would count the rate of the items twice for whoever sets "yang x2" and
    /// "items x2". Both come from <see cref="CalculateDropPercentages"/>, so an item rate of 0 stops the items and not this yang.
    /// </summary>
    internal static int TableDelta(uint itemId, int delta, int yangDelta) => itemId == GOLD_VNUM ? yangDelta : delta;

    /// <summary>The amount of a drop of item number 1 (yang) in a table, after <c>Game:Rates:GoldAmount</c>, like the piles of a kill</summary>
    public uint TableYangAmount(uint amount) => YangLimit.CutAmount(RatesOptions.Scale(amount, _rates.GoldAmount));

    /// <summary>What the chances of the tables are multiplied by, in percent, with the server's rate of the items in it</summary>
    internal static int Delta(long percent, int itemRate) => (int)Math.Clamp(RatesOptions.Scale(percent, itemRate), 0, MaxDelta);

    /// <summary>
    /// The original's drop percentage by level difference (for bosses or the rest): the table entry for
    /// <c>monster level + 15 - player level</c>, clamped to the table
    /// </summary>
    private uint LevelDeltaPercent(IPlayerEntity player, MonsterEntity monster, bool boss) =>
        DropChances.LevelPercent(_options.Delta, player.GetPoint(EPoint.LEVEL), monster.GetPoint(EPoint.LEVEL), boss);

    #region Gold

    /// <summary>The original's gold drop percentage by rank (pawn to king)</summary>
    private static readonly int[] GoldPercentByRank = [20, 20, 25, 30, 50, 100];

    private const uint GOLD_VNUM = 1;

    /// <summary>What the worn special items give, worked out when the equipment changed (no player of the server: nothing)</summary>
    internal static SpecialGains GainsOf(IPlayerEntity player) => player is IHasSpecialGains has ? has.SpecialGains : default;
    private const uint LuckyGoldGroup = 10024; // todo: magic numbers, like the double item group

    /// <summary>
    /// Chance (1-100) that a kill drops gold, like the original's gold reward: the rank's percentage, the mall
    /// gold bonus, doubled by premium gold or the lucky gold ring, at most 100, then the level-difference table.
    /// Then the server rate of the chance (<c>Game:Rates:GoldDrop</c>). No empire gold privilege here yet.
    /// </summary>
    internal int GoldDropPercent(IPlayerEntity player, MonsterEntity monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);

        long percent = GoldPercentByRank[Math.Clamp((int)monster.Rank, 0, GoldPercentByRank.Length - 1)];
        percent += percent * player.GetPoint(EPoint.MALL_GOLD_BONUS) / 100;
        if (player.GetPremiumRemainSeconds(EPremiumType.GOLD) > 0 ||
            GainsOf(player).YangChance || player.HasUniqueGroupItemEquipped(LuckyGoldGroup))
        {
            percent += percent;
        }

        percent = Math.Min(percent, 100);
        percent = percent * LevelDeltaPercent(player, monster, monster.Rank >= EMonsterLevel.BOSS) / 100;
        return (int)Math.Min(int.MaxValue, RatesOptions.Scale(percent, _rates.GoldDrop)); // the server rate: Game:Rates:GoldDrop
    }

    public ImmutableArray<GoldDrop> CalculateGoldDrops(IPlayerEntity player, MonsterEntity monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);

        var mob = monster.Proto;
        if (mob.MaxGold == 0 || _random.Next(1, 101) > GoldDropPercent(player, monster))
        {
            return [];
        }

        long multiplier = 1;
        if (Roll(1, 50_000) == 1)
            multiplier *= 10;
        else if (Roll(1, 10_000) == 1)
            multiplier *= 5;

        var doubleChance = player.GetPoint(EPoint.GOLD_DOUBLE_BONUS);
        if (doubleChance > 0 && Roll(1, 100) <= doubleChance)
            multiplier *= 2;

        var drops = new List<GoldDrop>(35); // at most 35 piles (a boss)

        void Add(long amount, int offsetX, int offsetY)
        {
            amount = RatesOptions.Scale(amount, _rates.GoldAmount); // the server rate of the pile: Game:Rates:GoldAmount
            if (amount > 0)
            {
                // gold needs no proto: it never becomes an inventory item, the pickup adds the amount to the gold
                drops.Add(new GoldDrop(new ItemInstance { ItemId = GOLD_VNUM, Count = 1 },
                    YangLimit.CutAmount(amount), offsetX, offsetY));
            }
        }

        if (monster is { IsStone: false, Rank: >= EMonsterLevel.BOSS })
        {
            // a boss bursts into 25-35 piles around it, 10 times the gold 1 in 100
            if (Roll(1, 100) == 1)
                multiplier *= 10;

            var split = Roll(25, 35);
            for (var i = 0; i < split; i++)
            {
                Add(RollGold(mob) / split * multiplier, (Roll(-14, 14) + Roll(-14, 14)) * 23,
                    (Roll(-14, 14) + Roll(-14, 14)) * 23);
            }
        }
        else if (Roll(1, 100) == 1)
        {
            // 1 in 100: 10 piles, each a whole roll
            for (var i = 0; i < 10; i++)
            {
                Add(RollGold(mob) * multiplier, Roll(-7, 7) * 20, Roll(-7, 7) * 20);
            }
        }
        else
        {
            // one roll in 1-3 piles (the original's boss split to 3-10 only applies below 3 gold, where it falls
            // back to one pile)
            var amount = RollGold(mob) * multiplier;
            var split = amount >= 3 ? Roll(1, 3) : 1;
            for (var i = 0; i < split; i++)
            {
                Add(amount / split, Roll(-7, 7) * 20, Roll(-7, 7) * 20);
            }
        }

        return [.. drops];
    }

    /// <summary>The original's number(min, max), both included</summary>
    private int Roll(int min, int max) => _random.Next(min, max + 1);

    private long RollGold(MonsterData mob)
    {
        var min = Math.Min(mob.MinGold, mob.MaxGold);
        var max = Math.Min(Math.Max(mob.MinGold, mob.MaxGold), uint.MaxValue - 1);
        return _random.NextInt64(min, (long)max + 1);
    }

    #endregion

    #region Drop Calculations

    /// <summary>
    /// The one place where a chance of a table is multiplied by <paramref name="delta"/>: in <c>double</c>, cut down, and kept
    /// between 0 and <see cref="int.MaxValue"/>, so a big server rate (<c>Game:Rates:Item</c>) saturates instead of wrapping to a
    /// negative chance. A chance of 1 or more already passes every roll at <see cref="MaxDelta"/>.
    /// </summary>
    internal static int Chance(double tableChance, int delta, double factor) =>
        (int)Math.Clamp(Math.Floor(tableChance * delta * factor), 0, int.MaxValue);

    // One function for each table, used here and by the wiki export (Tools/Pallasite.WikiExport), so that it says what the game does.
    // All are drawn against DropRange; delta is the one of Delta.

    /// <summary>The common drops, the "drop" groups and the drops of any monster</summary>
    internal static int TableChance(double chance, int delta) => Chance(chance, delta, 1.0 / 100);

    /// <summary>That a "kill" group gives one of its items; which one is <see cref="MonsterItemGroup.GetOneIndex"/></summary>
    internal static int KillGroupChance(uint minKillCount, int delta) => Chance(40000.0 / minKillCount, delta, 1);

    /// <summary>That a metin gives a spirit stone; <paramref name="dropChance"/> is in percent</summary>
    internal static int MetinChance(int dropChance, int delta) => Chance(dropChance, delta, 400);

    /// <summary>The dice range is 4,000,000 and a table chance is at least 1: past this delta every roll passes, so it is the most that counts</summary>
    internal const int MaxDelta = 400_000_000;

    /// <summary>The ball of a monster holds that monster in its first socket: the monster the ball turns the user into</summary>
    internal static void MarkBall(ItemInstance item, ItemData proto, MonsterData monster)
    {
        if (proto.IsType(EItemType.POLYMORPH) && monster.PolymorphItemId == proto.Id) item.Sockets[0] = (int)monster.Id;
    }

    public ImmutableArray<ItemInstance> CalculateCommonDropItems(IPlayerEntity player, MonsterEntity monster, int delta, int yangDelta,
        int range)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        var items = new List<ItemInstance>();

        foreach (var drop in this.GetPossibleCommonDropsForPlayer(player, monster.Rank))
        {
            RollCommon(drop);
        }

        // what a period that is on adds (Game:Periods): for any rank, by the level of the monster
        foreach (var drop in _periods?.Drops ?? [])
        {
            if (monster.Proto.Level >= drop.MinLevel && monster.Proto.Level <= drop.MaxLevel) RollCommon(drop);
        }

        return [.. items];

        void RollCommon(CommonDropEntry drop)
        {
            var percent = TableChance(drop.Chance, TableDelta(drop.ItemProtoId, delta, yangDelta));
            var target = _random.Next(1, range + 1);

            if (_logger.IsEnabled(LogLevel.Debug))
            {
                var realPercent = (double)percent / range * 100;
                _logger.LogDebug("Drop chance for {Name} ({MobProtoId}) is {RealPercent}%",
                    monster.Proto.TranslatedName, monster.Proto.Id, realPercent);
            }

            if (percent >= target)
            {
                var itemProto = _itemManager.GetItem(drop.ItemProtoId);
                if (itemProto is null)
                {
                    _logger.LogWarning("Could not find item proto for {ItemProtoId}", drop.ItemProtoId);
                    return;
                }

                _logger.LogDebug("Monster {Name} ({MobProtoId}) dropped an item group ({Item})",
                    monster.Proto.TranslatedName, monster.Proto.Id, itemProto.TranslatedName);

                var itemInstance = _itemManager.CreateItem(itemProto);

                // the ball of this monster holds it: the first socket is the monster the ball turns the user into
                MarkBall(itemInstance, itemProto, monster.Proto);
                _creation?.Draw(itemProto, itemInstance);

                items.Add(itemInstance);
            }
        }
    }

    public ImmutableArray<ItemInstance> CalculateDropItemGroupItems(MonsterEntity monster, int delta, int yangDelta, int range)
    {
        ArgumentNullException.ThrowIfNull(monster);
        var items = new List<ItemInstance>();

        var mobItemGroupDrops = GetDropItemsGroupForMob(monster.Proto.Id);
        if (mobItemGroupDrops is not null)
        {
            foreach (var drop in mobItemGroupDrops.Drops)
            {
                var percent = TableChance(drop.Chance, TableDelta(drop.ItemProtoId, delta, yangDelta));
                var target = _random.Next(1, range + 1);

                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    var realPercent = (double)percent / range * 100;
                    _logger.LogDebug("Drop chance for {Name} ({MobProtoId}) is {RealPercent}%",
                        monster.Proto.TranslatedName, monster.Proto.Id, realPercent);
                }

                if (percent >= target)
                {
                    var itemProto = _itemManager.GetItem(drop.ItemProtoId);
                    if (itemProto is null)
                    {
                        _logger.LogWarning("Could not find item proto for {ItemProtoId}", drop.ItemProtoId);
                        continue;
                    }

                    _logger.LogDebug("Monster {Name} ({MobProtoId}) dropped an item group ({Item})",
                        monster.Proto.TranslatedName, monster.Proto.Id, itemProto.TranslatedName);

                    var itemInstance = _itemManager.CreateItem(itemProto, (byte)drop.Amount);
                    MarkBall(itemInstance, itemProto, monster.Proto);
                    _creation?.Draw(itemProto, itemInstance);

                    items.Add(itemInstance);
                }
            }
        }

        return [.. items];
    }

    public ImmutableArray<ItemInstance> CalculateMobDropItemGroupItems(IPlayerEntity player, MonsterEntity monster,
        int delta,
        int range)
    {
        ArgumentNullException.ThrowIfNull(monster);
        var mobDrops = this.GetPossibleMobDropsForPlayer(monster.Proto.Id);
        if (mobDrops is not { IsEmpty: false }) return [];

        var items = new List<ItemInstance>();
        var percent = KillGroupChance(mobDrops.MinKillCount, delta);
        var target = _random.Next(1, range + 1);

        if (_logger.IsEnabled(LogLevel.Debug))
        {
            var realPercent = (float)percent / range * 100;
            _logger.LogDebug("Drop chance for {Name} ({MobProtoId}) is {RealPercent}%",
                monster.Proto.TranslatedName, monster.Proto.Id, realPercent);
        }

        if (percent >= target)
        {
            var randomDrop = mobDrops.GetDrop(_random);
            var itemProto = _itemManager.GetItem(randomDrop?.ItemProtoId ?? 0);
            if (itemProto is not null)
            {
                _logger.LogDebug("Monster {Name} ({MobProtoId}) dropped an item group ({Item})",
                    monster.Proto.TranslatedName, monster.Proto.Id, itemProto.TranslatedName);
                var itemInstance = _itemManager.CreateItem(itemProto, (byte)randomDrop!.Amount);
                _creation?.Draw(itemProto, itemInstance, (int)randomDrop.Chance); // the group's column, not the item's
                items.Add(itemInstance);
            }
            else
            {
                _logger.LogWarning("Could not find item proto for {ItemProtoId}", randomDrop?.ItemProtoId);
            }
        }

        return [.. items];
    }

    public ImmutableArray<ItemInstance> CalculateLevelDropItems(IPlayerEntity player, MonsterEntity monster, int delta,
        int range)
    {
        ArgumentNullException.ThrowIfNull(monster);
        var items = new List<ItemInstance>();

        var levelDrops = this.GetPossibleLevelDropsForPlayer(player, monster.Proto.Id);

        foreach (var levelDrop in levelDrops)
        {
            foreach (var drop in levelDrop.Drops)
            {
                var percent = drop.Chance;
                var target = _random.Next(1, LevelDropRange + 1);

                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    var realPercent = (double)percent / range * 100;
                    _logger.LogDebug("Drop chance for {Name} ({MobProtoId}) is {RealPercent}%",
                        monster.Proto.TranslatedName, monster.Proto.Id, realPercent);
                }

                if (percent >= target)
                {
                    var itemProto = _itemManager.GetItem(drop.ItemProtoId);
                    if (itemProto is null)
                    {
                        _logger.LogWarning("Could not find item proto for {ItemProtoId}", drop.ItemProtoId);
                        continue;
                    }

                    _logger.LogDebug("Monster {Name} ({MobProtoId}) dropped an item group ({Item})",
                        monster.Proto.TranslatedName, monster.Proto.Id, itemProto.TranslatedName);

                    var itemInstance = _itemManager.CreateItem(itemProto, (byte)drop.Amount);
                    _creation?.Draw(itemProto, itemInstance);
                    items.Add(itemInstance);
                }
            }
        }

        return [.. items];
    }

    public ImmutableArray<ItemInstance> CalculateEtcDropItems(MonsterEntity monster, int delta, int yangDelta, int range)
    {
        ArgumentNullException.ThrowIfNull(monster);
        var items = new List<ItemInstance>();
        var etcDrops = EtcDrops.Where(x => x.ItemProtoId == monster.Proto.DropItemId);
        foreach (var drop in etcDrops)
        {
            var percent = TableChance(drop.Multiplier, TableDelta(drop.ItemProtoId, delta, yangDelta));
            var target = _random.Next(1, range + 1);

            if (_logger.IsEnabled(LogLevel.Debug))
            {
                var realPercent = (double)percent / range * 100;
                _logger.LogDebug("Drop chance for {Name} ({MobProtoId}) is {RealPercent}%",
                    monster.Proto.TranslatedName, monster.Proto.Id, realPercent);
            }

            if (percent >= target)
            {
                var itemProto = _itemManager.GetItem(drop.ItemProtoId);
                if (itemProto is null)
                {
                    _logger.LogWarning("Could not find item proto for {ItemProtoId}", drop.ItemProtoId);
                    continue;
                }

                _logger.LogDebug("Monster {Name} ({MobProtoId}) dropped an item group ({Item})",
                    monster.Proto.TranslatedName, monster.Proto.Id, itemProto.TranslatedName);

                var itemInstance = _itemManager.CreateItem(itemProto);
                _creation?.Draw(itemProto, itemInstance);
                items.Add(itemInstance);
            }
        }

        return [.. items];
    }

    private (int SpiritStoneId, int Chance) DetermineDropMetinStone(MonsterEntity monster)
    {
        if (DropChances.Metin(_options.MetinStones, monster.Proto.Id) is not { } stoneInfo)
        {
            return (0, 0);
        }

        // ItemProtoId of the spirit stone
        var spiritStoneId = (int)_options.SpiritStones[_random.Next(0, _options.SpiritStones.Count)];
        spiritStoneId += StoneGrade(stoneInfo.RankChance, _random.Next(0, StoneGradeRolls)) * StoneGradeStep;

        return (spiritStoneId, stoneInfo.DropChance);
    }

    /// <summary>The grade (+0, +1, +2...) a roll gives, by the chances of each</summary>
    internal static int StoneGrade(IReadOnlyList<int> chances, int roll)
    {
        var grade = 0;
        foreach (var chance in chances)
        {
            if (roll <= chance)
            {
                break;
            }

            roll -= chance;
            grade++;
        }

        return grade;
    }

    public ImmutableArray<ItemInstance> CalculateMetinDropItems(MonsterEntity monster, int delta, int range)
    {
        ArgumentNullException.ThrowIfNull(monster);
        if (!monster.IsStone) return [];

        var (spiritStoneId, chance) = DetermineDropMetinStone(monster);

        if (spiritStoneId == 0) return [];

        var percent = MetinChance(chance, delta);
        var target = _random.Next(1, range + 1);

        if (_logger.IsEnabled(LogLevel.Debug))
        {
            var realPercent = (double)percent / range * 100;
            _logger.LogDebug("Drop chance for {Name} ({MobProtoId}) is {RealPercent}%",
                monster.Proto.TranslatedName, monster.Proto.Id, realPercent);
        }

        if (percent >= target)
        {
            var itemProto = _itemManager.GetItem((uint)spiritStoneId);
            if (itemProto is null)
            {
                _logger.LogWarning("Could not find item proto for {ItemProtoId}", spiritStoneId);
                return [];
            }

            _logger.LogDebug("Monster {Name} ({MobProtoId}) dropped an item group ({Item})",
                monster.Proto.TranslatedName, monster.Proto.Id, itemProto.TranslatedName);

            var itemInstance = _itemManager.CreateItem(itemProto);
            return [itemInstance];
        }

        return [];
    }

    #endregion
}
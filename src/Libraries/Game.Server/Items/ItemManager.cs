using Pallasite.API.Game.Types.Monsters;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using BinarySerialization;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Types;

#pragma warning disable CA5394 // the draw of a skill for a book is a game draw

namespace Pallasite.Game;

/// <summary>
/// Manage all static data related to items
/// </summary>
internal sealed class ItemManager : IItemManager, ILoadable
{
    private readonly ILogger<ItemManager> _logger;
    private readonly IFileProvider _fileProvider;
    private readonly IOptions<GameOptions> _options;
    private ImmutableArray<ItemData> _items;

    /// <summary>All of them, for the tools</summary>
    internal ImmutableArray<ItemData> Items => _items;

    private FrozenDictionary<uint, ItemData> _byId = FrozenDictionary<uint, ItemData>.Empty; // read in the tick

    static ItemManager()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); // register korean locale
    }

    private readonly TimeProvider _time;
    private readonly Func<int, int, int> _roll;

    public ItemManager(ILogger<ItemManager> logger, IFileProvider fileProvider, IOptions<GameOptions> options, TimeProvider? time = null,
        Random? random = null)
    {
        _time = time ?? TimeProvider.System;
        var source = random ?? Random.Shared; // the DI's: SecureRandom in production, a seeded one in tests
        _roll = (min, max) => source.Next(min, max + 1);
        _logger = logger;
        _fileProvider = fileProvider;
        _options = options;
    }

    /// <summary>
    /// Query for a specific item definition by it's id
    /// </summary>
    /// <param name="id">Item ID</param>
    /// <returns>The item definition or null if the item is not known</returns>
    public ItemData? GetItem(uint id)
    {
        return _byId.GetValueOrDefault(id);
    }

    public bool TryGetItem(uint id, [NotNullWhen(true)] out ItemData? data)
    {
        data = GetItem(id);
        return data is not null;
    }

    public ItemData? GetItemByName(ReadOnlySpan<char> name)
    {
        foreach (var dataItem in _items)
        {
            if (name.Equals(dataItem.Name, StringComparison.InvariantCulture))
            {
                return dataItem;
            }
        }

        return null;
    }

    /// <summary>
    /// Try to load the item_proto file
    /// </summary>
    public async Task LoadAsync(CancellationToken token = default)
    {
        var file = _fileProvider.GetFileInfo("item_proto");
        if (!file.Exists)
        {
            _logger.LogWarning("{Path} does not exist, items not loaded", file.PhysicalPath);
            _items = [];
            return;
        }

        _logger.LogInformation("Loading item_proto");

        await using var fs = file.CreateReadStream();
        var bs = new BinarySerializer { Options = SerializationOptions.ThrowOnEndOfStream };
        var result = await bs.DeserializeAsync<ItemDataContainer>(fs);
        var items = new LzoXtea(result.Payload.RealSize, result.Payload.EncryptedSize, 0x2A4A1, 0x45415AA,
            0x185A8BE7,
            0x1AAD6AB);
        var itemsRaw = items.Decode([.. result.Payload.EncryptedPayload]);
        var data = await bs.DeserializeAsync<ItemData[]>(itemsRaw);

        var names = DataNames.Of(_options.Value.Data.NameEncoding, _logger);
        _items = data.Select(proto => new ItemData
        {
            Applies = TableApplies(_logger, proto.Id, proto.Applies, _options.Value.Lycan.Enabled),
            Flags = proto.Flags,
            Id = proto.Id,
            Limits = [.. proto.Limits.Select(x => new ItemLimitData { Type = x.Type, Value = x.Value })],
            Name = DataNames.Decode(proto.Name, DataNames.Internal), // the name the drop files use
            Size = proto.Size,
            Sockets = proto.Sockets,
            Specular = proto.Specular,
            Subtype = proto.Subtype,
            Type = proto.Type,
            Unknown = proto.Unknown,
            Unknown2 = proto.Unknown2,
            Values = proto.Values,
            AntiFlags = proto.AntiFlags,
            BuyPrice = proto.BuyPrice,
            ImmuneFlags = proto.ImmuneFlags,
            SellPrice = proto.SellPrice,
            SocketPercentage = proto.SocketPercentage,
            TranslatedName = DataNames.Decode(proto.TranslatedName, names), // the name the players read
            UpgradeId = proto.UpgradeId,
            UpgradeSet = proto.UpgradeSet,
            WearFlags = WearFlagsOf(proto.Type, proto.WearFlags, _options.Value.Belts.Enabled),
            MagicItemPercentage = proto.MagicItemPercentage
        }).ToImmutableArray();
        _byId = _items.DistinctBy(x => x.Id).ToFrozenDictionary(x => x.Id); // the first of a repeated id, as before
        WarnElementAppliesAboveCap(_logger, _items, _options.Value.Battle.ElementApplyCap);
        WarnShopItemMissing(_logger, _byId, _options.Value.PrivateShops.RequiredItem);
        WarnGuardNeverFalls(_logger, _byId, _options.Value.Death.Items.GuardItemsInUse(_options.Value.Special.ClassicItems));
        if (_options.Value.Lycan.Enabled) WarnLycanMarkElsewhere(_logger, _items);
    }

    /// <summary>One warning for the items with the Lycan's mark (anti flag 64) on which it counts for nothing: neither armour, helmet nor claw</summary>
    internal static void WarnLycanMarkElsewhere(ILogger logger, IEnumerable<ItemData> items)
    {
        var marked = items.Where(x => (x.AntiFlags & (uint)EAntiFlags.LYCAN) != 0 && !ClassRules.IsArmourOrHelmet(x.Type, x.Subtype) &&
                                      !(x.Type == (byte)EItemType.WEAPON && x.Subtype == (byte)EWeaponType.CLAW)).Select(x => x.Id).ToList();
        if (marked.Count > 0)
        {
            logger.LogWarning("{Count} item(s) have anti flag 64 and are neither armour nor helmet, the first ones {Items}: the flag counts for nothing on them",
                marked.Count, string.Join(", ", marked.Take(10)));
        }
    }

    /// <summary>The item table gives the belts no wear flag: the server marks them when they can be worn</summary>
    internal static uint WearFlagsOf(byte type, uint flags, bool belts) => belts && type == (byte)EItemType.BELT ? (uint)EWearFlags.BELT : flags;

    /// <summary>
    /// The applies of one item as the item table defines them: a type the tables may not define
    /// (<see cref="ApplyTypes.OfTheTables"/>) is left out, with one log line for the item; the rest loads as it is
    /// </summary>
    internal static ItemApplyData[] TableApplies(ILogger logger, uint id, IEnumerable<ItemApplyData> applies, bool lycan = false)
    {
        var kept = new List<ItemApplyData>();
        var left = new List<byte>();
        foreach (var apply in applies)
        {
            if (!ApplyTypes.OfTheTables(apply.Type, lycan)) left.Add(apply.Type);
            else kept.Add(new ItemApplyData { Type = apply.Type, Value = apply.Value });
        }

        if (left.Count > 0)
        {
            logger.LogWarning("Item proto {Id} has apply type(s) {Types}, which the item table does not define: left out", id, string.Join(", ", left));
        }

        return [.. kept];
    }

    /// <summary>The item a private shop needs is not in the table: nobody could ever own it, so no shop could open</summary>
    internal static void WarnShopItemMissing(ILogger logger, IReadOnlyDictionary<uint, ItemData> byId, uint required)
    {
        if (required != 0 && !byId.ContainsKey(required))
        {
            logger.LogWarning("Game:PrivateShops:RequiredItem {Vnum} is not in the item table: nobody can open a private shop (set 0 to ask for none)", required);
        }
    }

    /// <summary>A guard item that a death never takes (its flags, or a quest item) would guard at every death for ever</summary>
    internal static void WarnGuardNeverFalls(ILogger logger, IReadOnlyDictionary<uint, ItemData> byId, IReadOnlyList<uint> guards)
    {
        foreach (var vnum in guards)
        {
            if (byId.TryGetValue(vnum, out var item) && ((item.AntiFlags & WayOut.Death) != 0 || item.Type == (byte)EItemType.QUEST))
            {
                logger.LogWarning("Guard item {Vnum} (Game:Death:Items:GuardItems) never falls at a death: worn, it would guard at every death", vnum);
            }
        }
    }

    /// <summary>
    /// One warning per proto whose highest element apply (attack bonus against an element or element resistance)
    /// is above the cap: the server computes every element bonus from the protos, so an absurd value in the data
    /// is the risk (docs/design/client/client-systems.md, section 1)
    /// </summary>
    internal static void WarnElementAppliesAboveCap(ILogger logger, IEnumerable<ItemData> items, int cap)
    {
        if (!logger.IsEnabled(LogLevel.Warning))
        {
            return;
        }

        foreach (var item in items)
        {
            ItemApplyData? highest = null;
            foreach (var apply in item.Applies)
            {
                if (IsElementApply((EApplyType)apply.Type) && apply.Value > (uint)cap &&
                    (highest is null || apply.Value > highest.Value))
                {
                    highest = apply;
                }
            }

            if (highest is not null)
            {
                logger.LogWarning(
                    "Item proto {Id} ({Name}) has {Apply} {Value}, above the element cap {Cap} " +
                    "(Game:Battle:ElementApplyCap)", item.Id, item.Name, (EApplyType)highest.Type, highest.Value, cap);
            }
        }
    }

    private static bool IsElementApply(EApplyType type) => type is EApplyType.RESIST_FIRE or EApplyType.RESIST_ELEC
        or EApplyType.RESIST_WIND or EApplyType.RESIST_ICE or EApplyType.RESIST_EARTH or EApplyType.RESIST_DARK
        or (>= EApplyType.ATTACK_BONUS_ELEC and <= EApplyType.ATTACK_BONUS_DARK);

    /// <summary>
    /// Create an instance for the given item definition.
    /// The owner, window, position will left empty.
    /// Also the object won't get stored without calling Item.Persist()!
    /// </summary>
    /// <param name="proto">Item definition to create</param>
    /// <param name="count">Number of items on this stack</param>
    /// <returns>Item instance</returns>
    public ItemInstance CreateItem(ItemData proto, byte count = 1)
    {
        ArgumentNullException.ThrowIfNull(proto);
        var item = new ItemInstance { ItemId = proto.Id, Count = count };
        // a special item: the minutes of the wearing clock (value 2 = 0), or the end of the real-time one (unix seconds), are written when it is made (socket 2)
        if (proto.Type == (byte)EItemType.UNIQUE && proto.Values.Length >= 3 && proto.Values[0] > 0)
        {
            item.Sockets[2] = proto.Values[2] == 0 ? proto.Values[0] : (int)Math.Min(int.MaxValue, _time.GetUtcNow().ToUnixTimeSeconds() + proto.Values[0]);
        }
        if (PlayerUtils.ItemBonuses.HasDamagePair(proto.Id)) PlayerUtils.ItemBonuses.DamagePair(item.Attributes, _roll);
        // a Book of Forgetfulness names a skill; one that is made with none gets one of the class skills (our choice)
        if (proto.Type == (byte)EItemType.SKILLFORGET) item.Sockets[0] = (int)Skills.PlayerSkills.ClassSkills[Random.Shared.Next(Skills.PlayerSkills.ClassSkills.Length)];
        return item;
    }
}
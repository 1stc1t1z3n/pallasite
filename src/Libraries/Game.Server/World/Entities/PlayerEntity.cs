using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Skills;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.Core.Event;
using Pallasite.Core.Utils;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Pallasite.Extensions;
using Pallasite.Game.Alchemist;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Quest;
using Pallasite.Game.Skills;
using Pallasite.Game.PacketHandlers.Game;

namespace Pallasite.Game.World.Entities;

public partial class PlayerEntity : Entity, IPlayerEntity, IHasSpecialGains, IDisposable
{
    public override EEntityType Type => EEntityType.PLAYER;
    public override EPlayerClass? Job => Player.PlayerClass.GetClass();

    public string Name => Player.Name;
    public IGameConnection Connection { get; }
    public PlayerData Player { get; private set; }
    public GuildData? Guild { get; private set; }
    public PartyData? Party { get; private set; }
    public IInventory Inventory { get; private set; }
    public IList<Guid> Groups { get; private set; }
    public IShop? Shop { get; set; }

    /// <summary>NPC the open <see cref="Shop"/> was opened at; buy and sell are checked against it.</summary>
    internal IEntity? ShopKeeper { get; set; }

    /// <summary>The sash combination or absorption window an NPC opened (F2-04)</summary>
    internal SashWindow SashWindow { get; }
    internal StorageWindow Storage { get; }

    /// <summary>The trade this player is in, with the other one (docs/design/economy/trades.md). On the tick</summary>
    internal Trade? Trade { get; set; }

    /// <summary>The private shop this player has open (S2-62): he cannot move, fight, trade or use items meanwhile. On the tick</summary>
    internal Shops.PrivateShop? OwnShop { get; set; }

    /// <summary>The private shop whose window this player has open. On the tick</summary>
    internal Shops.PrivateShop? Visiting { get; set; }

    /// <summary>The number of the last private shop whose window was closed by the shop, until the next window or buy</summary>
    internal long ClosedShop { get; set; }

    internal Shops.ShopPace OpenPace { get; } = new();
    internal Shops.ShopPace VisitPace { get; } = new();

    /// <summary>A fishing rod or a pickaxe is his weapon: the hit and the skills do nothing (docs/design/items/fishing.md, docs/design/items/mining.md)</summary>
    internal bool HoldsRod
    {
        get
        {
            // worked out when the weapon changes (another item in the place), not at every hit and skill
            var weapon = Inventory.EquipmentWindow.Weapon;
            if (!ReferenceEquals(weapon, _rodChecked))
            {
                _rodChecked = weapon;
                _holdsRod = weapon is not null && _itemManager.GetItem(weapon.ItemId)?.Type is (byte)EItemType.ROD or (byte)EItemType.PICK;
            }

            return _holdsRod;
        }
    }

    private ItemInstance? _rodChecked;
    private bool _holdsRod;
    private Fishing.FishingService? _fishing;

    /// <summary>The campfire he lit and that still burns (one at a time)</summary>
    internal Fishing.Campfire? Campfire { get; set; }

    /// <summary>The line he has out (fishing), null when none; the tick only</summary>
    internal Fishing.FishingSession? Fishing { get; set; }

    /// <summary>The pace of his casts</summary>
    internal Fishing.FishingPace FishingPace { get; } = new();
    internal Shops.ShopPace LetterClickPace { get; } = new();
    internal Shops.ShopPace LetterInfoPace { get; } = new();

    /// <summary>The key that feeds the horse: asked at most so often, so nobody floods the tick with item writes</summary>
    internal Shops.ShopPace FeedPace { get; } = new();
    internal TimeProvider Time => _time;

    /// <summary>Until when the next leave, expel or rank command of the guild window is refused as too soon (<see cref="GuildMembership"/>)</summary>
    internal DateTimeOffset GuildCommandUntil { get; set; }
    internal DateTimeOffset GuildDonationUntil { get; set; }

    /// <summary>The pace of the deposits and withdrawals of guild money</summary>
    internal DateTimeOffset GuildMoneyUntil { get; set; }

    /// <summary>Yang of a write under way that enters the bag when it is known: what is picked up meanwhile leaves room for it</summary>
    internal uint YangComing { get; set; }

    /// <summary>Not before this moment may he ask again about the guild skills (a raise, a cast or a refill)</summary>
    internal DateTimeOffset GuildSkillUntil { get; set; }

    public IQuickSlotBar QuickSlotBar { get; }
    public IPlayerSkills Skills { get; private set; }
    public IQuest? CurrentQuest { get; set; }

    /// <summary>A staff member's /cooltime: the skills do not wait, until the logout</summary>
    internal bool NoSkillWaits { get; set; }
    public Dictionary<string, IQuest> Quests { get; } = new();

    /// <summary>The life in whole percent of the maximum: 0 only when dead, 1 at least while alive (the party's list and the target window show it)</summary>
    public override byte HealthPercentage
    {
        get
        {
            if (Health <= 0) return 0;
            var max = Math.Max(1L, GetPoint(EPoint.MAX_HP));
            return (byte)Math.Clamp(Health * 100 / max, 1, 100);
        }
    }

    // what the target windows and the party's list were told last, and when: the tick sends a change at most twice a second (the last value wins)
    private byte _percentSent = 100;
    private long _vitalsLife = long.MinValue;
    private ServerTimestamp? _percentSentAt;
    private static readonly TimeSpan VitalsInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Regeneration, potions and the party's skills move the life without a hit: once the percentage differs from what was sent, the ones who have this
    /// player as target and his party are told (not more than twice a second; what is not sent now is sent by the next tick that is allowed)
    /// </summary>
    private void SendVitalsIfChanged(TickContext ctx)
    {
        // an idle player costs one comparison: the percentage is worked out only when the life moved since it was last looked at
        // (a change of the maximum alone is seen at the next change of the life)
        var life = Health;
        if (life == _vitalsLife) return;
        if (HealthPercentage == _percentSent)
        {
            _vitalsLife = life;
            return;
        }

        if (_percentSentAt is { } at && ctx.ElapsedSince(at) < VitalsInterval) return; // looked at again by the next tick
        _vitalsLife = life;
        _percentSentAt = ctx.Timestamp;
        SendVitals();
    }

    /// <summary>Tells the ones who have this player as target, and his party, the life as it is now. Only the tick calls it (a hit tells the targets alone, as it always did: the party would get a packet for each hit of a crowd)</summary>
    private void SendVitals()
    {
        var percent = _percentSent = HealthPercentage;
        foreach (var viewer in TargetedBy) viewer.SendTarget();
        var members = Party?.Members;
        if (members is null) return;
        var mates = MatesOf(members);
        for (var i = 0; i < mates.Length; i++) // no foreach: its enumerator allocates
        {
            if (mates[i] is not { LeftTheGame: false } mate || ReferenceEquals(mate, this)) continue;
            mate.Connection.Send(PartyRules.Update(Party!, Player.Id, percent));
        }
    }

    public EAntiFlags AntiFlagClass => ClassRules.Of(Player.PlayerClass.GetClass()).AntiFlag;

    public EAntiFlags AntiFlagGender
    {
        get
        {
            switch (Player.PlayerClass.GetGender())
            {
                case EPlayerGender.MALE:
                    return EAntiFlags.MALE;
                case EPlayerGender.FEMALE:
                    return EAntiFlags.FEMALE;
                default:
                    return 0;
            }
        }
    }

    private uint _defence;
    private uint _armourPart; // what the worn armours give (their value and twice the upgrade), without the level and the vitality: half of it is in the magic defence
    private (uint Level, uint Ht, byte Ride, bool Named) _defenceFrom;

    // All active affects (passive skills with IsPassive=true + timed buffs/debuffs)
    private readonly List<ActiveAffect> _activeAffects = new();

    /// <summary>Sum of the values of <see cref="_activeAffects"/> per apply type, kept with the list: GetBonus reads it
    /// on every tick (the regeneration's max HP/SP), and walking the affects there took a tick of 100 players with 20
    /// affects each from 3.2 to 9.0 µs (RegenGetPointBenchmark)</summary>
    private readonly int[] _affectBonus = new int[byte.MaxValue + 1];

    // EPoint → EApplyType mapping for stats driven by affects
    private static readonly bool[] _unimplementedLogged = new bool[256];

    private static readonly Dictionary<EPoint, EApplyType> _pointToApply = new()
    {
        [EPoint.CRITICAL_PERCENTAGE]      = EApplyType.CRITICAL_PCT,
        [EPoint.PENETRATE_PERCENTAGE]     = EApplyType.PENETRATE_PCT,
        [EPoint.DODGE]                    = EApplyType.DODGE,
        [EPoint.BLOCK]                    = EApplyType.BLOCK,
        [EPoint.RESIST_CRITICAL]          = EApplyType.ANTI_CRITICAL_PCT,
        [EPoint.RESIST_PENETRATE]         = EApplyType.ANTI_PENETRATE_PCT,
        [EPoint.RESIST_SWORD]             = EApplyType.RESIST_SWORD,
        [EPoint.RESIST_TWO_HANDED]        = EApplyType.RESIST_TWO_HAND,
        [EPoint.RESIST_DAGGER]            = EApplyType.RESIST_DAGGER,
        [EPoint.RESIST_BELL]              = EApplyType.RESIST_BELL,
        [EPoint.RESIST_FAN]               = EApplyType.RESIST_FAN,
        [EPoint.RESIST_BOW]               = EApplyType.RESIST_BOW,
        [EPoint.RESIST_FIRE]              = EApplyType.RESIST_FIRE,
        [EPoint.RESIST_ELECTRIC]          = EApplyType.RESIST_ELEC,
        [EPoint.RESIST_MAGIC]             = EApplyType.RESIST_MAGIC,
        [EPoint.RESIST_WIND]              = EApplyType.RESIST_WIND,
        [EPoint.RESIST_ICE]               = EApplyType.RESIST_ICE,
        [EPoint.RESIST_EARTH]             = EApplyType.RESIST_EARTH,
        [EPoint.RESIST_DARK]              = EApplyType.RESIST_DARK,
        [EPoint.GOLD_DOUBLE_BONUS]        = EApplyType.GOLD_DOUBLE_BONUS,
        [EPoint.ITEM_DROP_BONUS]          = EApplyType.ITEM_DROP_BONUS,
        [EPoint.MAGIC_ATTACK_BONUS]       = EApplyType.MAGIC_ATTACK_BONUS_PER,
        [EPoint.SKILL_DAMAGE_BONUS]       = EApplyType.SKILL_DAMAGE_BONUS,
        [EPoint.NORMAL_HIT_DAMAGE_BONUS]  = EApplyType.NORMAL_HIT_DAMAGE_BONUS,
        [EPoint.SKILL_DEFEND_BONUS]       = EApplyType.SKILL_DEFEND_BONUS,
        [EPoint.NORMAL_HIT_DEFEND_BONUS]  = EApplyType.NORMAL_HIT_DEFEND_BONUS,
        [EPoint.ATTACK_BONUS_HUMAN]       = EApplyType.ATTACK_BONUS_HUMAN,
        [EPoint.ATTACK_BONUS_ANIMAL]      = EApplyType.ATTACK_BONUS_ANIMAL,
        [EPoint.ATTACK_BONUS_ORC]         = EApplyType.ATTACK_BONUS_ORC,
        [EPoint.ATTACK_BONUS_ESOTERICS]   = EApplyType.ATTACK_BONUS_MILGYO,
        [EPoint.ATTACK_BONUS_UNDEAD]      = EApplyType.ATTACK_BONUS_UNDEAD,
        [EPoint.ATTACK_BONUS_DEVIL]       = EApplyType.ATTACK_BONUS_DEVIL,
        [EPoint.ATTACK_BONUS_WARRIOR]     = EApplyType.ATTACK_BONUS_WARRIOR,
        [EPoint.ATTACK_BONUS_ASSASSIN]    = EApplyType.ATTACK_BONUS_ASSASSIN,
        [EPoint.ATTACK_BONUS_SURA]        = EApplyType.ATTACK_BONUS_SURA,
        [EPoint.ATTACK_BONUS_SHAMAN]      = EApplyType.ATTACK_BONUS_SHAMAN,
        [EPoint.ATTACK_BONUS_MONSTER]     = EApplyType.ATTACK_BONUS_MONSTER,
        [EPoint.ATTACK_BONUS_STONE]       = EApplyType.ATTACK_BONUS_STONE,
        [EPoint.ATTACK_BONUS_BOSS]        = EApplyType.ATTACK_BONUS_BOSS,
        [EPoint.ATTACK_BONUS_ELEC]        = EApplyType.ATTACK_BONUS_ELEC,
        [EPoint.ATTACK_BONUS_FIRE]        = EApplyType.ATTACK_BONUS_FIRE, // the old race point 50 (as the original)
        [EPoint.ATTACK_BONUS_ICE]         = EApplyType.ATTACK_BONUS_ICE, // the old race point 51 (as the original)
        [EPoint.ATTACK_BONUS_WIND]        = EApplyType.ATTACK_BONUS_WIND,
        [EPoint.ATTACK_BONUS_EARTH]       = EApplyType.ATTACK_BONUS_EARTH,
        [EPoint.ATTACK_BONUS_DARK]        = EApplyType.ATTACK_BONUS_DARK,
        [EPoint.RESIST_WARRIOR]           = EApplyType.RESIST_WARRIOR,
        [EPoint.RESIST_ASSASSIN]          = EApplyType.RESIST_ASSASSIN,
        [EPoint.RESIST_SURA]              = EApplyType.RESIST_SURA,
        [EPoint.RESIST_SHAMAN]            = EApplyType.RESIST_SHAMAN,
        [EPoint.ATTACK_BONUS_LYCAN]       = EApplyType.ATTACK_BONUS_LYCAN,
        [EPoint.RESIST_LYCAN]             = EApplyType.RESIST_LYCAN,
        [EPoint.RESIST_CLAW]              = EApplyType.RESIST_CLAW,
        [EPoint.MALL_ATT_BONUS]           = EApplyType.MALL_ATTACK_BONUS,
        [EPoint.MALL_DEF_BONUS]           = EApplyType.MALL_DEF_BONUS,
        [EPoint.MALL_EXP_BONUS]           = EApplyType.MALL_EXP_BONUS,
        [EPoint.MALL_ITEM_BONUS]          = EApplyType.MALL_ITEM_BONUS,
        [EPoint.MALL_GOLD_BONUS]          = EApplyType.MALL_GOLD_BONUS,
        [EPoint.ENERGY]                   = EApplyType.ENERGY,
    };

    // Bonuses of the worn items (proto applies + the item's own bonuses), by EApplyType. Rebuilt from the
    // equipment window on every slot change (OnSlotChanged), never summed and subtracted: an undone move
    // (UndoMoves) undoes its bonuses too, and nothing is recalculated in the tick.
    private readonly int[] _equipmentBonus = new int[byte.MaxValue + 1];
    private readonly bool _lycanOn; // Game:Lycan:Enabled: what he wears and what only he wears

    // Client slot model: 4 inventory pages (4 * 45 = 180), then equipment slots.
    private const ushort CLIENT_INVENTORY_PAGE_COUNT = 4;
    private const ushort CLIENT_INVENTORY_PAGE_SIZE = InventoryConstants.DEFAULT_INVENTORY_WIDTH * InventoryConstants.DEFAULT_INVENTORY_HEIGHT;
    private const ushort CLIENT_EQUIPMENT_START = CLIENT_INVENTORY_PAGE_COUNT * CLIENT_INVENTORY_PAGE_SIZE;

    // Held by PersistAsync while it uses _scope. Never disposed: SemaphoreSlim only needs it for AvailableWaitHandle,
    // and a save that starts after Dispose must still be able to take it and see the scope is gone.
#pragma warning disable CA2213 // see above: never disposed on purpose
    private readonly SemaphoreSlim _dbLock = new(1, 1);

#pragma warning restore CA2213
    private volatile bool _disposeRequested;
    private int _scopeDisposed;
    private const int PICKUP_MAX_DISTANCE = 300; // same as the original

    // ponytail: our limit, a fixed 1 s window (our choice).
    // Items and gold count together, and a refused drop changes nothing. Per-item cooldowns if this ever bites.
    private const int MAX_DROPS_PER_SECOND = 4;
    private readonly TimeProvider _time;
    private long _dropWindowStart;
    private int _dropsInWindow;
    private ServerTimestamp? _lastHealthRegenTime;
    private ServerTimestamp? _lastManaRegenTime;
    private readonly int _regenScale = 100, _expDoubleFactor = 2; // Game:Battle:RegenBonusScalePercent and ExpDoubleFactor
    private ServerTimestamp? _lastRecovery;

    /// <summary>What the potions drunk still have to heal, a second at a time</summary>
    internal long HpRecovery { get; private set; }

    internal long SpRecovery { get; private set; }

    /// <summary>Puts a normal potion's heal in the pools (negative: takes it out again). Tick only.</summary>
    internal void AddRecovery(long hp, long sp)
    {
        HpRecovery = Math.Max(0, HpRecovery + hp);
        SpRecovery = Math.Max(0, SpRecovery + sp);
    }

    private readonly TimeSpan _snapshotInterval;
    private readonly double _refusedAttackScore;
    private readonly int _attackAbuseMargin;

    /// <summary>Who is sent the AttackBroadcast of this player's hits (S2-36); read at login</summary>
    internal AttackBroadcastMode AttackBroadcast { get; }
    private readonly double _fastAttackScore; // 0: only logged (Game:Battle:FastAttacksToKick = 0)
    private int _fastAttacks;
    private readonly ComboSpeeds? _comboSpeeds;

    // the original's fly target: the target of the next arrow (FlyTargeting, then Shoot)
    private uint _flyTarget;

    private ServerTimestamp? _lastSnapshot;
    private ServerTimestamp? _alignmentMinuteStart; // the minute of play the alignment has not counted yet

    // S2-10: on the tick only (since #160 the chat and whisper handlers run there, one packet after the other)
    private readonly ChatOptions _chat;
    private readonly RatesOptions _rates;
    private readonly QuestOptions _questOptions;
    private readonly int _sashCap;
    private readonly HorseOptions _horse;
    private readonly SpecialItemsOptions _special;
    private readonly double _droppedChatScore;
    private double _chatWindowStartMs = double.NegativeInfinity;
    private int _chatInWindow;
    private double _commandWindowStartMs = double.NegativeInfinity;
    private int _commandsInWindow;
    private double _lastShoutMs = double.NegativeInfinity;
    private double _lastWhisperMs = double.NegativeInfinity;
    private int _whispersInBurst;

    // Items with a duration (F2-05), checked once a second as the original checks them
    private static readonly TimeSpan ExpiryCheckInterval = TimeSpan.FromSeconds(1);
    private static readonly EquipmentSlot[] WornSlots = Enum.GetValues<EquipmentSlot>();
    private const int DEFAULT_ITEM_DURATION = 60 * 60 * 24 * 7; // a limit without a value: 7 days, as the original
    private ServerTimestamp? _lastExpiryCheck;
    private readonly List<ItemInstance> _expiring = []; // tick only: deletes in flight, never started twice
    private readonly ConcurrentQueue<ItemInstance> _expireFailed = new(); // its delete was refused: released on the tick
    private readonly ConcurrentQueue<ItemInstance> _expired = new(); // deleted in the database, out of memory next tick
    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "DI singleton")]
    private readonly WriteBehindQueue? _writeBehind;
    private volatile bool _exiting; // the logout save began: see PersistAsync
    private volatile bool _deadLettered; // set by the write-behind consumer (OnDeadLettered, OnSuperseded)
    [SuppressMessage("Usage", "CA2213:Disposable fields should be disposed", Justification = "Owned by _scope, which disposes it")]
    private readonly PlayerSession? _session; // the number of this selection: every change of this entity carries it

    /// <summary>The number of the selection that made this entity (0: not from character select, as in tests)</summary>
    internal long SessionNumber => _session?.Number ?? 0;
    // read at login, put on at EnterGame (RestoreAffects); until then nothing saves the affects over them
    private AffectData[]? _loadedAffects;
    private long _lastDamagedTick; // Environment.TickCount64 snapshot, 0 = never damaged
    private long _lastHitDealtTick; // the same, for the last hit this player landed on anybody
    private readonly IItemManager _itemManager;
    private readonly IJobManager _jobManager;
    private readonly IExperienceManager _experienceManager;
    private readonly IQuestManager _questManager;
    private readonly PvpManager _pvp;

    /// <summary>The duels' manager, for what the notices say about them</summary>
    internal PvpManager Duels => _pvp;

    /// <summary>What the features hear (ADR-008)</summary>
    internal Features.GameEvents FeatureEvents { get; }
    private readonly ICacheManager _cacheManager;
    private readonly IWorld _world;
    private readonly EventSystem _events;

    /// <summary>The timer of this player's events, for the skills that act on their own</summary>
    internal EventSystem Events => _events;
    private readonly ILogger<PlayerEntity> _logger;
    private readonly IServiceScope _scope;
    private readonly IServiceScopeFactory _scopeFactory; // taken at the start: the scope above may be gone when it is needed
    private readonly IItemRepository _itemRepository;
    private readonly MovementValidator _movement;

    /// <summary>
    /// Run animation speed (map units per s) for the movement check when the server has no animation data
    /// (S1-05). Generous on purpose: without data the real speed is unknown.
    /// </summary>
    internal const double FALLBACK_RUN_ANIMATION_SPEED = 600;
    internal const double FALLBACK_WALK_ANIMATION_SPEED = 240; // without the motion files only
    private bool _isDisposed;

    /// <summary>Sends this player the trace of every hit it deals or takes (<c>/debug_damage</c> toggles it)</summary>
    internal bool DebugDamage { get; set; }

    /// <summary>
    /// The connection closed or the logout (World.DespawnPlayerAsync) began. This entity never enters the world again
    /// (a new login makes a new one), so an EnterGame that runs after it does not spawn a player with no
    /// connection. Written by the connection's close and by the tick, read by both and by WarpAsync: volatile.
    /// </summary>
    internal bool LeftTheGame { get => _leftTheGame; set => _leftTheGame = value; }
    private volatile bool _leftTheGame;

    /// <summary>The one logout of this entity, set by the first World.DespawnPlayerAsync and given to the others</summary>
    internal Task? Leaving;

    /// <summary>The map World.SpawnEntity put this player on: <see cref="Entity.Map"/> is only set by that map's next update</summary>
    internal IMap? SpawnedOn { get; set; }

    private readonly RestartRule _standardRestart;
    internal RestartRule StandardRestart => _standardRestart;
    private TimeSpan _diedAt; // on HitClock

    /// <summary>How this player may restart from its last death: set at the death, by its copy or the war that killed it. On the tick</summary>
    internal RestartRule Restart { get; set; }

    /// <summary>The place this player has on a copy, else null: while it is set, every save writes its exit (see <see cref="SyncRow"/>). On the tick</summary>
    internal Place? CopyPlace { get; set; }

    /// <summary>The place that put this player at its entry at the selection, until the spawn used or dropped it. On the tick</summary>
    internal Place? PutAtEntry { get; set; }

    /// <summary>Where a warp that began takes this player, else null: what the saves write as its position. On the tick</summary>
    internal (int X, int Y)? WarpTo { get; private set; }

    /// <summary>The warp, from leaving the world until the Warp is sent or given up. Never fails</summary>
    internal Task? Warping { get; private set; }

    /// <summary>
    /// The logout save committed the player. The quick slots are apart: when only they fail, the way out goes on
    /// </summary>
    private bool _saved;
    private bool _closeAsked;

    /// <summary>Saved for the destination of a warp: this entity queues no row of it any more</summary>
    private bool _handedOver;

    private readonly SimulationThread? _simulation;

    /// <summary>What this player's connection hands to the tick (S1-60)</summary>
    internal PlayerInbox Inbox { get; } = new();

    /// <summary>The tick runs: moves and placements of this player go through <see cref="Inbox"/></summary>
    internal bool QueuesForTheTick => _simulation?.IsRunning == true;

    public PlayerEntity(PlayerData player, IGameConnection connection, IItemManager itemManager,
        IJobManager jobManager,
        IExperienceManager experienceManager, IAnimationManager animationManager,
        IQuestManager questManager, ICacheManager cacheManager, IWorld world, ILogger<PlayerEntity> logger,
        IServiceProvider serviceProvider, EventSystem events, TimeProvider time, PvpManager pvp,
        long sessionNumber = 0)
#pragma warning disable CA1062 // validate parameter before use - impossible here
        : base(animationManager, world.GenerateVid())
#pragma warning restore CA1062
    {
        ArgumentNullException.ThrowIfNull(player);
        Random = serviceProvider.GetService<Random>() ?? SecureRandom.Instance;
#pragma warning disable CA5394 // the DI's Random: SecureRandom (crypto) in production, a fixed one in tests (S1-81)
        RollInclusive = (min, max) => Random.Next(min, max + 1);
#pragma warning restore CA5394
        Connection = connection;
        _itemManager = itemManager;
        Creation = serviceProvider.GetService<CreationBonuses>();
        _sashCap = serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Sash.MaxAbsorption ?? Sash.MAX_ABSORPTION;
        _horse = serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Horse ?? new HorseOptions();
        _stamina = serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Stamina ?? new StaminaOptions();
        _special = serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Special ?? new SpecialItemsOptions();
        _polymorph = serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Polymorph ?? new PolymorphOptions();
        _lycanOn = serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Lycan.Enabled ?? false;
        _questTimers = serviceProvider.GetService<Quest.QuestTimers>();
        _dailyReset = serviceProvider.GetService<Quest.DailyReset>();
        SashWindow = new SashWindow(itemManager, _sashCap);
        Storage = new StorageWindow(itemManager, time, logger, serviceProvider.GetService<IOptions<GameOptions>>()?.Value.Storage ?? new StorageOptions());
        _jobManager = jobManager;
        _experienceManager = experienceManager;
        _questManager = questManager;
        _cacheManager = cacheManager;
        _world = world;
        _events = events;
        _logger = logger;
        _time = time;
        _pvp = pvp;
        _scope = serviceProvider.CreateScope();
        _scopeFactory = serviceProvider.GetRequiredService<IServiceScopeFactory>();
        _session = _scope.ServiceProvider.GetService<PlayerSession>();
        _session?.Bind(player.Id, sessionNumber); // before anything of this scope can write
        _itemRepository = _scope.ServiceProvider.GetRequiredService<IItemRepository>();
        _writeBehind = _scope.ServiceProvider.GetService<WriteBehindQueue>();
        _snapshotInterval = TimeSpan.FromSeconds(Math.Max(1,
            _scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.PlayerSnapshotSeconds ?? 30));
        var battle = _scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Battle;
        _refusedAttackScore = MovementValidator.DisconnectScore / (battle?.RefusedAttacksToKick ?? 10);
        _attackAbuseMargin = battle?.AttackAbuseMargin ?? 500;
        (_manaBurnPercent, _killRecoverPercent, _hitSpRecover) = (battle?.ManaBurnPercent ?? 100, battle?.KillRecoverPercent ?? 10, battle?.HitSpRecover ?? 5);
        _reflectPercent = battle?.ReflectPercent ?? 100;
        _stealOneIn = Math.Max(1, battle?.StealOneIn ?? 10);
        _skillStealChance = Math.Clamp(battle?.SkillStealChance ?? 80, 0, 100);
        (_berserkAtFullK, _fearAtFullK) = (battle?.BerserkDamageTakenPercent ?? 25, battle?.FearPercent ?? 30);
        AttackBroadcast = battle?.AttackBroadcast ?? AttackBroadcastMode.All;
        var fastToKick = battle?.FastAttacksToKick ?? 50;
        _fastAttackScore = fastToKick > 0 ? MovementValidator.DisconnectScore / fastToKick : 0;
        (_regenScale, _expDoubleFactor) = (battle?.RegenBonusScalePercent ?? 100, battle?.ExpDoubleFactor ?? 2);
        _budgetSize = battle?.HitBudgetSwings ?? (int)HitBudgetSize;
        _budgetRate = 1 + (battle?.HitBudgetMarginPercent ?? 15) / 100.0;
        _budget = _budgetSize;
        _comboSpeeds = _scope.ServiceProvider.GetService<ComboSpeeds>();
        _onlyCopied = _scope.ServiceProvider.GetService<IOnlyCopied>();
        _travel = _scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Portals ?? new PortalOptions();
        _logout = _scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Logout ?? new LogoutOptions();
        _maps = _scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Maps ?? new MapsOptions();
        _channel = _scope.ServiceProvider.GetService<Channels.ChannelInfo>() ?? Channels.ChannelInfo.Default;
        _chat = _scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Chat ?? new ChatOptions();
        _rates = _scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Rates ?? new RatesOptions();
        _partyOptions = _scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Party ?? new PartyOptions();
        _pvpOptions = _scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Pvp ?? new PvpOptions();
        _questOptions = _scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Quests ?? new QuestOptions();
        _belts = _scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Belts ?? new BeltOptions();
        var restart = _scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Restart ?? new RestartOptions();
        _standardRestart = new RestartRule(TimeSpan.FromSeconds(restart.HereSeconds), TimeSpan.FromSeconds(restart.TownSeconds));
        _protectSeconds = Math.Max(0, restart.ProtectSeconds);
        _entryProtectSeconds = Math.Max(0, restart.EntryProtectSeconds);
        _autoTown = TimeSpan.FromSeconds(Math.Max(0, restart.AutoTownSeconds));
        _droppedChatScore = MovementValidator.DisconnectScore / Math.Max(1, _chat.DroppedMessagesToKick);
        Inventory = new Inventory(itemManager, _cacheManager, _itemRepository, player.Id,
            WindowType.INVENTORY, InventoryConstants.DEFAULT_INVENTORY_WIDTH,
            InventoryConstants.DEFAULT_INVENTORY_HEIGHT, InventoryConstants.DEFAULT_INVENTORY_PAGES, _belts.Enabled ? _belts.BagStart : 0);
        ((Inventory)Inventory).BeltAccepts = BeltTakes;
        Inventory.OnSlotChanged += Inventory_OnSlotChanged;
        ((Inventory)Inventory).Written = LookAtQuickBar;
        Player = player;
        RefreshPvpMode();
        HorseRules.AtLogin(Player, _horse); // a horse left outside by a crash is at home, counted to the last save
        if (_writeBehind is not null)
        {
            _writeBehind.PlayerDeadLettered += OnDeadLettered;
            _writeBehind.SessionSuperseded += OnSuperseded;
        }
        Empire = player.Empire;
        PositionX = player.PositionX;
        PositionY = player.PositionY;
        _movement = new MovementValidator(PositionX, PositionY);
        _simulation = serviceProvider.GetService<SimulationThread>();
        if (Inventory is Inventory bag) bag.Holder = this;
        FeatureEvents = serviceProvider.GetService<Features.GameEvents>() ?? new Features.GameEvents();
        QuickSlotBar = ActivatorUtilities.CreateInstance<QuickSlotBar>(_scope.ServiceProvider, this);
        Skills = ActivatorUtilities.CreateInstance<PlayerSkills>(_scope.ServiceProvider, this);

        MovementSpeed = PlayerConstants.DEFAULT_MOVEMENT_SPEED;
        AttackSpeed = PlayerConstants.DEFAULT_ATTACK_SPEED;
        EntityClass = (uint)player.PlayerClass;

        Groups = new List<Guid>();
    }

    /// <summary>Random integer between min and max, both inclusive. Tests replace it to make draws fixed.</summary>
    internal Func<int, int, int> RollInclusive { get; set; } // the entity's Random by default; a test may replace it

    /// <summary>
    /// Max HP/SP as the original: start value + the per-level draws kept on the character + HT (IQ) times the
    /// job's HP per HT (SP per IQ). Nothing is drawn here, so recalculating never changes the result.
    /// </summary>
    public void RecalculateMaxHpSp()
    {
        var job = _jobManager.Get(Player.PlayerClass);
        if (job is null) return;

        Player.MaxHp = job.StartHp + Player.RandomHp + job.HpPerHt * Player.Ht;
        Player.MaxSp = job.StartSp + Player.RandomSp + job.SpPerIq * Player.Iq;
        _maxDirty = true;

        ClampHpSp();
    }

    private void ClampHpSp()
    {
        if (Health > GetPoint(EPoint.MAX_HP)) Health = GetPoint(EPoint.MAX_HP);
        if (Mana > GetPoint(EPoint.MAX_SP)) Mana = GetPoint(EPoint.MAX_SP);
    }

    /// <summary>
    /// Max HP/SP as the original (when the max HP/SP point changes): the real value, plus its percentage
    /// bonus (at most 3500 HP / 800 SP), plus the flat bonus.
    /// </summary>
    private uint MaxWithBonus(uint stored, EApplyType flat, EApplyType percent, long percentCap, long fromStat)
    {
        var real = Math.Max(0, stored + fromStat);
        // the role's life and spirit are flat, after the percent and outside its limit
        var add = Math.Min(percentCap, real * GetBonus(percent) / 100) + GetBonus(flat) +
                  (flat == EApplyType.MAX_HP ? RoleMaxHp : flat == EApplyType.MAX_SP ? RoleMaxSp : 0);
        return (uint)Math.Max(0, real + add);
    }

    /// <summary>
    /// The life or spirit the points of a stat bonus (CON, INT) add or take: as many as the stat moved (up to its 255), times the job's life per
    /// HT or spirit per IQ, so a bonus point is worth what a point of the stat is. 0 without a bonus: nothing looked up on the common path
    /// </summary>
    private long StatPointsMax(bool life)
    {
        if (_jobManager.Get(Player.PlayerClass) is not { } job) return 0;
        var (own, bonus) = life ? (Player.Ht, GetBonus(EApplyType.CON)) : (Player.Iq, GetBonus(EApplyType.INT));
        return bonus == 0 ? 0 : ((long)BodyStat(own, bonus, 0, withHorse: false) - own) * (life ? job.HpPerHt : job.SpPerIq);
    }

    // The final maximum of life and of spirit, bonuses of every kind included, kept: the regeneration, the hits and the points read it all the time. It is worked out again
    // when something it depends on changes, and every writer sets the flag: the bonuses of the equipment and of the affects (where they are rebuilt), the stored
    // maximum and the stats (RecalculateMaxHpSp: level, HT, IQ, reset, load) and the commands that set it by hand (MaxChanged). A test that writes
    // Player.MaxHp, MaxSp, Ht, Iq or PlayerClass directly calls MaxChanged after it; a Debug build checks the kept value on every read
    private bool _maxDirty = true;
    private uint _maxHp, _maxSp;
    private long _maxStamina;

    /// <summary>The stored maximum, the stats or the class were written directly: the final maximum is worked out again at the next read</summary>
    internal void MaxChanged() => _maxDirty = true;

    private void RefreshMax()
    {
        _maxHp = MaxWithBonus(Player.MaxHp, EApplyType.MAX_HP, EApplyType.MAX_HP_PCT, 3500, StatPointsMax(life: true));
        _maxSp = MaxWithBonus(Player.MaxSp, EApplyType.MAX_SP, EApplyType.MAX_SP_PCT, 800, StatPointsMax(life: false));
        _maxStamina = Math.Max(0, _stamina.Base + (long)_stamina.PerVitality * BodyStat(Player.Ht, GetBonus(EApplyType.CON), 0, withHorse: false) + GetBonus(EApplyType.MAX_STAMINA));
        if (Player.Stamina > _maxStamina) Player.Stamina = _maxStamina;
        _maxDirty = false;
    }

    private uint KeptMax(bool life)
    {
        if (_maxDirty) RefreshMax();
#if DEBUG
        var fresh = life
            ? MaxWithBonus(Player.MaxHp, EApplyType.MAX_HP, EApplyType.MAX_HP_PCT, 3500, StatPointsMax(life: true))
            : MaxWithBonus(Player.MaxSp, EApplyType.MAX_SP, EApplyType.MAX_SP_PCT, 800, StatPointsMax(life: false));
        System.Diagnostics.Debug.Assert(fresh == (life ? _maxHp : _maxSp), "the kept maximum is stale: a writer did not call MaxChanged");
#endif
        return life ? _maxHp : _maxSp;
    }

    /// <summary>The lasting bonuses changed (a quest gave one): the sums again, the maxima and the points to the client</summary>
    internal void RefreshLastingBonuses()
    {
        RecalculateEquipmentBonus();
        RecalculateMaxHpSp();
        this.SendPoints();
    }

    /// <summary>
    /// Debug builds: a read of what the tick changes in several steps (a list, a sum) throws on another thread. A player that is not on a map yet
    /// is left out: the load builds him, and no tick has him
    /// </summary>
    [System.Diagnostics.Conditional("DEBUG")]
    internal void AssertReadOnTick(string what)
    {
        if (Map is not null) _simulation?.AssertTick(what);
    }

    /// <summary>Equipment bonus plus affect bonus for one apply type</summary>
    internal int GetBonus(EApplyType applyOn)
    {
        AssertReadOnTick("GetBonus read outside the tick"); // Debug only: the sums are cleared and added again
        return _equipmentBonus[(byte)applyOn] + ElixirBonus(applyOn) + (applyOn == EApplyType.MALL_EXP_BONUS ? TimedExperienceBonus() : GetAffectBonus(applyOn));
    }

    /// <summary>The timed experience bonuses as they count: cut to the limit when read, so the sum kept stays true (docs/design/items/experience-fish.md)</summary>
    private int TimedExperienceBonus()
    {
        var sum = GetAffectBonus(EApplyType.MALL_EXP_BONUS);
        if (sum <= _rates.TimedExpBonusCap) return sum;
        var largest = 0;
        foreach (var affect in _activeAffects)
        {
            if (affect.ApplyOn == EApplyType.MALL_EXP_BONUS) largest = Math.Max(largest, affect.Value);
        }

        return Math.Min(sum, Math.Max(_rates.TimedExpBonusCap, largest));
    }

    /// <summary>
    /// Full recalculation of <see cref="_equipmentBonus"/> from what is worn now, then of the
    /// points that read the equipment (defence, speeds)
    /// </summary>
    private void RecalculateEquipmentBonus()
    {
        Array.Clear(_equipmentBonus);
        _maxDirty = true;
        // the energy crystal (docs/design/items/alchemist.md): the share of the sum of each kind over the pieces, worked out here and never on a hit
        var energy = GetAffectBonus(EApplyType.ENERGY);
        Span<int> energySums = stackalloc int[energy == 0 ? 0 : _equipmentBonus.Length];
        foreach (var slot in Enum.GetValues<EquipmentSlot>())
        {
            var item = Inventory.EquipmentWindow.GetItem(slot);
            if (item is null) continue;
            var proto = _itemManager.GetItem(item.ItemId);
            if (Sash.IsSash(proto))
            {
                Sash.AddBonuses(_itemManager, item, proto!, _equipmentBonus, _sashCap); // its own applies and bonuses differ
                continue;
            }

            AddApplies(proto);
            AddOreBonus(item, proto);
            if (MetinStones.TakesStones(proto))
            {
                foreach (var socket in item.Sockets)
                {
                    if (MetinStones.Stone(_itemManager, socket) is { } stone) AddApplies(stone);
                }
            }

            foreach (var bonus in item.Attributes)
            {
                _equipmentBonus[bonus.Type] += bonus.Value;
            }

            if (energy != 0 && AlchemistRules.Feeds(slot)) AlchemistRules.AddNormalBonuses(item, energySums);
        }

        for (var type = 0; type < energySums.Length; type++)
        {
            _equipmentBonus[type] += AlchemistRules.Share(energySums[type], energy);
        }

        AddCostumeAttrBonus(_equipmentBonus[(byte)EApplyType.COSTUME_ATTR_BONUS]);
        foreach (var quest in Quests.Values) if (quest is Pallasite.Game.Quest.Scripts.ScriptQuest script) script.AddBonuses(_equipmentBonus); // from what he was paid, not from what is worn

        // EApplyType.SKILL packs a skill vnum and a value (not a sum), and EApplyType.NONE is nothing: neither is a bonus here
        _equipmentBonus[(byte)EApplyType.NONE] = 0;
        _equipmentBonus[(byte)EApplyType.SKILL] = 0;
        Array.Clear(_equipmentBonus, ApplyTypes.FirstOwn, ApplyTypes.OwnCount);
        const int pastTheLast = (int)EApplyType.BLEEDING_REDUCE + 1; // between the two: the Lycan's, which are worn
        Array.Clear(_equipmentBonus, pastTheLast, _equipmentBonus.Length - pastTheLast); // the server's own types come from skills, never from what is worn
        // Game:Lycan off: nothing for or against him counts, also what an item kept from when it was on
        if (!_lycanOn) Array.Clear(_equipmentBonus, (int)EApplyType.ATTACK_BONUS_LYCAN, pastTheLast - (int)EApplyType.ATTACK_BONUS_LYCAN);
        _maxDirty = true; // the bonuses are final now
        var hid = _specialGains.HideRank;
        _specialGains = WornSpecialGains(); // the one place that asks what the two special places give, here and not on a kill or a hit
        if (hid != _specialGains.HideRank && Map is not null) this.SendCharacterUpdate(); // the rank goes or comes back at once, also when the cape runs out
        RefreshLoversOfThePair();
        CalculateDefence();
        CalculateMovement();
        CalculateAttackSpeed();
        ClampHpSp();

        // the look kept for the character select (and the hair one for the others, PlayerExtensions.Parts): the
        // body costume over the armour, the hair costume's shape in VALUE3 of its proto and
        // the sash's look (F2-04)
        var equipment = Inventory.EquipmentWindow;
        Player.BodyPart = (equipment.Costume ?? equipment.Body)?.ItemId ?? Player.Shape; // without one, the shape chosen at the create
        Player.HairPart = equipment.Hair is { } hair ? (uint)(_itemManager.GetItem(hair.ItemId)?.Values.ElementAtOrDefault(3) ?? 0) : HairColor;
        Player.SashPart = PlayerExtensions.SashPart(equipment.Sash);
    }

    /// <summary>
    /// EApplyType.COSTUME_ATTR_BONUS (84) as the original: per bonus type, the sum of that type over
    /// the worn costumes' bonuses, and <paramref name="percent"/> % of it on top (rounded down per type)
    /// </summary>
    private void AddCostumeAttrBonus(int percent)
    {
        if (percent == 0) return;
        var equipment = Inventory.EquipmentWindow;
        Span<int> sums = stackalloc int[_equipmentBonus.Length];
        foreach (var costume in (ReadOnlySpan<ItemInstance?>)[equipment.Costume, equipment.Hair, equipment.CostumeWeapon])
        {
            foreach (var bonus in costume?.Attributes ?? [])
            {
                sums[bonus.Type] += bonus.Value;
            }
        }

        for (var type = 0; type < sums.Length; type++)
        {
            _equipmentBonus[type] += sums[type] * percent / 100;
        }
    }

    private void AddApplies(ItemData? proto)
    {
        foreach (var apply in proto?.Applies ?? [])
        {
            _equipmentBonus[apply.Type] += (int)apply.Value;
        }
    }

    /// <summary>
    /// Puts <paramref name="stone"/> in socket <paramref name="socket"/> of <paramref name="target"/> (checked by
    /// <see cref="MetinStones.FreeSocket"/>): 30 % it holds the stone, else a broken stone; one stone is used either
    /// way (<see cref="UseOneOnAsync"/>).
    /// </summary>
    internal async Task<bool> InsertStoneAsync(ItemInstance stone, ItemInstance target, int socket)
    {
        ArgumentNullException.ThrowIfNull(stone);
        ArgumentNullException.ThrowIfNull(target);
        var success = RollInclusive(1, 100) <= MetinStones.SUCCESS_PERCENT;
        var sockets = (int[])target.Sockets.Clone();
        sockets[socket] = success ? (int)stone.ItemId : (int)MetinStones.BROKEN_STONE;
        await UseOneOnAsync(stone, target, sockets, target.Attributes);
        return success;
    }

    /// <summary>
    /// One of <paramref name="used"/> (a stone, a bonus item, a sash) used up on <paramref name="target"/>, which gets
    /// <paramref name="sockets"/> and <paramref name="attributes"/> (new arrays, or its own when nothing changes) and,
    /// if not 0, the vnum <paramref name="vnum"/>; <paramref name="gold"/> is paid for it. Rows and gold go in one
    /// write unit, queued before anything else can throw, so the database gets all or nothing; client and cache
    /// follow only after the commit. A refusal puts items and gold back as they were and throws
    /// <see cref="DeadLetterException"/>.
    /// </summary>
    internal Task UseOneOnAsync(ItemInstance used, ItemInstance target, int[] sockets,
        ItemAttribute[] attributes, uint vnum = 0, uint gold = 0)
    {
        ArgumentNullException.ThrowIfNull(used);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(sockets);
        ArgumentNullException.ThrowIfNull(attributes);
        return RefineAsync([(used, (byte)1)], target, vnum, false, gold, (sockets, attributes));
    }

    /// <summary>
    /// One of <paramref name="used"/> (a skill book) used up: the row is deleted, or saved with one less, and committed
    /// before the client and the cache follow. A refusal leaves the item as it was and throws
    /// <see cref="DeadLetterException"/>, so the caller does nothing either.
    /// </summary>
    /// <param name="affects">the affects as they will be once the item did its work (an affect added or used up),
    /// written in the same unit: a crash never keeps the item's use without its affect, nor the other way</param>
    /// <param name="effect">what the item does to the player (a skill read, a stat reset), in memory: run inside the
    /// unit, and the player row goes in it too, so the database gets the use and its effect together or neither. If it
    /// throws, the unit is dropped (nothing is written) and the counts and <paramref name="undo"/> put memory back</param>
    /// <param name="undo">puts back what <paramref name="effect"/> changed, when the unit is refused</param>
    internal Task UseOneAsync(ItemInstance used, AffectData[]? affects = null, Action? effect = null,
        Action? undo = null) => UseAsync([(used, 1)], affects, effect, undo);

    /// <summary>In a unit: it is written only if this marks the character for a new name (<see cref="WriteBehindQueue.ExpectNoNameMark"/>)</summary>
    internal void ExpectNoNameMark() => _writeBehind?.ExpectNoNameMark(Player.Id, _session);

    private bool HasTrailOfItsOwn(ItemInstance item) =>
        item.Sockets.Any(s => s != 0) || item.Attributes.Any(a => a.Type != 0) ||
        (EItemType?)_itemManager.GetItem(item.ItemId)?.Type is EItemType.METIN or EItemType.SKILLBOOK or EItemType.SKILLFORGET or EItemType.POLYMORPH
            or EItemType.COSTUME or EItemType.WEAPON or EItemType.ARMOR;

    /// <summary>
    /// <see cref="UseOneAsync"/> for several uses of several stacks (prisms for chat links): every row in one write
    /// unit, so the database gets all or nothing; a refusal puts every count back and throws
    /// <see cref="DeadLetterException"/>. Client and cache follow only after the commit.
    /// </summary>
    /// <param name="affects">as in <see cref="UseOneAsync"/>: written in the same unit</param>
    /// <param name="effect">as in <see cref="UseOneAsync"/></param>
    /// <param name="undo">as in <see cref="UseOneAsync"/></param>
    internal async Task UseAsync(IReadOnlyList<(ItemInstance Item, byte Uses)> uses, AffectData[]? affects = null,
        Action? effect = null, Action? undo = null)
    {
        ArgumentNullException.ThrowIfNull(uses);
        // Plain consumables are a total per player; stones, books and items with bonuses or sockets keep a line with their id
        using var move = uses.Any(u => HasTrailOfItsOwn(u.Item)) ? MoveScope.BeginWithLines(MoveReason.Used) : MoveScope.Begin(MoveReason.Used);
        foreach (var (item, _) in uses) Bag.Mark(item);
        try
        {
            await UseMarkedAsync(uses, affects, effect, undo);
        }
        finally
        {
            foreach (var (item, _) in uses) Bag.Unmark(item);
        }
    }

    private async Task UseMarkedAsync(IReadOnlyList<(ItemInstance Item, byte Uses)> uses, AffectData[]? affects,
        Action? effect, Action? undo)
    {
        var counts = new byte[uses.Count];
        for (var i = 0; i < uses.Count; i++)
        {
            ArgumentOutOfRangeException.ThrowIfZero(uses[i].Uses);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(uses[i].Uses, uses[i].Item.Count);
            counts[i] = uses[i].Item.Count;
        }

        var effected = false;
        var committing = false;
        try
        {
            using var unit = BeginCommitUnit(); // put back on any exception below, so nothing of it is written then
            foreach (var (item, use) in uses)
            {
                if (item.Count == use)
                {
                    await _itemRepository.DeleteItemAsync(item); // in the unit: queued, committed with it below
                }
                else
                {
                    item.Count -= use;
                    await _itemRepository.SaveItemToDatabaseAsync(item);
                }
            }

            if (effect is not null)
            {
                effected = true;
                effect();
                SavePlayerSnapshot(); // the player row with the effect, in the unit
            }

            if (affects is not null) QueueAffects(affects);
            committing = true;
            await unit.CommitAsync();
        }
        catch (Exception e)
        {
            if (KnownNotWritten(e, committing, "use of items"))
            {
                for (var i = 0; i < uses.Count; i++) uses[i].Item.Count = counts[i];
                if (effected) undo?.Invoke();
            }

            throw;
        }

        for (var i = 0; i < uses.Count; i++)
        {
            var used = uses[i].Item;
            if (counts[i] == uses[i].Uses)
            {
                ShortcutsGoOn(used);
                RemoveItem(used);
                this.SendRemoveItem(used.Window, (ushort)used.Position);
                await used.DestroyAsync(_cacheManager);
            }
            else
            {
                this.SendItem(used);
            }
        }

        // once the items are gone and the client knows: a callback that touches the bag finds it as it is now
        for (var i = 0; i < uses.Count; i++) RaiseQuestEvent(new(QuestEventKind.Use, uses[i].Item.ItemId, uses[i].Uses));
    }

    /// <summary>One per-level HP/SP draw from the job's range.</summary>
    private (uint Hp, uint Sp) RollLevelGain()
    {
        var job = _jobManager.Get(Player.PlayerClass);
        if (job is null) return (0, 0);

        return ((uint)RollInclusive((int)job.HpPerLevelMin, (int)job.HpPerLevelMax),
            (uint)RollInclusive((int)job.SpPerLevelMin, (int)job.SpPerLevelMax));
    }

    public async Task LoadAsync()
    {
        _loadedAffects = []; // until the read below: nothing saves the affects over what the database has
        if (_writeBehind is not null)
        {
            // Loaded from the database again, so saved again; first what an old dead-lettered session still had
            // queued is discarded (it would be written on top of this load otherwise)
            await _writeBehind.FlushAsync();
            _writeBehind.ForgetDeadLetter(Player.Id, SessionNumber);
        }

        await Inventory.LoadAsync();
        RecalculateEquipmentBonus(); // the load puts the equipment on without OnSlotChanged
        await QuickSlotBar.LoadAsync();
        await LoadShopPricesAsync();
        RecalculateMaxHpSp();
        _savedLife = (Player.Health, Player.Mana);
        _lifeToRestore = true;
        RestoreLife(); // within the maximum without the affects; again once they are back (RestoreAffects)
        await LoadPermGroupsAsync();
        await Skills.LoadAsync();
        // after the flush above: what the last session saved (the logout or the warp) is committed
        var players = _scope.ServiceProvider.GetService<IDbPlayerRepository>();
        _loadedAffects = players is null ? [] : await players.GetAffectsAsync(Player.Id) ?? [];
        var guildManager = _scope.ServiceProvider.GetRequiredService<IGuildManager>();
        Guild = await guildManager.GetGuildForPlayerAsync(Player.Id);
        Player.GuildId = Guild?.Id;
        RefreshPvpMode();
        // the states the last session saved (after the flush above); a quest starts from the one under its id
        var questStates = _scope.ServiceProvider.GetService<IQuestStateRepository>();
        var saved = questStates is null ? null : await questStates.GetAsync(Player.Id);
        _questManager.InitializePlayer(this, saved);
        NoteLoggedOutDead(saved);
        NoteFlagWait(saved);
        RecalculateEquipmentBonus(); // the lasting bonuses come from the quests, which are there now
        RecalculateMaxHpSp();
        if (Player.Stamina <= 0) Player.Stamina = MaxStamina; // a row from before the stamina; a spent one has rested by now
        // the block of duels is kept with the character (a row of the quest states no quest owns)
        if (saved is not null && saved.Any(s => s.QuestId == PvpManager.BlockRow && s.Flags.Any(f => f.Key == PvpManager.BlockFlag && f.Value > 0)))
        {
            _pvp.LoadBlocked(this);
        }
    }

    /// <summary>The horse he rides, which the others see (HorseRules.MountVnum); 0 on foot. One logs in on foot; only a warp keeps him in the saddle (<see cref="RidesThroughWarp"/>)</summary>
    public uint MountVnum { get; private set; }


    /// <summary>Changes the yang and tells the client: the one way for a script that takes or gives yang (the caller saves it)</summary>
    internal void ChangeYang(int delta)
    {
        AddPoint(EPoint.GOLD, delta);
        this.SendPointChange(EPoint.GOLD, delta);
    }

    /// <summary>
    /// Set as he leaves the world (<see cref="World.DespawnPlayerAsync"/>), before he is taken off the horse for the save. It goes with the
    /// session key of the warp, not to the database: only the entry that ends the warp gets him on again, on the same core or another
    /// </summary>
    internal bool RidesThroughWarp;

    private bool _arrivesMounted;

    /// <summary>This entry ends a warp of this character: he came with the key the warp issued, not from the login (a warp that never completed is a login)</summary>
    internal bool ArrivedByWarp => Connection is GameConnection { WarpArrival: { } arrival } && arrival.Character == Player.Id;

    /// <summary>At EnterGame, before the affects are put back: what the warp brought is read once, whichever character it was for</summary>
    internal void TakeWarpArrival()
    {
        if (Connection is not GameConnection game) return;
        _arrivesMounted = ArrivedByWarp && game.WarpArrival!.Value.Riding;
        _arrivesWithLoss = ArrivedByWarp ? game.WarpArrival!.Value.Loss : null;
        game.WarpArrival = null;
    }

    /// <summary>Health and stamina of his horse now, in thousandths of a bar</summary>
    internal (int Health, int Stamina) HorseBars => (HorseRules.Health(Player, UtcNow.UtcDateTime, _horse), HorseRules.Stamina(Player, UtcNow.UtcDateTime, MountVnum != 0, _horse));

    /// <summary>The client's command: gets on his horse. Why not: null if it did. The refusals of the place and the speed are the next pieces. Tick</summary>
    internal Text? GetOnHorse(bool anywhere = false)
    {
        _simulation?.AssertTick();
        if (IsPolymorphed) return Texts.Polymorph.NotNow; // before every other word: the form is why
        if (IsDisabled) return Texts.Horse.CannotMount;
        var hired = Player.HorseLevel == 0;
        if (hired && !Hired) return Texts.Horse.None;
        if (WhyNotMount(hired, toggle: true) is { } why) return why;
        // his own horse is mounted when it is out and within 3 m; the hired one comes with the ticket and the staff's /ride needs none
        if (!hired && !anywhere)
        {
            if (CalledHorse is not { } near) return Texts.Horse.CallFirst;
            if (DistanceTo(near) > HorseEntity.MountDistance) return Texts.Horse.TooFar;
        }

        DismissHorse(); // mounted, the horse is under him: the one he called goes home
        var (_, stamina) = hired ? (3, 3) : HorseBars;
        _rideChangedAt = HitClock;
        _ridingHired = hired;
        if (hired)
        {
            _throwAt = _hiredUntil; // a hired horse has no bars: the end of the ticket is the end of the ride
        }
        else
        {
            HorseRules.Mount(Player, UtcNow.UtcDateTime, _horse);
            var staminaMs = (double)stamina / HorseRules.Full * HorseRules.RideSeconds(Player.HorseLevel, _horse) * 1000;
            _throwAt = HitClock + TimeSpan.FromMilliseconds(Math.Min(staminaMs, HorseRules.LifeMs(Player, UtcNow.UtcDateTime, _horse))); // one event for the first bar to empty, no count on the tick
        }

        MountVnum = HorseRules.MountVnum(Math.Max(Player.HorseLevel, (byte)1), Guild is null ? 0 : Guild.OwnerId == Player.Id ? 2 : 1); // ponytail: the coat is chosen at the mount; a change of guild or of leader shows at the next one
        CalculateDefence(); // the horse's VIT counts above his own
        this.SendCharacterUpdate();
        this.SendPoints(); // the defence and the attack changed: the character window follows at once
        SendHorseState();
        this.SendChatCommand($"horse_speed {_horse.SpeedPercent}"); // the speed of the saddle is an option of the server: only the rider needs it, the others' steps carry a duration
        RaiseQuestEvent(new(QuestEventKind.Mount));
        return null;
    }

    /// <summary>
    /// Every reason he cannot get on now, in one place: the mount by the key and the ticket (which asks before the yang is taken) share it.
    /// <paramref name="toggle"/>: also the two seconds between getting on and off, which a first ride of a ticket does not wait for
    /// </summary>
    private Text? WhyNotMount(bool hired, bool toggle)
    {
        if (MountVnum != 0 || Dead) return Texts.Horse.CannotMount;
        if (IsPolymorphed) return Texts.Polymorph.NotNow;
        // inside a copy, not for the place he keeps for a return while he is in a village
        if (Map is Pallasite.Game.World.Map { TakesHorses: false } || InMatch) return Texts.Horse.NotHere;
        if (PvpHitSecondsAgo < _horse.MountAfterPvpHitSeconds) return Texts.Horse.AfterPvp;
        var (health, stamina) = hired ? (3, 3) : HorseBars;
        if (health == 0) return Texts.Horse.Dead;
        if (stamina == 0) return Texts.Horse.Tired;
        if (WhyNot(Activity.Mount) is { Reason: not Reason.Gone } busy) return busy.Text; // the windows still open from foot (Gone is nobody to read it)
        if (Refinement.IsOpen) return Texts.Refusal.Window;
        return toggle && TooSoonToChange() ? Texts.Horse.TooSoon : null;
    }

    /// <summary>The client's own command (docs/design/characters/horse.md): the kind and the two bars, 0 to 3, for the icon</summary>
    internal void SendHorseState()
    {
        if (_ridingHired)
        {
            this.SendChatCommand("horse_state 1 3 3"); // the level is never 0: it would take the icon away
            return;
        }

        var (health, stamina) = HorseBars;
        var (healthBar, staminaBar) = (HorseRules.HealthBar(health, Player.HorseLevel), HorseRules.StaminaBar(stamina));
        _barsSent = (healthBar, staminaBar);
        this.SendChatCommand($"horse_state {Player.HorseLevel} {healthBar} {staminaBar}");
    }

    private (int Health, int Stamina) _barsSent;
    private TimeSpan _barsCheckedAt;

    /// <summary>
    /// Once a second while he rides: the bars the client shows are sent again when one of them changes level, and only then.
    /// The client's state is a line of text (<c>horse_state</c>); an old client ignores the lines it does not know
    /// </summary>
    private void RefreshHorseBars()
    {
        if (_ridingHired || HitClock - _barsCheckedAt < TimeSpan.FromSeconds(1)) return;
        _barsCheckedAt = HitClock;
        var (health, stamina) = HorseBars;
        if ((HorseRules.HealthBar(health, Player.HorseLevel), HorseRules.StaminaBar(stamina)) != _barsSent) SendHorseState();
    }

    /// <summary>Within reach of an NPC's dialog, on the same map</summary>
    internal bool IsNear(IEntity npc) => npc.Map == Map && DistanceTo(npc) <= PlayerUtils.SashWindow.MAX_DISTANCE;

    /// <summary>The row of a ticket that is running (<see cref="AffectData.Duration"/>: the seconds left), saved with the affects: a journey or a login does not take the horse he paid for</summary>
    internal const uint HiredHorseRow = SavedAffectRows.HiredHorse;

    /// <summary>The seconds a saved ticket row gives back: never more than a ticket lasts, as the mark's row is capped (a row written by hand or by another setting)</summary>
    internal static int HiredSecondsLeft(int saved, HorseOptions options) => Math.Clamp(saved, 1, Math.Max(1, options.TicketSeconds));

    private TimeSpan _hiredUntil = TimeSpan.MinValue;
    private bool _ridingHired;

    /// <summary>A ticket of the Stable Boy is running: the time left goes with him over a warp and a login (clock standing still while he is away), in the saddle only after a warp taken riding</summary>
    internal bool Hired => HitClock < _hiredUntil;

    internal HorseOptions HorseOptions => _horse;

    /// <summary>
    /// The click on the Stable Boy, asked again at the answer: the level, no horse of his own, the yang, a ticket not running (two clicks pay once),
    /// nothing open. The yang is taken and queued in one step with no await, and he is put on the horse. Null: done, else the reason
    /// </summary>
    internal Text? HireHorse(out int argument)
    {
        _simulation?.AssertTick();
        argument = 0;
        if (Dead || Map is null) return Texts.Horse.CannotMount;
        if (GetPoint(EPoint.LEVEL) < _horse.TicketMinLevel)
        {
            argument = _horse.TicketMinLevel;
            return Texts.Horse.TicketLevel;
        }

        if (Player.HorseLevel > 0) return Texts.Horse.TicketOwn;
        if (Hired)
        {
            argument = (int)Math.Ceiling((_hiredUntil - HitClock).TotalMinutes);
            return Texts.Horse.TicketHeld; // no charge: one ticket for the ten minutes
        }

        if (WhyNot(Activity.Mount) is { Reason: not Reason.Gone } || Refinement.IsOpen) return Texts.Horse.TicketBusy;
        if (Player.Gold < _horse.TicketPrice)
        {
            argument = _horse.TicketPrice;
            return Texts.Horse.TicketNoYang;
        }

        if (WhyNotMount(hired: true, toggle: false) is { } refused) return refused; // before the yang: a ticket that cannot be ridden is not sold

        // the yang and the ticket's row are queued as one unit: a crash between the two cannot take the yang and leave no ticket
        using (BeginWriteUnit())
        {
            if (_horse.TicketPrice > 0)
            {
                using (MoveScope.Begin(MoveReason.Quest))
                {
                    ChangeYang(-_horse.TicketPrice);
                    SavePlayerSnapshot(); // queued
                }
            }

            _hiredUntil = HitClock + TimeSpan.FromSeconds(_horse.TicketSeconds);
            SaveAffects(); // queued
        }

        _rideChangedAt = TimeSpan.FromHours(-1); // the two seconds are for those who toggle, not for the first ride of a ticket
        this.SendText(Texts.Horse.TicketBought, Math.Max(1, _horse.TicketSeconds / 60));
        _rideChangedAt = TimeSpan.FromHours(-1);
        GetOnHorse(); // every refusal was asked above
        return null;
    }

    private TimeSpan? _lastPvpHit;

    /// <summary>A hit given to or taken from another player: only that counts for <c>Game:Horse:MountAfterPvpHitSeconds</c> (a monster does not)</summary>
    internal void NotePvpHit() => _lastPvpHit = HitClock;

    internal void NotePvpHit(TimeSpan now) => _lastPvpHit = now;

    private double PvpHitSecondsAgo => _lastPvpHit is { } at ? (HitClock - at).TotalSeconds : double.MaxValue;

    private TimeSpan _rideChangedAt = TimeSpan.FromHours(-1); // not MinValue: the clock minus it would overflow
    private TimeSpan _rideSpeedUntil = TimeSpan.MinValue;
    private TimeSpan _throwAt = TimeSpan.MaxValue;

    /// <summary>When the called horse starves, on the player's clock: one event, not a count on the tick</summary>
    private TimeSpan _horseDiesAt = TimeSpan.MaxValue;

    private readonly Quest.QuestTimers? _questTimers;
    private readonly Quest.DailyReset? _dailyReset;

    /// <summary>His running timers (QM-08): stopped when he leaves the game</summary>
    internal List<Quest.QuestTimers.Timer> Timers { get; } = [];

    /// <summary>Runs <paramref name="work"/> once on the tick after <paramref name="delay"/>; it never runs for a player who left. Tick</summary>
    internal IDisposable StartTimer(TimeSpan delay, Action work)
    {
        _simulation?.AssertTick();
        return LeftTheGame || _questTimers is null ? NoTimer.Instance : _questTimers.Start(delay, work, this);
    }

    /// <summary>The experience missing for the next level (0 at the last one)</summary>
    private uint ExperienceMissing()
    {
        if (AtLastLevel) return 0; // its row of the table may hold a number
        var needed = _experienceManager.GetNeededExperience((byte)GetPoint(EPoint.LEVEL));
        var have = (uint)GetPoint(EPoint.EXPERIENCE);
        return needed > have ? needed - have : 0;
    }

    /// <summary>What a quest pays that gives <paramref name="percent"/> of the missing experience: never above <c>Game:Quests:Limits:MaxExperience</c> (of a quest that comes again, <c>MaxExperienceRepeating</c>)</summary>
    internal uint ExperiencePart(int percent, bool comesAgain = false) => (uint)Math.Min(ExperienceMissing() * (ulong)percent / 100, _questOptions.Limits.ExperienceLimit(comesAgain).Most);

    /// <summary>The same part of all that <paramref name="level"/> needs, whatever his own is</summary>
    internal uint ExperiencePartOf(int level, int percent, bool comesAgain = false) => (uint)Math.Min(_experienceManager.GetNeededExperience((byte)level) * (ulong)percent / 100, _questOptions.Limits.ExperienceLimit(comesAgain).Most);

    /// <summary>The number of the quest day: it goes up at the daily reset (<see cref="Quest.DailyReset"/>)</summary>
    internal int QuestDay => _dailyReset?.Today ?? 0;

    /// <summary>A daily thing saved on <paramref name="savedDay"/> is open again (see <see cref="Quest.DailyReset.IsOpen"/>)</summary>
    internal bool QuestDayIsOpen(int savedDay) => _dailyReset?.IsOpen(savedDay) ?? true;

    private sealed class NoTimer : IDisposable
    {
        public static readonly NoTimer Instance = new();
        public void Dispose() { }
    }

    /// <summary>The seal calls again from this moment (the last call that succeeded plus <see cref="HorseOptions.CallPauseSeconds"/>)</summary>
    private TimeSpan _callAgainAt = TimeSpan.MinValue;

    private bool TooSoonToChange() => HitClock - _rideChangedAt < TimeSpan.FromSeconds(_horse.ToggleSeconds);

    /// <summary>The client's key: gets off, unless he got on a moment ago. Why not: null if he did</summary>
    internal Text? TryGetOffHorse()
    {
        if (MountVnum == 0) return null;
        if (TooSoonToChange()) return Texts.Horse.TooSoon;
        GetOffHorse();
        return null;
    }

    /// <summary>His speed as the movement check takes it: that of the horse in the saddle, and for a moment after he got off (the step under way)</summary>
    internal double FootSpeed => AtWalkersPace ? WalkSpeed(MovementSpeed) : GetRunSpeedPerMs() ?? RunSpeedPerMs(FALLBACK_RUN_ANIMATION_SPEED, MovementSpeed);

    private double WalkSpeed(byte movement) => GetSpeedPerMs(AnimationType.WALK, movement) ?? RunSpeedPerMs(FALLBACK_WALK_ANIMATION_SPEED, movement);

    internal double FootSpeedPerMs => FootSpeed;

    /// <summary>The horse he called with his seal, beside him and following; null if none. Memory only, like the ride</summary>
    internal HorseEntity? CalledHorse { get; private set; }

    /// <summary>
    /// The seal (horse piece 6): calls the horse of a level he has, at the cost of SP by its kind, with the chance of the skill Horse
    /// Summon; the SP goes whether it comes or not. The seal is not used up. Why not: null if it came or if it did not (the dice)
    /// </summary>
    internal Text? CallHorse(out int argument)
    {
        _simulation?.AssertTick();
        argument = 0;
        if (IsPolymorphed) return Texts.Polymorph.NotNow;
        if (Player.HorseLevel == 0) return Texts.Horse.None;
        if (Dead || Map is null || MountVnum != 0) return Texts.Horse.CannotMount;
        if (Map is Pallasite.Game.World.Map { TakesHorses: false } || InMatch) return Texts.Horse.NotHere;
        if (HorseRules.Health(Player, UtcNow.UtcDateTime, _horse) == 0) return Texts.Horse.Dead;
        if (CalledHorse is not null) return Texts.Horse.Here;
        if (HitClock < _callAgainAt) return Texts.Horse.CallWait;
        var cost = HorseRules.CallCost(Player.HorseLevel);
        if (Mana < cost)
        {
            argument = cost;
            return Texts.Horse.NoSp;
        }

        Mana -= cost;
        this.SendPointChange(EPoint.SP, -cost);
        var skill = Skills is PlayerSkills skills ? (int)skills.GetSkillLevel(ESkill.HORSE_SUMMON) : 0;
        if (RollInclusive(1, 100) > HorseRules.CallChance(skill)) return Texts.Horse.DidNotCome;

        SpawnCalledHorse();
        _callAgainAt = HitClock + TimeSpan.FromSeconds(_horse.CallPauseSeconds);
        this.SendText(Texts.Horse.Came);
        return null;
    }

    /// <summary>The called horse stands beside him: its life runs from now. Used by the call and by a new name (no SP, no dice there)</summary>
    private void SpawnCalledHorse()
    {
        var horse = new HorseEntity(_scope.ServiceProvider.GetRequiredService<IAnimationManager>(), _world.GenerateVid(), this, Player.HorseLevel)
        {
            PositionX = PositionX + HorseEntity.StopDistance, PositionY = PositionY, Rotation = Rotation,
        };
        CalledHorse = horse;
        HorseRules.Mount(Player, UtcNow.UtcDateTime, _horse); // outside, the hours of its life run, ridden or following
        _horseDiesAt = HitClock + TimeSpan.FromMilliseconds(HorseRules.LifeMs(Player, UtcNow.UtcDateTime, _horse));
        SavePlayerSnapshot(); // queued: the clock is on the row from now, as it is when he mounts
        horse.Asked = Map;
        Map?.SpawnEntity(horse);
    }

    /// <summary>Sends the called horse home: logout, a map change, death, a copy, getting on and the key. Tick</summary>
    internal void DismissHorse()
    {
        if (CalledHorse is not { } horse) return;
        CalledHorse = null;
        _horseDiesAt = TimeSpan.MaxValue;
        if (MountVnum == 0) HorseRules.Dismount(Player, UtcNow.UtcDateTime, _horse, riding: false); // home: the bars as they are, no time counts there
        (horse.Map ?? horse.Asked)?.DespawnEntity(horse); // not taken in yet: the map takes in its spawns before its removals, so it enters and leaves in one update
    }

    protected override uint StepRace => PolymorphVnum != 0 ? PolymorphVnum : (uint)ClassRules.MotionLook(Player.PlayerClass);

    // in the saddle the bonus of speed does not count (see the movement check) and the step takes the horse's time: what is
    // told to the others, and where the server puts him between steps, is what the client does. Not the grace after getting off: that step is on foot
    protected override byte StepMovementSpeed => StepSpeedPercent > 100 ? Math.Min(MovementSpeed, PlayerConstants.DEFAULT_MOVEMENT_SPEED) : MovementSpeed;

    protected override int StepSpeedPercent => MountVnum != 0 ? _horse.SpeedPercent : 100;

    private double SpeedFactor => MountVnum != 0 || HitClock < _rideSpeedUntil ? _horse.SpeedPercent / 100.0 : 1.0;

    /// <summary>Gets off: the bars as they are now are kept and the horse goes home. Also at a map change and a logout. Tick</summary>
    internal void GetOffHorse()
    {
        if (MountVnum == 0) return;
        if (!_ridingHired) HorseRules.Dismount(Player, UtcNow.UtcDateTime, _horse);
        _ridingHired = false;
        MountVnum = 0;
        RaiseQuestEvent(new(QuestEventKind.Dismount));
        CalculateDefence();
        _movement.Cap(FootSpeed * MovementValidator.BurstMs); // what a walker may have, from this moment
        _throwAt = TimeSpan.MaxValue;
        _rideChangedAt = HitClock;
        _rideSpeedUntil = HitClock + TimeSpan.FromMilliseconds(_horse.StepGraceMs);
        if (!LeftTheGame)
        {
            this.SendCharacterUpdate();
            this.SendPoints(); // every way off goes through here (key, click, death, no stamina, form, warp, place): the window follows
            this.SendChatCommand("hide_horse_state");
        }
    }

    /// <summary>Staff: gives the horse of a level (0 takes it away) with full bars</summary>
    internal void GiveHorse(byte level)
    {
        GetOffHorse();
        SetHorseData(level);
        CalculateDefence(); // the horse's VIT counts in the saddle: the level changes under him, the defence follows
    }

    /// <summary>The horse's row alone: level, full bars, none out. For a write unit; the dismount (<see cref="GiveHorse"/>) comes after it</summary>
    internal void SetHorseData(byte level)
    {
        Player.HorseLevel = level;
        (Player.HorseHealth, Player.HorseStamina) = level == 0 ? (0, 0) : (HorseRules.MaxHealth(level), HorseRules.Full);
        (Player.HorseOutSince, Player.HorseStaminaAt, Player.HorseOutMs) = (null, null, 0);
    }

    /// <summary>In a duel right now (the market is not used)</summary>
    internal bool InDuel => _pvp.IsDueling(this);

    /// <summary>In a match of an arena (any state of it)</summary>
    internal bool InMatch => _pvp.InMatch(this);

    /// <summary>The pair of this character (docs/design/social/marriage.md); null when he has none. Set when he enters, dropped when he leaves</summary>
    internal Marriages.MarriageView? Marriage { get; set; }

    /// <summary>False from his entry until his pair has been read: until then a null <see cref="Marriage"/> says nothing</summary>
    internal bool MarriageRead { get; set; }

    /// <summary>He asks for something that depends on his pair before it is read: told to try again, and true</summary>
    internal bool RefuseUnreadMarriage()
    {
        if (MarriageRead) return false;
        this.SendText(Texts.Marriage.NotReadYet);
        return true;
    }

    /// <summary>In a match from the waiting to the end of the last round</summary>
    internal bool InRound => _pvp.InRound(this);

    /// <summary>Milliseconds since this player last hit or was hit (a very large number when never)</summary>
    internal long MsSinceLastHit
    {
        get
        {
            var last = Math.Max(_lastDamagedTick, _lastHitDealtTick);
            return last == 0 ? long.MaxValue : Environment.TickCount64 - last;
        }
    }

    internal void NoteHitDealt()
    {
        _lastHitDealtTick = Environment.TickCount64;
    }

    // what the natural recovery looks at (on HitClock): a blow of his own, any step or other act, a blow he took
    private TimeSpan _lastAttackAt = Never, _lastActAt = Never;
    private static readonly TimeSpan Never = TimeSpan.FromDays(-100_000); // long before any clock, and far from the overflow of a subtraction

    /// <summary>A blow, a combo step, a shot or an attacking skill of his own: the smallest recovery</summary>
    internal void NoteAttack() => NoteAttack(HitClock);

    internal void NoteAttack(TimeSpan now) => _lastAttackAt = _lastActAt = now;

    /// <summary>A step, a skill that is not an attack, or a blow received: it counts as moving</summary>
    internal void NoteAct() => _lastActAt = HitClock;

    internal void NoteAct(TimeSpan now) => _lastActAt = now;

    internal RecoveryState RecoveryNow()
    {
        var now = HitClock;
        if (now - _lastAttackAt < NaturalRecovery.Memory) return RecoveryState.Attacking;
        return now - _lastActAt < NaturalRecovery.Memory ? RecoveryState.Moving : RecoveryState.Resting;
    }

    /// <summary>The shaman and the sura of the black path recover spirit by the larger table</summary>
    private bool RecoversSpiritByMagic =>
        Player.PlayerClass.GetClass() == EPlayerClass.SHAMAN ||
        (Player.PlayerClass.GetClass() == EPlayerClass.SURA && Player.SkillGroup == ESkillGroup.BRANCH_B);

    /// <summary>The affect that spares the loss of experience at a death (an item of the mall; the original's number 511, named in our words)</summary>
    internal const uint NoDeathLossAffect = 511;

    /// <summary>A monster killed this character and the experience it takes has not been settled yet: it is, when he restarts on the spot or leaves the game dead</summary>
    private bool _lossDue;

    /// <summary>What the death settled at a warp has to say where he arrives (<see cref="TellLoss"/>)</summary>
    private long? _lossOnTheWay;

    /// <summary>The same, brought by the warp that ends at this entry</summary>
    private long? _arrivesWithLoss;

    /// <summary>The words of a settled death: the experience it took, 0 for none, -1 for a loss the affect spared</summary>
    private void TellLoss(long lost)
    {
        if (lost > 0) this.SendText(Texts.Combat.DeathLost, lost);
        else this.SendText(lost == 0 ? Texts.Combat.DeathNothingLost : Texts.Combat.DeathProtected);
    }

    /// <summary>A death now could take experience: the rule is on, the level is one that loses, there is a next level and the share is not 0 (the draw is not asked)</summary>
    private bool DeathMayCost()
    {
        var settings = _scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Death ?? new DeathOptions();
        var level = (byte)GetPoint(EPoint.LEVEL);
        var needed = _experienceManager.GetNeededExperience(level);
        if (!settings.Enabled || level < settings.MinLevel || needed == 0) return false;
        if (_experienceManager.MaxLevel > 0 && level >= _experienceManager.MaxLevel) return false;
        var dungeon = Map is Map { Rules: { } rules } ? rules.DeathLossPercent : null;
        return settings.ShareAt(level) > 0 && settings.CapBase > 0 && (dungeon ?? 100) > 0 && GetPoint(EPoint.EXPERIENCE) > 0;
    }

    /// <summary>
    /// The experience a death by a monster takes (<c>Game:Death</c>, docs/design/characters/game-loop-and-balance.md 2.5): once for each death that
    /// asked for it, when he restarts on the spot. One death in <c>OneIn</c>; never below <c>MinLevel</c>, at the top level, by a player, in a duel,
    /// a war or a match; the share of what the level needs, capped; the experience of the level goes to 0 at most. The effect that spares it is used
    /// up only when there would have been a loss. A dungeon's file may keep a share of it, or none.
    /// </summary>
    internal void SettleDeathLoss(bool tell = true)
    {
        if (!_lossDue) return;
        _lossDue = false;
        var settings = _scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Death ?? new DeathOptions();
        var level = (byte)GetPoint(EPoint.LEVEL);
        var needed = _experienceManager.GetNeededExperience(level);
        if (!settings.Enabled || level < settings.MinLevel) return;
        // the highest level: no level to lose experience of, and no word either. Without a table (MaxLevel 0) no level is the last one
        if (needed == 0 || (_experienceManager.MaxLevel > 0 && level >= _experienceManager.MaxLevel)) return;
        var dungeon = Map is Map { Rules: { } rules } ? rules.DeathLossPercent : null;
        var before = GetPoint(EPoint.EXPERIENCE);
#pragma warning disable CA5394 // the draw of a loss is a game draw, as the rest of the combat
        var lost = Random.Next(settings.OneIn) == 0 ? settings.Lost(needed, before, _rates.ExpRateFor(level), dungeon ?? 100, level) : 0;
#pragma warning restore CA5394
        if (lost > 0 && settings.Halves(HasUniqueItemEquipped, _special.ClassicItems)) lost /= 2; // after the cap; the text and the loss are this number
        if (lost == 0)
        {
            if (tell) TellLoss(0);
            else _lossOnTheWay = 0;
            return;
        }

        // the effect is used up only by a loss it spares
        if (RemoveAffects(NoDeathLossAffect))
        {
            if (tell) TellLoss(-1);
            else _lossOnTheWay = -1;
            return;
        }

        AddPoint(EPoint.EXPERIENCE, -(int)Math.Min(lost, int.MaxValue));
        if (!tell)
        {
            _lossOnTheWay = lost;
            return;
        }

        this.SendPointChange(EPoint.EXPERIENCE, (long)GetPoint(EPoint.EXPERIENCE) - before);
        TellLoss(lost);
    }

    /// <summary>
    /// A duel with someone who is on this map and in sight: a duel kept open by two accounts, with the partner somewhere else, spares nothing
    /// </summary>
    private bool DuelsInSight()
    {
        foreach (var entity in NearbyEntities)
        {
            if (entity is PlayerEntity other && other != this && !other.IsHiddenFrom(this) && _pvp.InDuel(this, other)) return true;
        }

        return false;
    }

    internal static readonly TimeSpan SafeZoneNoticeInterval = TimeSpan.FromSeconds(3);
    private TimeSpan? _lastSafeZoneNotice;

    /// <summary>Tells this player that hitting another is not allowed here, once per <see cref="SafeZoneNoticeInterval"/></summary>
    internal void NoticeSafeZone()
    {
        var now = HitClock;
        if (_lastSafeZoneNotice is { } last && now - last < SafeZoneNoticeInterval) return;
        _lastSafeZoneNotice = now;
        this.SendText(Texts.Combat.SafeZone);
    }

    private protected override (bool Allowed, bool Refused) AskAtTheGift(PlayerEntity giver)
    {
        var may = _pvp.CanAttack(giver, this);
        return (may && !_pvp.IsFight(giver.Player.Id, Player.Id) && !_pvp.AtWar(giver, this), !may);
    }

    public override int Damage(IEntity? attacker, EDamageType damageType, int damage)
    {
        // every hit on a player ends here (melee, range, and later skills and area), so the duel check lives here
        // the zone first: a refused hit must not keep a duel alive
        // one look at the match, the war and the modes gives the answer and whether the hit marks the attacker
        var marks = false;
        if (Invisible) return -1; // one who watches is no part of the game: no hit, no area, no poison
        if (attacker is IPlayerEntity hitter && (InSafeZone(hitter.Map == Map ? hitter : this, this) || (!_pvp.CanAttack(hitter, this, out marks) && !BitingAsGiven)))
        {
            return -1;
        }

        // the one place an accepted hit marks its attacker (CanAttack only answers)
        if (marks && attacker is PlayerEntity marker) marker.Mark();
        _lastDamagedTick = Environment.TickCount64;
        if (attacker is MonsterEntity) NoteMonsterFight();
        var wasDead = Dead;
        var wasMarked = Marked; // the death clears the mark
        var dealt = base.Damage(attacker, damageType, damage);
        if (!wasDead && Dead && attacker is IPlayerEntity killer)
        {
            // a death in a match is no duel death, no war point, no murder and no alignment
            if (_pvp.InMatch(this)) return dealt;
            // a duel death scores nothing for a war; a war kill is no murder, and neither is any death on the map of a war
            var duel = _pvp.Died(this, killer);
            var war = !duel && (_pvp.WarKill(killer, this) || OnWarCopy);
            // a marked victim's death costs nothing, as a duel's
            PunishMurder(killer, duel: duel || war || wasMarked);
            if (!duel && !war) LoseItemsAtDeath();
            // a copy's own rule wins wholly (a dungeon's limit on deaths); the war's holds in the open world
            if (war && CopyPlace?.Restart is null) Restart = _pvp.WarRestart(Restart);
        }
        else if (!wasDead && Dead && damageType != EDamageType.FIRE) // a death by a monster's fire takes nothing
        {
            // a monster killed him; a duel, a war or a match takes no experience even when a monster gives the last blow
            _lossDue = !DuelsInSight() && !_pvp.InWar(this) && !_pvp.InMatch(this) && !OnWarCopy;
            if (_lossDue && DeathMayCost()) this.SendText(Texts.Combat.DeathMayCost); // told only when it can
            if (_lossDue) LoseItemsAtDeath();
        }

        return dealt;
    }

    /// <summary>
    /// The original's death rule for a player killed by a player: killing one of the same empire outside a
    /// duel, who has no negative alignment, costs 20000, unless the roll spares it (32 %, or 19 % for a killer
    /// with a negative alignment). In a party, the members near the killer (him included) share it.
    /// </summary>
    // ponytail: no three-way war yet; it would make a death no murder too
    internal void PunishMurder(IPlayerEntity killer, bool duel)
    {
        // the shown ranks decide whether it is a murder and the chance to be spared; what is lost comes off the real rank
        if (!AlignmentRules.IsMurder(killer.Empire == Empire, duel, PvpManager.SeenAlignment(this))) return;
        if (AlignmentRules.Spared(RollInclusive(1, 100), PvpManager.SeenAlignment(killer)))
        {
            killer.SendText(Texts.Combat.RankSpared);
            return;
        }

        var near = new List<IPlayerEntity>();
        foreach (var member in killer.Party?.Members ?? [])
        {
            var online = _world.GetPlayerByPid(member.Id);
            if (online is null || online.Map != killer.Map) continue;
            if (MathUtils.DistanceApprox(online.PositionX - killer.PositionX, online.PositionY - killer.PositionY)
                >= AlignmentRules.PartyRange) continue;
            near.Add(online);
        }

        if (near.Count == 0)
        {
            killer.AddAlignment(AlignmentRules.MurderPenalty);
            return;
        }

        var share = AlignmentRules.PartyShare(near.Count);
        foreach (var member in near) member.AddAlignment(share);
    }

    // S2-68: until when this player counts as taking part in the fights of its party, on HitClock; never saved, and the entity ends with the map and the game
    private TimeSpan _takesPartUntil = TimeSpan.MinValue;
    private bool _toldNotTakingPart;

    // Until when the time without taking part is not told: it counts from coming to this map or copy, or joining the party. He shares nothing meanwhile
    private TimeSpan _arrivedUntil = TimeSpan.MinValue;

    /// <summary>He came to this map or copy, or joined the party, now: "you have not taken part for two minutes" cannot be true before the two minutes pass</summary>
    internal void JustArrived() => _arrivedUntil = HitClock + TimeSpan.FromSeconds(_rates.PartyTakePartSeconds);

    /// <summary>
    /// The player did something that takes part in a fight: it counts for <paramref name="seconds"/> (the setting by default), or the
    /// time it already had if that is later. Tick only, no allocation
    /// </summary>
    internal void TookPart(int seconds = -1)
    {
        var until = HitClock + TimeSpan.FromSeconds(seconds < 0 ? _rates.PartyTakePartSeconds : seconds);
        if (until > _takesPartUntil) _takesPartUntil = until;
        _toldNotTakingPart = false;
    }

    /// <summary>The player dealt damage, healed or blessed a member: the dungeon's prize counts the phases in which that happened (<see cref="Place.Work"/>)</summary>
    internal void Acted()
    {
        if (CopyPlace is not { } place) return;
        place.Map.Rules?.Acted();
    }

    /// <summary>Points of life that this player dealt to a monster, took from one, or gave back to a member: what the prize of a dungeon asks of a phase (<see cref="Place.Work"/>)</summary>
    internal void Worked(long points)
    {
        if (points > 0 && CopyPlace is { } place)
        {
            place.Work += points;
            place.Acts++;
        }
    }

    /// <summary>A strengthening or a cleansing on a member of the party (<see cref="Place.Casts"/>)</summary>
    internal void Cast()
    {
        if (CopyPlace is { } place) place.Casts++;
    }

    /// <summary>Changing map and leaving the game forget it (dying does not)</summary>
    internal void ForgetTakingPart()
    {
        _takesPartUntil = TimeSpan.MinValue;
        _arrivedUntil = TimeSpan.MinValue;
        _toldNotTakingPart = false;
    }

    /// <summary>A blessing on another member counts for its duration, at least the usual time and at most the longest one</summary>
    internal void TookPartByBlessing(int durationSeconds) =>
        TookPart(Math.Clamp(durationSeconds, _rates.PartyTakePartSeconds, Math.Max(_rates.PartyTakePartSeconds, _rates.PartyBlessingMaxSeconds)));

    /// <summary>Takes part now (the one function that the party and the dungeons ask), with the rule on; with it off everybody does</summary>
    internal bool IsTakingPart => _rates.PartyTakePartSeconds <= 0 || HitClock <= _takesPartUntil;

    /// <summary>The party bonus in percent for <paramref name="sharing"/> members: the configured one, and the bonus of the time together (once, after <c>Game:Rates:PartyTimeBonusMinutes</c>)</summary>
    internal int PartyBonusPercent(int sharing, PartyData? party) =>
        _rates.PartyBonusFor(sharing) + (party is not null ? _rates.PartyTimeBonusFor(UtcNow - party.CreatedAt) : 0);

    /// <summary>
    /// Who shares the experience of a kill by this player: the killer and each online party member alive, on the
    /// same map and within <see cref="PartyExperience.Range"/> of the victim.
    /// </summary>
    internal int NearPartyMembers(IEntity victim, PlayerEntity?[] into)
    {
        into[0] = this;
        var count = 1;
        var members = Party?.Members;
        var mates = members is null ? null : MatesOf(members);
        for (var i = 0; mates is not null && i < mates.Length && count < into.Length; i++) // no foreach: its enumerator allocates
        {
            if (mates[i] is not { LeftTheGame: false } other || ReferenceEquals(other, this) || other.Dead || other.Map != Map) continue;
            if (MathUtils.DistanceApprox(other.PositionX - victim.PositionX, other.PositionY - victim.PositionY)
                >= PartyExperience.Range) continue;
            if (!other.IsTakingPart)
            {
                if (!other._toldNotTakingPart && HitClock > other._arrivedUntil)
                {
                    other._toldNotTakingPart = true; // once, until it takes part again
                    other.SendText(Texts.Party.NotTakingPart, _rates.PartyTakePartSeconds / 60);
                }

                continue;
            }

            into[count++] = other;
        }

        return count;
    }

    /// <summary>The attack the role of attacker gives, as of the last look (<see cref="LookAtRole"/>); read on each hit, nothing is worked out</summary>
    internal int PartyBonus => PartyAttackBonus();

    protected override int PartyAttackBonus() => _role == PartyRoles.AttackerState ? _roleValue : 0;

    /// <summary>
    /// The party's leader as an online entity: from the members' entities kept on this player (no lock of the world for each hit); off the tick,
    /// which must not fill them, from the world as before
    /// </summary>
    private PlayerEntity? LeaderOf(PartyData party)
    {
        if (_simulation is { IsRunning: true, IsCurrent: false }) return FindOnline(party.LeaderId);
        var members = party.Members;
        var mates = MatesOf(members);
        for (var i = 0; i < mates.Length; i++)
        {
            if (members[i].Id == party.LeaderId) return mates[i];
        }

        return null;
    }

    /// <summary>A player of this world by its character id (null: not online)</summary>
    internal PlayerEntity? FindOnline(uint playerId) => _world.GetPlayerByPid(playerId) as PlayerEntity;

    private PlayerEntity?[]? _nearBuffer;

    /// <summary>The members near a kill, reused by every kill of this player (the tick is one thread)</summary>
    internal PlayerEntity?[] NearBuffer => _nearBuffer ??= new PlayerEntity?[PartyData.MaxMembers];

    public async Task ReloadPermissionsAsync()
    {
        var repository = _scope.ServiceProvider.GetRequiredService<ICommandPermissionRepository>();
        PermissionsRead(await repository.GetGroupsForPlayerAsync(Player.Id));
    }

    private async Task LoadPermGroupsAsync()
    {
        var commandPermissionRepository = _scope.ServiceProvider.GetRequiredService<ICommandPermissionRepository>();
        var playerId = Player.Id;

        var groups = await commandPermissionRepository.GetGroupsForPlayerAsync(playerId);

        foreach (var group in groups)
        {
            Groups.Add(group);
        }
    }

    public T? GetQuestInstance<T>() where T : class, IQuest
    {
        var id = typeof(T).FullName;
        if (id is null)
        {
            return default;
        }

        return Quests.TryGetValue(id, out var quest) ? (T)quest : default; // none if the quests were not loaded
    }

    private void Warp(Coordinates position) => Warp((int)position.X, (int)position.Y);

    private void Warp(int x, int y) => Warp(x, y, entering: false);

    /// <summary>The way into a copy: the warp to its entry. The place was given before, and the saves already write the exit</summary>
    internal void EnterCopy(int x, int y) => Warp(x, y, entering: true);

    /// <summary>Onto an open first floor of a dungeon, by its guard: its map refuses every other road (<see cref="IOnlyCopied"/>)</summary>
    internal void EnterFloor(int x, int y) => Warp(x, y, entering: true);

    /// <summary>A staff summons (<c>/tphere</c>): he goes where the staff is, a map that is not open as well. Only that command calls it</summary>
    internal void Summon(int x, int y) => Warp(x, y, entering: false, trusted: true);

    /// <param name="x">Where to</param>
    /// <param name="y">Where to</param>
    /// <param name="entering">The way into a copy: no map is refused, the server's own</param>
    /// <param name="trusted">The server's own way (the exit of a copy, a staff summons): a map that is not open does not refuse it</param>
    /// <param name="core">Another channel's core for that place; null: this channel's own</param>
    private void Warp(int x, int y, bool entering, bool trusted = false, CoreHost? core = null)
    {
        // S1-60: the position is the tick's, and the tick never waits for the session key nor the database
        if (QueuesForTheTick && !_simulation!.IsCurrent)
        {
            _simulation.Posted.Enqueue(() => Warp(x, y, entering, trusted, core));
            return;
        }

        if (LeftTheGame)
        {
            // S1-135: the close ran first (this was posted to the tick): the player was saved and left the world
            LogWarpDropped();
            return;
        }

        if (WarpTo is not null) return; // one warp at a time: this one is on its way out already

        var host = core ?? _world.GetMapHost(x, y);
        if (host.Port == 0)
        {
            // no core has a map there: it does not exist, or the core of that map has not registered yet. Either way
            // there is nowhere to send the player: it stays where it is, and nothing of it changes
            _logger.LogWarning("Warp of {Name} to {X}|{Y} refused: no core has a map there (yet)", Name, x, y);
            this.SendText(Texts.Travel.CannotTravel);
            return;
        }

        // a map that is not open (Game:Maps:Closed): any way in ends here, as the base map of a dungeon below. The copy of one is entered as the server does (entering)
        if (!entering && !trusted && _world.GetMapAt((uint)x, (uint)y) is { } closed && !MayEnter(closed.Name))
        {
            this.SendText(Texts.Travel.MapClosed);
            return;
        }

        // the one place where every way to another map ends (a portal, an NPC, a quest, an item, /goto, a teleport): the base map of a dungeon only exists
        // to be copied. Staff go anywhere; the way into a copy is the server's own (entering). It works where the map is on this process (another
        // process is a RemoteMap here): the login of a character saved on a base map is what holds there (World.SpawnEntity). Who is in a copy is
        // asked as everybody: the exit of a dungeon is never on a base map (DungeonManager.Validate)
        if (!entering && Groups.Count == 0 && _onlyCopied is { } copied &&
            _world.GetMapAt((uint)x, (uint)y) is Map target && copied.IsOnlyCopied(target.Name))
        {
            _logger.LogWarning("Warp of {Name} to {Map} refused: it only exists to be copied", Name, target.Name);
            this.SendText(Texts.Travel.CannotTravel);
            return;
        }

        // any warp that is not the way in ends the place (a staff warp, the way out): the saves write where the player goes
        if (!entering && CopyPlace is not null)
        {
            (_world as World)?.RemovePlace(Player.Id);
            CopyPlace = null;
            Restart = _standardRestart; // the copy's rule ends with the way out: its points are inside the copy
        }

        LetKeysFall(); // any way out of where he stands: before the warp's save
        _logger.LogInformation("Warp!");
        ClearFlyTargets();
        TakeCompassArrowAway(); // it pointed at a place of the map he leaves
        var packet = new Warp
        {
            PositionX = x,
            PositionY = y,
            ServerAddress = BitConverter.ToInt32(host.Ip.GetAddressBytes()),
            ServerPort = host.Port
        };

        // The position stays where the player is seen until it leaves (it may still be walking); every save from now
        // on writes the destination (SyncRow)
        WarpTo = (x, y);

        // Never waited for here (S1-02): the caller goes on and the rest runs on the tick, between its awaits
        _ = RunOnTheTickAsync(() => WarpAsync(packet));
    }

    private async Task WarpAsync(Warp packet)
    {
        Storage.Close(this);
        CancelTrade(TradeEnd.Left); // the trade ends before the first await: the warp saves the character a moment later
        // A warp called inside a write unit (BeginWriteUnit) must not take that unit along: it is closed when the
        // logout save runs, and what the save queued into it would never reach the queue
        _writeBehind?.DetachUnit();
        await Task.Yield(); // lets the caller end: it can be the handler waited for below
        // What a handler of this player began is saved with it. No other starts: GameConnection drops the packets.
        // A packet handler; a quest it started is not waited for
        await WaitForHandlersAsync();
        Warping = LeaveAndWarpAsync(packet);
    }

    /// <summary>
    /// Leaves the world as every other way out does, and only when everything of the player is committed issues the
    /// session key and sends the Warp: the client reconnects with that key right away and the destination core reads
    /// the player from the database, while this core writes nothing of it any more. A save that fails ends the session
    /// without a Warp; the client that is gone meanwhile gets no key. Never throws.
    /// </summary>
    private async Task LeaveAndWarpAsync(Warp packet)
    {
        await Task.Yield(); // Warping is set before anything else: a close waits for it
        if (LeftTheGame)
        {
            // another way out began first (S1-135): as in the original, a character without its connection cannot warp
            WarpTo = null;
            LogWarpDropped();
            return;
        }

        try
        {
            await _world.DespawnPlayerAsync(this);
            if (!_saved && SpawnedOn is null)
            {
                await SavePlayerCommittedAsync(); // never placed in the world: only the destination is new
                _saved = true;
            }

            _handedOver = true;
            if (_writeBehind is not null) await _writeBehind.FlushAsync(); // what the tick queued during the save
            if (!_saved || _deadLettered) throw new InvalidOperationException("The player was not saved");

            if (!ConnectionClosed)
            {
                await _cacheManager.ReissueSessionKeyForWarpAsync(Connection, Player.Id, RidesThroughWarp, StaffWatching, _lossOnTheWay,
                    _toChannel != 0 ? _toChannel : _channel.Id);
                if (!ConnectionClosed)
                {
                    Connection.Send(packet);
                    return;
                }

                // the client never gets the Warp, so nobody may log in with that key
                Connection.WarpPending = false;
                await _cacheManager.Server.DelAsync($"token:{Connection.SessionKey}");
            }

            LogWarpDropped();
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Warp of {Name} failed", Name);
            Connection.WarpPending = false; // no Warp was sent: the close frees the account
            CloseConnection();
        }
    }

    private bool ConnectionClosed => Connection is Core.Networking.Connection { IsClosed: true };

    private void LogWarpDropped() =>
        _logger.LogInformation("Warp of {Name} dropped: the player already left the world", Name);

    public void Move(Coordinates position) => Move((int)position.X, (int)position.Y);

    public void Teleport(int x, int y) => Warp(x, y);

    public override void Move(int x, int y)
    {
        if (Map is null) return;
        if (PositionX == x && PositionY == y) return;

        if (!Map.IsPositionInside(x, y))
        {
            Warp(x, y);
            return;
        }

        if (Map is Map localMap &&
            localMap.IsAttr(new Coordinates((uint)x, (uint)y), EMapAttributes.BLOCK | EMapAttributes.OBJECT))
        {
            _logger.LogDebug(
                "Not allowed to move character {Name} to map position ({X}, {Y}) with attributes Block or Object", Name,
                x, y);
            return;
        }

        // S1-60: the position is the tick's. Off the tick (a command, the restart) the placement waits for it,
        // and the tick shows the character again there (the caller already showed it where it was)
        if (QueuesForTheTick && !_simulation!.IsCurrent)
        {
            if (!QueueForTheTick(new PlayerInbox.Item(null, x, y)))
            {
                _logger.LogWarning("Placement of {Name} at ({X}, {Y}) dropped: its queue for the tick is full", Name,
                    x, y);
            }

            return;
        }

        PlaceAt(x, y);
    }

    /// <summary>
    /// Runs an action on the tick (S1-60): now if this is the tick or none runs, else posted to it. For rare work from
    /// any thread (commands); a packet of this player's own goes through <see cref="QueueForTheTick"/>.
    /// </summary>
    internal void RunOnTheTick(Action action)
    {
        if (QueuesForTheTick && !_simulation!.IsCurrent) _simulation.Posted.Enqueue(action);
        else action();
    }

    private bool _closedForDroppedPackets;

    /// <summary>
    /// S2-35: a packet of this player was dropped over the packet limits (on its read loop): worth
    /// <paramref name="points"/> on the abuse counter, which is the tick's. Allocates, but only for a dropped packet.
    /// </summary>
    internal void AddDroppedPacketAbuse(double points) => RunOnTheTick(() =>
    {
        // the drops queued before the close still come: one close, one log
        if (_closedForDroppedPackets) return;
        if (_movement.AddAbuse(Connection.Server.Clock.Elapsed.TotalMilliseconds, points))
        {
            _closedForDroppedPackets = true;
            _logger.LogWarning("Closing the connection of {Name}: packets over the limit too often", Name);
            CloseConnection();
        }
    });

    /// <summary>
    /// The rest of the connection's packets (items, chat and the commands, the entry into the game): on the tick
    /// (S1-60 step 3), see <see cref="SimulationThread.RunAsync"/>
    /// </summary>
    internal Task RunOnTheTickAsync(Func<Task> work) => _simulation is null ? work() : _simulation.RunAsync(work);

    /// <summary>The player's connection only (one producer): false if its queue is full</summary>
    internal bool QueueForTheTick(in PlayerInbox.Item item)
    {
        if (!Inbox.TryEnqueue(item)) return false;
        if (Inbox.TrySchedule()) _simulation!.Pending.Enqueue(this);
        return true;
    }

    /// <summary>
    /// Closes the connection, but not on the tick: Close runs the start of OnCloseAsync (ping, Redis, despawn) on
    /// the calling thread (rule 2)
    /// </summary>
    internal void CloseConnection()
    {
        _closeAsked = true;
        if (_simulation?.IsCurrent == true)
        {
            ThreadPool.UnsafeQueueUserWorkItem(static c => c.Close(), Connection, preferLocal: false);
        }
        else
        {
            Connection.Close();
        }
    }

    /// <summary>Another client's sync (knockback) moves the start of this client's movement check, as a push does: the budget is kept, not filled again</summary>
    internal override void Sync(int x, int y) => PushTo(x, y);

    /// <summary>A push of the server: the movement check goes on from the new place, with the budget it had (see <see cref="MovementValidator.Pushed"/>)</summary>
    internal override void PushTo(int x, int y)
    {
        _simulation?.AssertTick();
        Stop();
        var (fromX, fromY) = (PositionX, PositionY);
        PositionX = x;
        PositionY = y;
        _putHere = true; // no portal takes who was pushed on it
        _movement.Pushed(fromX, fromY, x, y, Connection.Server.Clock.Elapsed.TotalMilliseconds);
        CheckQuestAreas(x, y, pushed: true); // a place reached by a push does not count as arrived
    }

    /// <summary>After a throw of a boss: see <see cref="MovementValidator.Thrown"/></summary>
    internal void Thrown() => _movement.Thrown(Connection.Server.Clock.Elapsed.TotalMilliseconds);

    /// <summary>S2-08: refused syncs forgiven so far (as the original, never reset). Tick only.</summary>
    internal int SyncHackCount { get; set; }

    /// <summary>
    /// S2-08: the time of this player's hits (<see cref="Entity.RecordHit"/>), from the injected TimeProvider and not
    /// the connection's server clock, which test doubles of the connection do not have
    /// </summary>
    internal TimeSpan HitClock => _time.GetElapsedTime(0);

    /// <summary>
    /// The server puts the character at a point (spawn, entry of a copy, restart, floor, exit, login relocation): the movement check starts again
    /// from there. <b>The one way</b>: a position written by hand leaves the check at the old place, and the first step the client walks from the
    /// new one is refused as too far and puts the character back. Tick only. <b>A player who is on a map is shown again where he is put</b>, to himself
    /// and to those who see him (a client ignores a move about its own character): without it his next steps and hits count from the old place and
    /// the connection is closed. One who is not on a map yet (a login) is told where he stands by the spawn
    /// </summary>
    /// <param name="notify">false: no quest hears of it (a test puts him beside a place before his own step)</param>
    internal void PlaceAt(int x, int y, bool notify = true)
    {
        _simulation?.AssertTick();
        PositionX = x;
        PositionY = y;
        _putHere = true; // no portal takes who did not walk to it

        // Reset movement info
        Stop();
        _movement.Reset(x, y);
        if (SpawnedOn is not null && !LeftTheGame && !Dead) ShowAgain(); // a dead one is shown by <see cref="Revive"/>, once, when he is up
        if (notify && !LeftTheGame) RaiseQuestEvent(new(QuestEventKind.Placed));
    }

    /// <summary>
    /// Tick only (S1-60): runs what the connection queued, in its order, then lets the read loop go on. A failing
    /// item is dropped and the connection kept, as a failing handler (SEC-07). Returns how many items it ran.
    /// </summary>
    internal int DrainInbox(TickPacketHandlers handlers)
    {
        _simulation?.AssertTick();
        Inbox.Unschedule();
        var drained = 0;
        while (Inbox.TryDequeue(out var item))
        {
            if (_isDisposed) continue; // logged out meanwhile: nothing left to move

            drained++;

            try
            {
                if (item.Packet is { } packet)
                {
                    handlers.Apply(Connection, packet);
                }
                else
                {
                    PlaceAt(item.X, item.Y); // it shows him again
                }
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Queued {Item} of {Name} failed", item.Packet?.GetType().Name ?? "placement",
                    Name);
                if (item.Packet is not null) (Connection as Pallasite.Core.Networking.Connection)?.CountFault(item.Packet.GetType());
            }
        }

        Inbox.SignalEmptied();
        return drained;
    }

    /// <summary>When a step refused by a stun may put him back again</summary>
    private TimeSpan _nextDisabledPutBack;

    /// <summary>
    /// S1-05: checks a position the client reports in <c>CharacterMove</c> (speed, step length, walls and map
    /// limits). False if it was refused: then the character is put back where it was, or the connection is
    /// closed after repeated corrections, and the packet must not be used nor sent to the players around.
    /// </summary>
    internal bool AcceptClientPosition(int x, int y)
    {
        if (IsDisabled || IsRooted)
        {
            // a step that was on its way when the stun came: the place is the server's, as when a step is refused, and it is no abuse.
            // Told to everybody near, so not for each step of a bunch; the others are dropped
            if (HitClock >= _nextDisabledPutBack)
            {
                _nextDisabledPutBack = HitClock + TimeSpan.FromMilliseconds(500);
                PutBack(PositionX, PositionY);
            }

            return false;
        }

        // in the saddle (and for the step under way after) the bonus of speed of potions and skills does not count: the horse's own pace, 2.6 times that on foot without bonus
        var factor = SpeedFactor;
        var movement = factor > 1.0 ? Math.Min(MovementSpeed, PlayerConstants.DEFAULT_MOVEMENT_SPEED) : MovementSpeed;
        var animationSpeed = AtWalkersPace ? WalkSpeed(movement) : GetRunSpeedPerMs(movement) ?? RunSpeedPerMs(FALLBACK_RUN_ANIMATION_SPEED, movement);
        var speed = animationSpeed * factor;
        if (HitClock < _formStepUntil) speed = Math.Max(speed, _formStepSpeed); // the step under way when the form began or ended is at the old speed
        if (EndingARun) speed = Math.Max(speed, RunPace);
        // the step under way after getting off refills at the speed of the saddle but never above what a walker may have
        double? burstSpeed = MountVnum == 0 && factor > 1.0 ? FootSpeed : null;
        var now = Connection.Server.Clock.Elapsed.TotalMilliseconds;
        var verdict = _movement.Check(x, y, now, speed, Map as IMovementTerrain, burstSpeed);
        switch (verdict)
        {
            case MovementVerdict.Accepted:
                CheckQuestAreas(x, y);
                return true;
            case MovementVerdict.Ignored:
                if (_logger.IsEnabled(LogLevel.Debug))
                {
                    _logger.LogDebug("Dropped movement of {Name} to ({X}, {Y}) sent before its correction", Name, x,
                        y);
                }

                return false;
            case MovementVerdict.Corrected:
                // a gate counts nothing: whoever walks into it is no matter for the log of a running server
                var level = _movement.LastViolation == MovementViolation.Gate ? LogLevel.Debug : LogLevel.Warning;
                if (_logger.IsEnabled(level))
                {
                    _logger.Log(level,
                        "Movement of {Name} to ({X}, {Y}) refused ({Violation}: {Distance:0} of {Allowed:0} units), " +
                        "put back at ({AnchorX}, {AnchorY})", Name, x, y, _movement.LastViolation,
                        _movement.LastDistance, _movement.LastAllowed, _movement.AnchorX, _movement.AnchorY);
                }

                PutBack(_movement.AnchorX, _movement.AnchorY);
                return false;
            default:
                _logger.LogWarning("Closing the connection of {Name}: movement refused too often ({Violation})", Name,
                    _movement.LastViolation);
                CloseConnection();
                return false;
        }
    }

    /// <summary>
    /// S2-10: false when this chat line reaches <see cref="ChatOptions.FloodLinesPerWindow"/>: dropped,
    /// and with <see cref="ChatFloodAction.Disconnect"/> the connection closes (the original disconnects a chat flooder too), with
    /// <see cref="ChatFloodAction.Drop"/> it counts on the movement's abuse counter. No allocation while it passes.
    /// </summary>
    internal bool AllowChat()
    {
        if (_chat.FloodLinesPerWindow <= 0) return true;

        var now = Connection.Server.Clock.Elapsed.TotalMilliseconds;
        if (now - _chatWindowStartMs >= _chat.WindowSeconds * 1000.0)
        {
            _chatWindowStartMs = now;
            _chatInWindow = 0;
        }

        if (++_chatInWindow < _chat.FloodLinesPerWindow) return true;

        if (_chat.FloodAction == ChatFloodAction.Disconnect)
        {
            if (_chatInWindow == _chat.FloodLinesPerWindow) // the lines already queued behind it close nothing more
            {
                _logger.LogWarning("Closing the connection of {Name}: chat flood, {Lines} lines in {Window} s", Name,
                    _chatInWindow, _chat.WindowSeconds);
                CloseConnection();
            }

            return false;
        }

        if (_logger.IsEnabled(LogLevel.Debug))
        {
            _logger.LogDebug("Dropped a chat line of {Name}: {Lines} in {Window} s", Name, _chatInWindow,
                _chat.WindowSeconds);
        }

        if (_movement.AddAbuse(now, _droppedChatScore))
        {
            _logger.LogWarning("Closing the connection of {Name}: chat flood", Name);
            CloseConnection();
        }

        return false;
    }

    /// <summary>
    /// The chat commands ("/stat", "/skillup", ...) of this player in <see cref="ChatOptions.WindowSeconds"/>: past
    /// <see cref="ChatOptions.CommandsPerWindow"/> they are dropped silently and count on the movement's abuse counter,
    /// as a dropped chat line. A player in a permission group (a GM) has no limit. No allocation while it passes.
    /// </summary>
    internal bool AllowCommand()
    {
        if (_chat.CommandsPerWindow <= 0 || Groups.Count > 0) return true;

        var now = Connection.Server.Clock.Elapsed.TotalMilliseconds;
        if (now - _commandWindowStartMs >= _chat.WindowSeconds * 1000.0)
        {
            _commandWindowStartMs = now;
            _commandsInWindow = 0;
        }

        if (++_commandsInWindow <= _chat.CommandsPerWindow) return true;

        if (_logger.IsEnabled(LogLevel.Debug))
        {
            _logger.LogDebug("Dropped a command of {Name}: {Commands} in {Window} s", Name, _commandsInWindow,
                _chat.WindowSeconds);
        }

        if (_movement.AddAbuse(now, _droppedChatScore))
        {
            _logger.LogWarning("Closing the connection of {Name}: command flood", Name);
            CloseConnection();
        }

        return false;
    }

    /// <summary>When this character last asked for a building (docs/design/guilds/guild-land.md): one a second</summary>
    internal long LastBuildAsk { get; set; }

    /// <summary>A line of an input that no client sends as it is: a failed packet, counted on the movement's abuse counter</summary>
    internal void CountBadLine()
    {
        if (!_movement.AddAbuse(Connection.Server.Clock.Elapsed.TotalMilliseconds, _droppedChatScore)) return;
        _logger.LogWarning("Closing the connection of {Name}: bad lines", Name);
        CloseConnection();
    }

    /// <summary>
    /// S2-10: the original's shout checks, before the prisms: from <see cref="ChatOptions.ShoutMinLevel"/> (below,
    /// its message), then <see cref="ChatOptions.ShoutCooldownSeconds"/> after the last shout (dropped: <see cref="TellShoutWait"/>)
    /// </summary>
    internal bool CanShout()
    {
        if (Player.Level < _chat.ShoutMinLevel)
        {
            this.SendText(Texts.Chat.ShoutMinLevel, _chat.ShoutMinLevel);
            return false;
        }

        return ShoutWaitMs() <= 0;
    }

    private double ShoutWaitMs() => _chat.ShoutCooldownSeconds * 1000.0 - (Connection.Server.Clock.Elapsed.TotalMilliseconds - _lastShoutMs);

    /// <summary>For a shout <see cref="CanShout"/> refused: the wait left, if that is why (the level has its own text there)</summary>
    internal void TellShoutWait()
    {
        if (Player.Level >= _chat.ShoutMinLevel) this.SendText(Texts.Chat.ShoutTooSoon, (int)Math.Ceiling(ShoutWaitMs() / 1000));
    }

    /// <summary>S2-10: a shout went out; the next waits for <see cref="ChatOptions.ShoutCooldownSeconds"/></summary>
    internal void Shouted() => _lastShoutMs = Connection.Server.Clock.Elapsed.TotalMilliseconds;

    /// <summary>
    /// The original's PMCounter, before anything else of a whisper: false when <see cref="ChatOptions.WhispersPerBurst"/>
    /// went out in this burst (see <see cref="Whispered"/>). Dropped, and <see cref="ChatOptions.WhisperFloodAction"/>
    /// closes the connection at once, as there, or counts it as abuse. No allocation while it passes.
    /// </summary>
    internal bool AllowWhisper()
    {
        if (_chat.WhispersPerBurst <= 0) return true;

        var now = Connection.Server.Clock.Elapsed.TotalMilliseconds;
        if (now - _lastWhisperMs >= _chat.WhisperBurstSeconds * 1000.0) _whispersInBurst = 0;
        if (_whispersInBurst < _chat.WhispersPerBurst) return true;

        if (_chat.WhisperFloodAction == ChatFloodAction.Disconnect)
        {
            if (_whispersInBurst++ == _chat.WhispersPerBurst) // the whispers already queued behind it close nothing more
            {
                _logger.LogWarning("Closing the connection of {Name}: whisper flood, {Whispers} in a burst", Name,
                    _chat.WhispersPerBurst + 1);
                CloseConnection();
            }

            return false;
        }

        if (_logger.IsEnabled(LogLevel.Debug)) _logger.LogDebug("Dropped a whisper of {Name}", Name);
        if (_movement.AddAbuse(now, _droppedChatScore))
        {
            _logger.LogWarning("Closing the connection of {Name}: whisper flood", Name);
            CloseConnection();
        }

        return false;
    }

    /// <summary>The last whisper of this player to another process, and how many are on their way (<see cref="WhisperRelay"/>). Tick only</summary>
    internal Task LastWhisper { get; set; } = Task.CompletedTask;

    internal int WhispersOnTheWay { get; set; }

    /// <summary>A whisper to another player went out: it counts on the burst, which goes on for 1 more gap</summary>
    internal void Whispered()
    {
        _whispersInBurst++;
        _lastWhisperMs = Connection.Server.Clock.Elapsed.TotalMilliseconds;
    }

    /// <summary>
    /// A stat with the horse: the larger of his own base and the horse's (the horse is a floor for the body), then the bonuses of what he
    /// wears and eats on top, up to 255. On foot the base alone
    /// </summary>
    private uint BodyStat(byte own, int bonus, int horse, bool withHorse = true) =>
        (uint)Math.Clamp((RidingLevel == 0 || !withHorse ? own : Math.Max(own, horse)) + bonus, 0, 255);

    /// <summary>The level of the horse he rides, 0 on foot or on a hired one (no stats, no hits)</summary>
    internal byte RidingLevel => MountVnum != 0 && !_ridingHired ? Player.HorseLevel : (byte)0;

    /// <summary>In the saddle a normal hit is for the war and military horses only (11 to 30): the beginner's and the hired one cannot hit at all</summary>
    internal bool RiderCannotHit => MountVnum != 0 && HorseRules.Kind(RidingLevel == 0 ? (byte)1 : RidingLevel) == 0;

    /// <summary>The original's reach of a player's normal hit, the same for every weapon</summary>
    internal const int MELEE_REACH = 300;

    /// <summary>
    /// S2-04: the reach of this player's normal hit on <paramref name="victim"/>, as the original checks a melee hit:
    /// <see cref="MELEE_REACH"/>, or 115 % of the attack range of a melee monster when that is longer (a monster
    /// that hits from further away can be hit back from there)
    /// </summary>
    internal static int MeleeReach(IEntity victim) =>
        victim is MonsterEntity monster && monster.GetBattleType() == EBattleType.MELEE
            ? Math.Max(MELEE_REACH, (int)(monster.Proto.AttackRange * 1.15f))
            : MELEE_REACH;

    /// <summary>
    /// S2-04: false if <paramref name="victim"/> is out of reach of a normal hit from where the server has this
    /// player now (the moves before the attack already ran on the tick), measured as the original, with its
    /// approximate distance (<see cref="Pallasite.Core.Utils.MathUtils.DistanceApprox"/>). A refused hit does nothing; past the reach by more than
    /// <see cref="BattleOptions.AttackAbuseMargin"/> it also counts on the movement's abuse counter
    /// (<see cref="BattleOptions.RefusedAttacksToKick"/>). Integers only, no allocation: this runs on every hit (rule 5).
    /// </summary>
    internal bool AcceptAttackTarget(IEntity victim)
    {
        if (RiderCannotHit) return false;
        // the original skips this check for a building; there are none yet
        var distance = MathUtils.DistanceApprox(victim.PositionX - PositionX, victim.PositionY - PositionY);
        var reach = MeleeReach(victim);
        if (distance <= reach) return true;

        OutOfReach(victim, distance, reach);
        return false;
    }

    /// <summary>
    /// A hit, an arrow or a skill refused for the distance: logged, and past <paramref name="reach"/> (the farthest
    /// accepted) by more than <see cref="BattleOptions.AttackAbuseMargin"/> it counts on the movement's abuse
    /// counter (<see cref="BattleOptions.RefusedAttacksToKick"/>)
    /// </summary>
    private void OutOfReach(IEntity victim, long distance, long reach)
    {
        if (_logger.IsEnabled(LogLevel.Debug))
        {
            _logger.LogDebug("Attack of {Name} on {Vid} refused: {Distance} units away, reach {Reach}", Name,
                victim.Vid, distance, reach);
        }

        if (distance > reach + _attackAbuseMargin &&
            _movement.AddAbuse(Connection.Server.Clock.Elapsed.TotalMilliseconds, _refusedAttackScore))
        {
            _logger.LogWarning("Closing the connection of {Name}: attacks out of reach too often", Name);
            CloseConnection();
        }
    }

    /// <summary>The exact distance, which the original uses for the bow and the skills (the melee hit uses the approximate one)</summary>
    private int DistanceTo(IEntity other)
    {
        double dx = other.PositionX - PositionX, dy = other.PositionY - PositionY;
        return (int)Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// The farthest an arrow does damage, as the original's arrow damage: it loses 5 % for every metre (100 units)
    /// past 5 m plus the bow distance bonus, so nothing is left from 25 m plus the bonus on
    /// </summary>
    internal static int BowReach(int bowDistance) => (25 + bowDistance) * 100 - 1;

    /// <summary>
    /// S2-04: false if <paramref name="target"/> is too far for <paramref name="skill"/>, as the original
    /// checks a skill: its TargetRange + 50 (0: any distance). Refused before the cost is paid; past the margin it
    /// counts on the abuse counter, as a hit out of reach.
    /// </summary>
    internal bool AcceptSkillTarget(SkillData skill, IEntity target)
    {
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(target);
        var distance = DistanceTo(target);
        // a skill with no range of its own reaches as far as the player sees
        var reach = skill.TargetRange > 0 ? skill.TargetRange + 49L : VIEW_DISTANCE; // the original refuses from TargetRange + 50 on
        // a bow skill reaches as far as the plain arrow does beyond its own range: the bow's bonus of distance, 100 units for each point
        if (skill.TargetRange > 0 && PlayerSkills.UsesArrow(skill.Id)) reach += GetBonus(EApplyType.BOW_DISTANCE) * 100L;
        if (distance <= reach) return true;

        OutOfReach(target, distance, reach);
        return false;
    }

    /// <summary>
    /// The arrow's target, as the original's fly target: shown to the players around (not the shooter, who
    /// draws it already). Only <see cref="FlyTargeting"/> sets the target of the next <see cref="Shoot"/>; a new one clears the extras of the one before.
    /// A naming is asked what a shot is asked before anybody sees it (<see cref="MayNameFlyTarget"/>) and is dropped silently when it fails.
    /// </summary>
    internal void FlyTarget(uint targetVid, int x, int y, bool add, PvpManager pvp)
    {
        var target = targetVid == 0 ? null : Look(targetVid);
        if (target is null || !MayNameFlyTarget(target, pvp)) return;
        (x, y) = (target.PositionX, target.PositionY);
        // AddFlyTargeting's targets are the extra ones of a skill that shoots at several (arrow shower)
        if (add) AddFlyTarget(targetVid);
        else
        {
            (_flyTarget, _flyTargetKept) = (targetVid, false);
            _addedFlyTargets.Clear(); // the client names the main target first
        }

        var shown = target.Vid;
        foreach (var nearby in NearbyEntities)
        {
            if (nearby is not IPlayerEntity player || player == this) continue;
            if (Hidden && !IsSeenBy(player) || target is PlayerEntity { Hidden: true } named && !named.IsSeenBy(player)) continue;
            if (add)
            {
                player.Connection.Send(new AddProjectilePacket { Shooter = Vid, Target = shown, TargetX = x, TargetY = y });
            }
            else
            {
                player.Connection.Send(new ProjectilePacket { Shooter = Vid, Target = shown, TargetX = x, TargetY = y });
            }
        }
    }

    /// <summary>
    /// A new cast starts with no fly target left by the last one. A target named since (the client names it just before the use of the skill, and the
    /// extra ones with it) is the new cast's and stays
    /// </summary>
    internal void ForgetFlyTarget()
    {
        if (!_flyTargetKept && _flyTarget != 0 && FlyNameIsFresh()) return;
        ClearFlyTargets();
    }

    /// <summary>
    /// The arrow at the target set by <see cref="FlyTarget"/>, as the original's shot (type 0): only a
    /// ninja with a bow and arrows worn; one arrow spent from the worn stack; the branch that is not the archer's pays
    /// 5 SP. The damage is the original's arrow damage less the resistance to bows. Refused, with nothing spent,
    /// when the target is out of the bow's reach (<see cref="BowReach"/>, counted as a hit out of reach) or hit too
    /// soon (<see cref="IsSpeedHack"/>), where the original spent the arrow for no damage. No allocation but the
    /// packets (rule 5).
    /// </summary>
    internal void Shoot(byte type, PvpManager pvp)
    {
        if (IsDisabled)
        {
            _flyTarget = 0;
            return; // stunned: nothing is shot, and nothing is counted as abuse
        }

        var vid = _flyTarget;
        if (type > 1)
        {
            // a skill with several projectiles: the client names the target once, the cast's shots all go to it
            // (the cast's own count, time, range and target checks stop the rest); a new use or FlyTargeting changes it
            ShootSkill((ESkill)type, vid, pvp);
            _flyTargetKept = Skills is PlayerSkills open && open.CanShoot((ESkill)type);
            if (!_flyTargetKept) _flyTarget = 0; // the last projectile or the window's end: the target goes with the cast
            return;
        }

        _flyTarget = 0;
        if (_flyTargetKept) // what was left from a skill's shots is not a naming for a plain arrow
        {
            _flyTargetKept = false;
            vid = 0;
        }

        // a form's shot holds to the same rule: a target forgotten with the skill's window is not a naming
        if (type == 0 && Form is not null)
        {
            ShootAsForm(vid, pvp);
            return;
        }

        if (type != 0 || vid == 0 || CannotUseSkills || Job != EPlayerClass.NINJA) return;

        var victim = Look(vid);
        if (victim is null || victim == this || victim.Dead) return;
        if (InSafeZone(this, victim)) return;
        if (victim is IPlayerEntity other && !pvp.CanAttack(this, other)) return;

        EndStealth(); // a shot at somebody shows him, whether it lands or not
        var equipment = Inventory.EquipmentWindow;
        var arrows = equipment.GetItem(EquipmentSlot.ARROW);
        var bow = equipment.Weapon is { } weapon ? _itemManager.GetItem(weapon.ItemId) : null;
        var arrow = arrows is null ? null : _itemManager.GetItem(arrows.ItemId);
        if (arrows is not { Count: > 0 } || bow is null || !bow.IsType(EItemType.WEAPON) ||
            bow.Subtype != (byte)EWeaponType.BOW || arrow is null || !arrow.IsType(EItemType.WEAPON) ||
            arrow.Subtype != (byte)EWeaponType.ARROW || IsHeld(arrows))
        {
            return;
        }

        if (RiderCannotHit) return;
        var distance = DistanceTo(victim);
        var reach = BowReach(GetBonus(EApplyType.BOW_DISTANCE));
        if (distance > reach)
        {
            OutOfReach(victim, distance, reach);
            return;
        }

        if (IsSpeedHack(victim)) return;

        if (Player.SkillGroup == ESkillGroup.BRANCH_A)
        {
            if (Mana < 5) return;
            Mana -= 5;
            this.SendPointChange(EPoint.SP, -5);
        }

        var damage = ArrowDamage(victim, bow, arrow, distance);
        UseArrow(arrows);

        // the victim may dodge it (S2-37): its Damage rolls
        victim.Damage(this, EDamageType.NORMAL_RANGE, Math.Max(0, damage));
    }

    /// <summary>
    /// The original's arrow damage at <paramref name="distance"/>. As the original, the victim's defence grows with
    /// the attacker's defence bonus (the melee hit uses the victim's), and nothing is added for a party: no party
    /// attack bonus yet.
    /// </summary>
    internal int ArrowDamage(IEntity victim, ItemData bow, ItemData arrow, int distance, bool ignoreDefence = false,
        bool resisted = true)
    {
        var gap = distance / 100 - 5 - GetBonus(EApplyType.BOW_DISTANCE);
        var percent = Math.Min(100, 100 - gap * 5);
        if (percent <= 0) return 0;

        var level = (int)GetPoint(EPoint.LEVEL);
        var damage = RollInclusive(bow.Values[3], bow.Values[4]) * 2 + arrow.Values[3];
        var attack = (int)GetPoint(EPoint.ATTACK_GRADE) + damage - level * 2;
        attack = (int)(attack * AttackRating(victim)) + level * 2;
        attack += bow.Values[5] * 2;
        attack = (int)(attack * (100 + GetPoint(EPoint.ATTACK_BONUS) + GetPoint(EPoint.MAGIC_ATTACK_BONUS)) / 100);
        attack = CalculateAttackBonus(victim, attack);
        var defence = ignoreDefence
            ? 0
            : (int)(victim.GetPoint(EPoint.DEFENCE_GRADE) * (100 + GetPoint(EPoint.DEFENCE_BONUS)) / 100);
        var hit = Math.Max(0, attack - defence) * percent / 100;
        // the resistance to arrows comes last, after the defence and the distance (a ranged skill takes it itself, before its own steps: resisted is false for it)
        return resisted ? Pallasite.Game.Skills.SkillDamage.Resisted(hit, Entity.Resist(victim, EPoint.RESIST_BOW)) : hit;
    }

    /// <summary>
    /// One arrow less in the worn stack, as the original; the last one leaves the body. Written behind,
    /// no I/O on the tick.
    /// </summary>
    // ponytail: the original then wears the next stack of the same arrows from the inventory; here the player does
    internal void UseArrow(ItemInstance arrows)
    {
        using var move = MoveScope.BeginNow(MoveReason.Used); // one per shot: it must not allocate
        if (--arrows.Count > 0)
        {
            _writeBehind?.SaveItem(arrows, _session);
            this.SendItem(arrows);
            return;
        }

        _writeBehind?.DeleteItem(arrows.Id, Player.Id, _session);
        RemoveItem(arrows);
        this.SendRemoveItem(arrows.Window, (ushort)arrows.Position);
    }

    /// <summary>
    /// The pace of the normal hits and shots: true (the hit is refused) when the swing it belongs to has no budget (<see cref="SwingAllows"/>). A refused hit counts on the
    /// movement's abuse counter (<see cref="BattleOptions.FastAttacksToKick"/>). No allocation: this runs on every hit (rule 5).
    /// </summary>
    internal bool IsSpeedHack(IEntity victim)
    {
        var now = Connection.Server.Clock.Elapsed.TotalMilliseconds;
        return !SwingAllows(((Entity)victim).Vid, now) && CountFastAttack(now, ((Entity)victim).Vid);
    }

    /// <summary>A refused hit (no swing left): the log, and the abuse score that closes the connection; always true</summary>
    private bool CountFastAttack(double now, uint vid)
    {
        if (_logger.IsEnabled(LogLevel.Debug))
        {
            _logger.LogDebug("Attack of {Name} on {Vid} refused: no swing left", Name, vid);
        }

        if (_fastAttackScore == 0)
        {
            // no kick: only the log
            if (++_fastAttacks % 50 == 0)
            {
                _logger.LogWarning("{Name} sent {Count} attacks with no swing left", Name, _fastAttacks);
            }
        }
        else if (_movement.AddAbuse(now, _fastAttackScore))
        {
            _logger.LogWarning("Closing the connection of {Name}: attacks with no swing left too often", Name);
            CloseConnection();
        }

        return true;
    }

    /// <summary>
    /// Puts the character back at a position and shows it again there to itself and to the players around, like
    /// the original does (a client ignores move packets about its own character)
    /// </summary>
    /// <summary>
    /// A skill of his that jumps to a victim was used and paid for: the movement check takes the way to the victim as it is now (and rounding), no more
    /// than the skill's reach (see <see cref="MovementValidator.Leap"/>)
    /// </summary>
    internal void AllowLeap(IEntity to, int reach) => _movement.Leap(to.PositionX, to.PositionY,
        Math.Min(reach, DistanceTo(to) + MovementValidator.LeapRounding), Connection.Server.Clock.Elapsed.TotalMilliseconds);

    private void PutBack(int x, int y)
    {
        Stop();
        PositionX = x;
        PositionY = y;
        ShowAgain();
    }

    /// <summary>Shows the character again where it is, to itself and to the players around</summary>
    internal void ShowAgain()
    {
        var remove = new RemoveCharacter { Vid = Vid };
        Connection.Send(remove);
        ShowEntity(Connection);
        foreach (var entity in NearbyEntities)
        {
            if (entity is PlayerEntity player && IsSeenBy(player))
            {
                player.Connection.Send(remove);
                ShowEntity(player.Connection);
            }

            entity.ShowEntity(Connection);
        }

        _pvp.ShowMatchAgain(this);
    }

    /// <summary>What the defence is worked out from: the level, the vitality, and the horse (its level and whether it has a name)</summary>
    private (uint Level, uint Ht, byte Ride, bool Named) DefenceKey() => (Player.Level, GetPoint(EPoint.HT), RidingLevel, RidingLevel > 0 && HorseIsNamed); // a rider only: a hit on someone on foot reads no clock and no name

    /// <summary>The horse has a name, and the name has not run out</summary>
    private bool HorseIsNamed => !string.IsNullOrEmpty(Player.HorseName) && (Player.HorseNameUntil is not { } until || until > UtcNow.UtcDateTime);

    private void CalculateDefence()
    {
        _defenceFrom = DefenceKey();
        _defence = GetPoint(EPoint.LEVEL) + (uint)Math.Floor(0.8 * GetPoint(EPoint.HT));
        _armourPart = 0;
        uint fourPieces = 0; // body, head, feet and shield: what a horse's armour is measured against

        foreach (var slot in Enum.GetValues<EquipmentSlot>())
        {
            var item = Inventory.EquipmentWindow.GetItem(slot);
            if (item is null) continue;
            var proto = _itemManager.GetItem(item.ItemId);
            if (proto is null || !proto.IsType(EItemType.ARMOR)) continue;

            var armour = (uint)proto.Values[1] + (uint)proto.Values[5] * 2;
            _armourPart += armour;
            if (slot is EquipmentSlot.BODY or EquipmentSlot.HEAD or EquipmentSlot.SHOES or EquipmentSlot.SHIELD) fourPieces += armour;
        }

        // in the saddle the four pieces count at least as much as the horse's armour, and a named horse adds 20 on top
        if (RidingLevel > 0)
        {
            _armourPart += (uint)Math.Max(0, HorseRules.Armour(RidingLevel) - (int)fourPieces);
            if (HorseIsNamed) _armourPart += HorseRules.NamedArmour;
        }

        _defence += _armourPart + (uint)RoleDefence; // the defender's defence is added like armour, not as a percent
        if (_logger.IsEnabled(LogLevel.Debug)) _logger.LogDebug("Calculate defence value for {Name}, result: {Defence}", Name, _defence);

        _defence += _defence * GetPoint(EPoint.MALL_DEF_BONUS) / 100; // the potions of the shop (item_proto 510)

        // todo add defence bonus from quests
    }

    // the speeds are added up as points; the byte properties carry them limited, and those are what the points packet sends and the server counts

    private void CalculateMovement()
    {
        // as the original adds up the points: 100, and the bonuses (EApplyType.MOV_SPEED) added as points, not a percentage
        // in a form the speed is the monster's, not his gear's
        var point = Form is { MoveSpeed: > 0 } form ? form.MoveSpeed : PlayerConstants.DEFAULT_MOVEMENT_SPEED + GetBonus(EApplyType.MOV_SPEED) + _specialGains.MoveSpeed;
        MovementSpeed = CarriesWarFlag ? CarrierSpeed : LimitPoint(point, PLAYER_MOVEMENT_SPEED_LIMIT); // a flag holds it, whatever he rides or drinks
        _logger.LogDebug("Calculate Movement value for {Name}, result: {MovementSpeed}", Name, MovementSpeed);
    }

    private void CalculateAttackSpeed()
    {
        var point = Form is { AttackSpeed: > 0 } form ? form.AttackSpeed : PlayerConstants.DEFAULT_ATTACK_SPEED + GetBonus(EApplyType.ATTACK_SPEED) + RoleAttackSpeed;
        AttackSpeed = LimitPoint(point, PLAYER_ATTACK_SPEED_LIMIT);
    }

    /// <summary>What a player must not keep open when something moves or ends him: the dialog, the sash, the storage, the trade, the shops</summary>
    private void CloseWindows(TradeEnd trade, Shops.ShopEndReason shop)
    {
        CurrentQuest?.Cancel(); // a dead player does not go on with a dialog
        Shop?.Close(this); // the window of an NPC's shop
        SashWindow.Close(this);
        Storage.Close(this);
        CancelTrade(trade);
        OwnShop?.Close(shop);
        Visiting?.Leave(this);
    }

    /// <summary>
    /// The server puts the player on another floor of the same copy: what is open closes, as a death closes it, and the player is shown again,
    /// to itself and to the others, or the client keeps the old place and counts its first step from there
    /// </summary>
    internal void PutOnFloor(int x, int y, (int X, int Y)? look = null)
    {
        CloseWindows(TradeEnd.Left, Shops.ShopEndReason.Left);
        Face(look, x, y); // before the show: the angle goes with it
        Move(x, y); // it shows him again
    }

    /// <summary>A door of a dungeon: shown again at the other end, as on a new floor. Steps still on their way from the door count nothing</summary>
    internal void ThroughADoor(int x, int y)
    {
        var (fromX, fromY) = (PositionX, PositionY);
        PutOnFloor(x, y);
        _movement.Pushed(fromX, fromY, x, y, Connection.Server.Clock.Elapsed.TotalMilliseconds);
    }

    /// <summary>Turns the player toward a point as seen from (x, y); null or the same point: as he is</summary>
    internal void Face((int X, int Y)? look, int x, int y)
    {
        if (look is { } to && (to.X != x || to.Y != y)) Rotation = (float)Pallasite.Core.Utils.MathUtils.Rotation(to.X - x, to.Y - y);
    }

    public override void Die()
    {
        if (Dead)
        {
            return;
        }

        NoteHeldAtDeath(); // before anything of him closes
        HpRecovery = SpRecovery = 0; // the potions drunk do not heal the dead, nor the one who comes back
        if (CarriesWarFlag) Services.GetService<GuildWars.GuildWarManager>()?.DropFlag(this);
        DismissHorse();
        GetOffHorse(); // the dead do not ride: the horse is gone for the others too
        if (CopyPlace is { } placeOfDeath) placeOfDeath.Dead = true; // in memory: the row never says it (a dead player is saved alive)
        if (CopyPlace is not null && Map is Map { Rules: { } rules }) rules.PlayerDied(this);
        CloseWindows(TradeEnd.Died, Shops.ShopEndReason.Died);
        EndReviveProtection(); // dead, also in a match (which keeps the affects): the next restart gives its own
        Unmark();
        ClearFlyTargets();
        base.Die();
        _diedAt = HitClock;
        Restart = CopyPlace?.Restart ?? _standardRestart; // the war that killed it decides after this (Damage)
        // a death in a match clears nothing: what he brought stays, the round's start takes the bad ones and the exit what came inside
        if (CopyPlace?.Brought is null) ClearAffectsOnDeath();

        var dead = new CharacterDead { Vid = Vid };
        foreach (var entity in NearbyEntities)
        {
            if (entity is PlayerEntity player && IsSeenBy(player))
            {
                player.Connection.Send(dead);
            }
        }

        Connection.Send(dead);
    }

    private void SendGuildInfo()
    {
        if (Guild is not null)
        {
            // what was read may be behind who plays here (a level not saved yet). Not of hidden staff: nothing is told of them
            foreach (var line in Guild.Members)
            {
                if (_world.GetPlayerByPid(line.Id) is PlayerEntity live && (live == this || !live.StaffWatching)) line.Level = live.Player.Level;
            }

            var onlineMemberIds = _world.GetGuildMembers(Guild.Id).Where(x => x is not PlayerEntity { StaffWatching: true } || x == this)
                .Select(x => x.Player.Id).ToArray();
            Connection.SendGuildMembers(Guild.Members, onlineMemberIds);
            Connection.SendGuildRanks(Guild.Ranks);
            Connection.SendGuildInfo(Guild);
            Connection.SendGuildSkillList(Guild);
            Connection.Send(new GuildName { Id = Guild.Id, Name = Guild.Name });
        }
    }

    /// <summary>
    /// Until when the client's guild name window is open (set when the guild manager asked for it); the answer of a
    /// player who was not asked, or after this time, is ignored
    /// </summary>
    internal DateTimeOffset? GuildNameAskedUntil { get; set; }

    internal DateTimeOffset UtcNow => _time.GetUtcNow();

    /// <summary>The services of this player's scope (the guild manager and the like): one DbContext, one flow at a time</summary>
    internal IServiceProvider Services => _scope.ServiceProvider;

    /// <summary>
    /// Queues the last step of founding a guild (the leader's member row), to go with the unit that charges the fee.
    /// <c>false</c>, queuing nothing, when there is no write-behind (no database queue in this host): the caller then
    /// writes it itself.
    /// </summary>
    internal bool SaveGuildFounding(uint guildId)
    {
        if (_writeBehind is null) return false;
        if (!_deadLettered) _writeBehind.SaveGuildFounding(guildId, Player.Id, _session);
        return true;
    }

    private int _guildRefreshes;

    /// <summary>
    /// His line in the guild window of the members on this process, him too: the list packet with him alone, from his guild as it is in
    /// memory. For what changes of him while they are in the game (the level, the share of experience). While he is hidden as staff it goes to
    /// him only. The members on other processes are told of his level, unless <paramref name="others"/> is false (they read the guild again) or
    /// he is hidden. On the tick
    /// </summary>
    internal void TellGuildOfMe(bool others = true)
    {
        if (GuildLineOf(Player.Id) is not { } line) return;
        line.Level = Player.Level; // the cached one is from the entry
        foreach (var member in StaffWatching ? [this] : _world.GetGuildMembers(Guild!.Id))
        {
            member.Connection.SendGuildMembers([line], [Player.Id]); // the list and the online sign together, as when he joins
        }

        if (others && !StaffWatching && Services.GetService<IGuildSync>() is { } sync) _ = sync.AnnounceLevelAsync(Guild!.Id, Player.Id, line.Level);
    }

    /// <summary>A member on another process has a new level: his line alone, with no online sign (he is not shown as online here). On the tick</summary>
    internal void TellGuildLevel(uint playerId, byte level)
    {
        if (GuildLineOf(playerId) is not { } line) return;
        line.Level = level;
        KeepGuildLine(line);
        Connection.SendGuildMembers([line], []);
    }

    /// <summary>A copy of a member's line in his guild as it is in memory; null if he has no guild or the line is not in it</summary>
    internal GuildMemberData? GuildLineOf(uint playerId) => Guild?.Members.FirstOrDefault(x => x.Id == playerId) is { } m
        ? new GuildMemberData
        {
            Id = m.Id, Name = m.Name, Level = m.Level, Class = m.Class, IsLeader = m.IsLeader, Rank = m.Rank, SpentExperience = m.SpentExperience
        }
        : null;

    /// <summary>Puts a newer line of a member into his guild as it is in memory</summary>
    internal void KeepGuildLine(GuildMemberData line)
    {
        if (Guild is { } guild) guild.Members = [.. guild.Members.Select(x => x.Id == line.Id ? line : x)];
    }

    public async Task RefreshGuildAsync()
    {
        // a scope of its own: a refresh that comes from another process must not run beside the handler that uses _scope
        using var own = _scopeFactory.CreateScope();
        var version = Interlocked.Increment(ref _guildRefreshes);
        var found = await own.ServiceProvider.GetRequiredService<IGuildManager>().GetGuildForPlayerAsync(Player.Id);
        // two refreshes of one member can end out of order: the one that began last has the newest read, and an older one that ends later is dropped
        if (version != Volatile.Read(ref _guildRefreshes)) return;
        Guild = found;
        Player.GuildId = Guild?.Id;
        RefreshPvpMode();
        SendGuildInfo();
        this.SendCharacterUpdate();
    }

    public void SetParty(PartyData? party)
    {
        if (party is not null && !ReferenceEquals(party, Party)) JustArrived();
        var old = Party;
        Party = party;
        InvalidateMates();
        if (!ReferenceEquals(old, party)) _callsRefusedFor = null; // a refusal of the calls lasts until he leaves that party
        if (!ReferenceEquals(old, party) && Map is not null) PartyChangedWhileNear(old);
        // the state bit "in a party" changed: those who see him are told (who is leaving the world just vanishes)
        if (old is null != party is null && Map is not null && SessionGoesOn) this.SendCharacterUpdate();
        if (_role != 0 || party is not null) LookAtRole(); // joined, left, or back after a logout: the role of this player is looked at now
    }

    // The online entities of the members of the party, by the index of Party.Members (the own entry is this player; null: not online).
    // Only the tick touches it. Dropped when the party changes (SetParty) and when a member logs in or out (PartyRules): the kill then reads
    // the members without the lock of the world. An entry that has left the game is skipped at the read, never given anything.
    private PlayerEntity?[]? _mates;

    // The members list it was made from: PartyData.Members is a new list at every change, on any path, so another list means another party state
    private IReadOnlyList<PartyMember>? _matesFor;

    internal void InvalidateMates() => (_mates, _matesFor) = (null, null);

    private PlayerEntity?[] MatesOf(IReadOnlyList<PartyMember> members)
    {
        _simulation?.AssertTick();
        var mates = _mates;
        if (mates is not null && ReferenceEquals(_matesFor, members)) return mates;
        mates = new PlayerEntity?[members.Count];
        for (var i = 0; i < mates.Length; i++)
        {
            mates[i] = members[i].Id == Player.Id ? this : _world.GetPlayerByPid(members[i].Id) as PlayerEntity;
        }

        _matesFor = members;
        return _mates = mates;
    }

    public void Respawn(bool town)
    {
        if (!Dead || WarpTo is not null) // on his way somewhere: he arrives alive
        {
            return;
        }

        if (InRound)
        {
            this.SendText(Texts.Match.NoRestart); // the dead lie there until the round ends
            return;
        }

        if (!town && !Restart.HereAllowed)
        {
            this.SendText(CopyPlace is not null && !InMatch ? Texts.Dungeons.NoRestartHere : Texts.Combat.RestartNotHere); // in a dungeon: no restarts left
            return;
        }

        var left = (town ? Restart.TownWait : Restart.HereWait) - (HitClock - _diedAt);
        if (left > TimeSpan.Zero)
        {
            this.SendText(Texts.Combat.RestartWait, (int)Math.Ceiling(left.TotalSeconds));
            return;
        }

        if (!town && Restart.Here is { } stand) Move(stand.X, stand.Y); // where its place says (the start of a floor), else where it died
        if (!town) SettleDeathLoss();
        var protect = Restart.Protect ?? (town ? 0 : _protectSeconds);
        Revive(town);
        if (protect > 0)
        {
            // up on the spot: the monsters there do not take him for a while (the client shows him faded)
            AddAffect(ReviveInvisibleAffect, EApplyType.NONE, 0, (uint)EAffectFlags.REVIVE_INVISIBLE, protect, 0, evenIfZero: true);
        }
    }

    /// <summary>The seconds of protection a login onto a copy gets; its rules set it (one who had fallen on a war ground)</summary>
    internal int ProtectAtLogin { get; set; }

    private readonly int _protectSeconds;
    private readonly int _entryProtectSeconds;
    private readonly TimeSpan _autoTown;

    /// <summary>On the copy of a map war, or on the way into it</summary>
    internal bool OnWarCopy => CopyPlace is { Map.ForGuildWar: true };

    private static readonly TimeSpan WarNoAnswer = TimeSpan.FromMinutes(3);

    /// <summary>A fallen member of a map war who has not chosen is taken off the map, with half the life, to the start of his kingdom</summary>
    private void OutOfTheWarMap()
    {
        Revive(town: false);
        (Health, Mana) = (GetPoint(EPoint.MAX_HP) / 2, GetPoint(EPoint.MAX_SP) / 2);
        this.SendPoints();
        if (_scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Empire.TryGetValue(Empire, out var home) == true)
            Warp((int)home.X, (int)home.Y, entering: false, trusted: true);
        if (WarpTo is null) LeaveCopy(); // no way home: the way he came
    }

    /// <summary>When he fell, on the hit clock; a test moves it back</summary>
    internal TimeSpan DiedAt
    {
        get => _diedAt;
        set => _diedAt = value;
    }

    /// <summary>
    /// A dead player who has not chosen is restarted in town after <see cref="RestartOptions.AutoTownSeconds"/>, as the choice does. Not in a
    /// copy (a dungeon, an arena), a match, a round, nor after a death whose rule a war decided: they keep their own waits
    /// </summary>
    private void RestartByItself()
    {
        if (_standsAfterTheWait)
        {
            // back from a logout while dead: what is left of the wait is over, he stands where he fell
            if (HitClock - _diedAt >= Restart.HereWait) Respawn(false);
            return;
        }

        if (OnWarCopy)
        {
            if (HitClock - _diedAt >= WarNoAnswer) OutOfTheWarMap();
            return;
        }

        if (CopyPlace is not null || InMatch || InRound || Restart != _standardRestart) return;
        if (HitClock - _diedAt >= _autoTown) Respawn(true);
    }

    /// <summary>
    /// Just restarted on the spot (<see cref="RestartOptions.ProtectSeconds"/>): no monster takes him as its target. Kept beside the affect, which
    /// says it to the client, so a monster's look costs one read
    /// </summary>
    internal bool ReviveProtected { get; private set; }

    /// <summary>The fish that hides is eaten: no monster starts on him. Kept when the affect comes and goes, for the monsters' look reads it often</summary>
    internal bool UnseenByMonsters { get; private set; }

    /// <summary>
    /// His own act against somebody (a plain hit, a shot, an offensive skill, whether it lands or not) takes the stealth off, and the ones
    /// around are told at once that the flag is gone. A buff on himself does not; a hit that lands on him does (Entity.Damage).
    /// A loop, not a lookup with a lambda: the hit path allocates nothing.
    /// </summary>
    internal void EndStealth()
    {
        for (var i = _activeAffects.Count - 1; i >= 0; i--)
        {
            var affect = _activeAffects[i];
            if (affect.Type != (uint)ESkill.STEALTH && (affect.IsPassive || (affect.Flag & HidingFlag) == 0)) continue;
            RemoveAffect(affect); // every one that hides, not the skill's alone
        }
    }

    /// <summary>His own hit or skill ends the protection of the restart; a step does not</summary>
    internal void EndReviveProtection()
    {
        if (ReviveProtected) RemoveAffects(ReviveInvisibleAffect);
    }

    /// <summary>
    /// Stands the dead player up with the life of a restart, with no check: the callers decide (<see cref="Respawn"/> after the rules and the
    /// waits, the server's own code, as a dungeon's new floor, without them). Closes the shops and the restart window and shows the entity
    /// again. Moves nobody when <paramref name="town"/> is false; affects and skill waits are left as they are.
    /// </summary>
    internal void Revive(bool town)
    {
        if (!Dead) return;
        _lossDue = false; // a revive that is not a restart on the spot (a new floor, the town) costs nothing
        _standsAfterTheWait = false;
        Slayer = null; // a next death that no hit makes has nobody behind it
        if (CopyPlace is { } place) place.Dead = false;
        Shop?.Close(this);

        // placed while still dead: the placement does not show him, the end of this does, once, after he is up
        if (town && Restart.Town is null && CopyPlace is not null)
        {
            LeaveCopy(); // the town of a copy is its exit
        }
        else if (town && (Restart.Town ?? TownPoint()) is { } point)
        {
            Move(point.X, point.Y); // Move ends in PlaceAt on the tick, and keeps its guards: a point on another map is a warp, blocked ground is refused
        }

        Dead = false;
        HpRecovery = SpRecovery = 0;
        PositionChanged = true; // the aggressive monsters near look at it again (Map.UpdateView)

        this.SendChatCommand("CloseRestartWindow");
        Connection.SetPhase(EPhase.GAME);

        var remove = new RemoveCharacter { Vid = Vid };

        Connection.Send(remove);
        ShowEntity(Connection);

        foreach (var entity in NearbyEntities)
        {
            if (entity is PlayerEntity pe)
            {
                ShowEntity(pe.Connection);
            }

            entity.ShowEntity(Connection);
        }

        // the maximum now: the affects the death took are gone already (ClearAffectsOnDeath)
        (Health, Mana) = (town ? Restart.TownFull : Restart.HereFull)
            ? (GetPoint(EPoint.MAX_HP), GetPoint(EPoint.MAX_SP))
            : (PlayerConstants.RESPAWN_HEALTH, PlayerConstants.RESPAWN_MANA);
        this.SendPoints();
    }

    private static bool TryGetTownCoordinates(EEmpire playerEmpire, IMap map,
        [NotNullWhen(true)] out Coordinates? coordinates)
    {
        coordinates = null;
        var townCoordinates = map.TownCoordinates;
        if (townCoordinates is not null)
        {
            coordinates = playerEmpire switch
            {
                EEmpire.CHUNJO => townCoordinates.Chunjo,
                EEmpire.JINNO => townCoordinates.Jinno,
                EEmpire.SHINSOO => townCoordinates.Shinsoo,
                _ => throw new ArgumentOutOfRangeException(nameof(playerEmpire),
                    $"Can't get empire coordinates for empire {playerEmpire}")
            };
            return true;
        }

        return false;
    }

    /// <summary>
    /// Before a round of a match: up if dead, full life and SP, no poison, fire, stun or slow, and at the start point of his team (a
    /// move inside the copy). The waits of the skills go on. On the tick
    /// </summary>
    internal void StandForRound(int x, int y)
    {
        _stunsInWindow = 0; // the count of the stuns and of the slows starts anew in each round
        _slowsInWindow = 0;
        var wasDead = Dead;
        if (wasDead) PlaceAt(x, y); // dead: not shown; Revive shows him once, there
        if (wasDead) Revive(false);
        RemoveBadStatus(); // what runs on him too (poison, fire, stun, slow), not only the affects that show it
        Health = GetPoint(EPoint.MAX_HP);
        Mana = GetPoint(EPoint.MAX_SP);
        this.SendPoints();
        if (!wasDead) PlaceAt(x, y); // the movement check starts from the start point, and he and the others see him there
        PositionChanged = true;
    }

    /// <summary>The match is over for him: up if dead, with what he had at the entry (the place writes it), and out to the exit</summary>
    internal void LeaveMatch()
    {
        _slowsInWindow = 0; // the counts of a match end with it
        _stunsInWindow = 0;
        if (CopyPlace is { } place) place.Over = true; // a warp that is pending now is tried again by the world each second
        if (Dead) Revive(false);
        RemoveCameInTheMatch(); // what came upon him inside goes, good or bad; what he brought stays
        if (CopyPlace?.Restore is not null) (Health, Mana) = RestoredLife(CopyPlace); // Revive gives the life of a restart
        LeaveToExit();
    }

    /// <summary>The affects he has now: the ones a match leaves alone at the exit and at a death</summary>
    internal HashSet<(uint Type, EApplyType ApplyOn)> NoteBrought() => [.. _activeAffects.Select(a => (a.Type, a.ApplyOn))];

    private void RemoveCameInTheMatch()
    {
        var brought = CopyPlace?.Brought;
        for (var i = _activeAffects.Count - 1; i >= 0; i--)
        {
            var a = _activeAffects[i];
            if (brought is null || !brought.Contains((a.Type, a.ApplyOn))) RemoveAffect(a);
        }
    }

    /// <summary>The life and SP of the entry of a match, never above his maximum now (a match can take an item's bonus away, a level goes up)</summary>
    private (long Health, long Mana) RestoredLife(Place place)
    {
        var (health, mana) = place.Restore!.Value;
        return (Math.Min(health, GetPoint(EPoint.MAX_HP)), Math.Min(mana, GetPoint(EPoint.MAX_SP)));
    }

    public void RecalculateStatusPoints()
    {
        var steps = LevelSteps(GetPoint(EPoint.EXPERIENCE), GetPoint(EPoint.NEEDED_EXPERIENCE));
        var shouldHavePoints = StatusPointRules.Total(Player.Level, steps);

        if (shouldHavePoints <= Player.GivenStatusPoints)
        {
            // A character above the last level that gives points keeps what it was given, spent or not (BAL-04)
            if (Player.Level > StatusPointRules.LastLevel) return;

            // Remove available points if possible
            var tooMuch = Player.GivenStatusPoints - shouldHavePoints;
            if (Player.AvailableStatusPoints < tooMuch)
            {
                tooMuch = Player.AvailableStatusPoints;
            }

            Player.AvailableStatusPoints -= tooMuch;
            Player.GivenStatusPoints -= tooMuch;

            return;
        }

        Player.AvailableStatusPoints += shouldHavePoints - Player.GivenStatusPoints;
        Player.GivenStatusPoints = shouldHavePoints;
    }

    /// <summary>At the highest level of the experience table: no experience is taken, none is shown (the table still lists what the next level would cost)</summary>
    internal bool AtLastLevel => _experienceManager.MaxLevel > 0 && Player.Level >= _experienceManager.MaxLevel; // no table (a test world, not loaded): no last level

    private bool CheckLevelUp()
    {
        var up = false;
        // every level the experience pays, then all the points once (each level sent them before: n levels, n + 1 packets of 1 KB)
        while (GetPoint(EPoint.NEEDED_EXPERIENCE) is var needed and > 0 && GetPoint(EPoint.EXPERIENCE) is var exp && exp >= needed)
        {
            Player.Experience = (uint)(exp - needed); // not SetPoint: it calls CheckLevelUp, which would send the points again
            up = true;
            if (!LevelUp(1, send: false)) break; // at the last level: nothing to gain, nothing to loop on
        }

        if (up)
        {
            this.SendPoints();
            TellGuildOfMe(); // once, however many levels
            return true;
        }

        RecalculateStatusPoints();
        return false;
    }

    /// <summary>Raises the level; <paramref name="send"/> false is a level gained by experience: all the points are left to the caller (once for several levels)</summary>
    private bool LevelUp(int level = 1, bool send = true)
    {
        if (Player.Level + level > _experienceManager.MaxLevel)
        {
            return false;
        }

        var modeBefore = PvpMode;

        AddPoint(EPoint.SKILL, level);

        Player.Level = (byte)(Player.Level + level);
        RefreshPvpMode();

        // Each level-up draws its HP/SP gain once and keeps it; the level-up also refills HP and SP
        for (var i = 0; i < level; i++)
        {
            var (hp, sp) = RollLevelGain();
            Player.RandomHp += hp;
            Player.RandomSp += sp;
        }

        RecalculateMaxHpSp();
        Health = GetPoint(EPoint.MAX_HP);
        Mana = GetPoint(EPoint.MAX_SP);
        RefillStamina();

        if (Player.Level >= PlayerSkills.MINIMUM_LEVEL && (byte)Player.SkillGroup == 0)
        {
            this.SendText(Texts.Skills.ChooseGroup);
        }

        // the flash of the level: a level given (staff, a quest) is for him alone, one gained by experience for all in sight
        if (send)
        {
            this.SendPointChange(EPoint.LEVEL, level);
        }
        else
        {
            ShowPoint(EPoint.LEVEL_STEP, 0, 0);
            ShowPoint(EPoint.LEVEL, level, Player.Level);
        }

        foreach (var entity in NearbyEntities)
        {
            if (entity is not IPlayerEntity other || !IsSeenBy(other)) continue;
            this.SendCharacterAdditional(other.Connection);
        }

        RecalculateStatusPoints();
        if (send) this.SendPoints();
        if (PvpMode != modeBefore) this.SendCharacterUpdate(); // the end of the protection, seen at once
        FeatureEvents.LevelUp.Raise(new(this, Player.Level));
        RaiseQuestEvent(new(QuestEventKind.LevelUp, Player.Level));
        return true;
    }

    /// <summary>A change of the level or of its quarter, to him and to all in sight: the client plays its flash from it</summary>
    private void ShowPoint(EPoint point, int amount, int value) =>
        SendToSight(new CharacterPointChange { Vid = Vid, Type = (byte)point, Amount = amount, Value = value });

    /// <summary>
    /// The attack grade as the original : twice the level plus the job's stat attack,
    /// <c>(4·ST + 2·stat) / 3</c> with the job's <see cref="Job.AttackStatus"/> (ST for warrior and sura, which gives
    /// 2·ST; DX for the ninja; IQ for the shaman). Mounted, the stat attack is at least 2·ST and the horse level adds
    /// a thirtieth of the attack per level (a sixtieth for a sura of skill group 1). Then the attack grade bonus.
    /// </summary>
    internal static uint AttackGrade(uint level, uint st, uint jobStat, int bonus, bool mounted = false,
        uint horseLevel = 0, bool suraGroup1 = false)
    {
        var stat = (4L * st + 2L * jobStat) / 3;
        if (mounted && stat < 2L * st)
        {
            stat = 2L * st; // a job stat set low does not weaken a rider
        }

        var attack = 2L * level + stat;
        if (mounted)
        {
            attack += attack * horseLevel / (suraGroup1 ? 60 : 30);
        }

        return (uint)Math.Clamp(attack + bonus, 0, uint.MaxValue);
    }

    /// <summary>
    /// The Lycan's attack grade: twice the level plus one for each point of vitality, dexterity and intelligence; strength gives
    /// none. A public wiki page gives the vitality's one and the strength's none; the dexterity's and the intelligence's are our
    /// choice, which gives the attack behind the wiki's skill tables (270 at 90 in each of the three). Mounted, the horse level
    /// adds a thirtieth of it a level, as for the others.
    /// </summary>
    internal static uint LycanAttackGrade(uint level, uint ht, uint dx, uint iq, int bonus, uint horseLevel = 0)
    {
        var attack = 2L * level + ht + dx + iq;
        attack += attack * horseLevel / 30; // no horse level on foot
        return (uint)Math.Clamp(attack + bonus, 0, uint.MaxValue);
    }

    /// <summary>What a write left for the next tick: the tick reads this one field, and reaches for nothing when it is empty</summary>
    [Flags]
    private enum Due : byte
    {
        Nothing = 0,
        QuestSteps = 1,
        QuickBar = 2,
    }

    private Due _due;

    /// <summary>A cell of the bag or a worn place was written, or the bar changed: its shortcuts are looked at in the next tick</summary>
    internal void LookAtQuickBar() => _due |= Due.QuickBar;

    private void DoWhatIsDue()
    {
        if (QuestStepsDirty) FlushQuestSteps();
        if ((_due & Due.QuickBar) == 0) return;
        _due &= ~Due.QuickBar; // first: the look itself may take a shortcut off, which asks for another one
        (QuickSlotBar as QuickSlotBar)?.Reconcile();
    }

    public override void Update(TickContext ctx)
    {
        if (Map is null) return; // We don't have a map yet so we aren't spawned

        base.Update(ctx);
        if (_due != Due.Nothing) DoWhatIsDue();
        CheckPartyBonus(ctx);
        Trade?.CheckDistance(this); // only the two players of a trade do any work here
        UpdateMark(ctx.Timestamp);
        CountDownToLeave();
        if (Fishing is not null) (_fishing ??= Services.GetRequiredService<Fishing.FishingService>()).Tick(this);
        if (Digging is not null) (_mining ??= Services.GetRequiredService<Mining.MiningService>()).Tick(this);

        if (CalledHorse is { } called)
        {
            // a warp (the horse is still on the map he left), a copy or a match takes it away; else it follows
            if (called.Map != Map || Map is Pallasite.Game.World.Map { TakesHorses: false } || InMatch) DismissHorse();
            else if (HitClock >= _horseDiesAt)
            {
                var starved = HorseRules.Health(Player, UtcNow.UtcDateTime, _horse) == 0;
                DismissHorse();
                if (starved) this.SendText(Texts.Horse.Died);
            }
            else called.Follow(HitClock, ctx.Timestamp);
        }

        TickStamina();
        if (MountVnum != 0) RefreshHorseBars();
        if (MountVnum != 0 && HitClock >= _throwAt)
        {
            var hiredEnded = _ridingHired;
            GetOffHorse(); // no stamina or no life: it throws him off
            this.SendText(hiredEnded ? Texts.Horse.TicketEnded : HorseRules.Health(Player, UtcNow.UtcDateTime, _horse) == 0 ? Texts.Horse.Died : Texts.Horse.Threw);
        }

        _lastSnapshot ??= ctx.Timestamp;
        if (ctx.ElapsedSince(_lastSnapshot.Value) >= _snapshotInterval)
        {
            _lastSnapshot = ctx.Timestamp;
            SavePlayerSnapshot();
        }

        // the original counts the whole minutes at each save, with the position at that moment; here each whole
        // minute on the tick, the rest carried to the next
        _alignmentMinuteStart ??= ctx.Timestamp;
        var minutes = (int)ctx.ElapsedSince(_alignmentMinuteStart.Value).TotalMinutes;
        if (minutes > 0)
        {
            _alignmentMinuteStart = ctx.Clock.Advance(_alignmentMinuteStart.Value, TimeSpan.FromMinutes(minutes));
            AddAlignment(AlignmentRules.PlayTime(minutes, Alignment,
                _specialGains.RankByTime, this.PositionIsAttr(EMapAttributes.NON_PVP)));
        }

        if (Dead && (_autoTown > TimeSpan.Zero || _standsAfterTheWait || OnWarCopy)) RestartByItself();
        RemoveExpired();
        if (ctx.ElapsedSince(_lastExpiryCheck) >= ExpiryCheckInterval)
        {
            _lastExpiryCheck = ctx.Timestamp;
            CheckExpiry();
            TickWornTime();
            TickOreClocks();
            RefreshLovers();
            TellTheHeart();
            TellTheFeather();
            TellTheMood();
            TickQuestArrows();
        }

        var (hpBefore, spBefore) = (Health, Mana);
        bool hpChanged = false, spChanged = false;

        // every 3 s, the spirit first and then the life (the spirit of a class looks at whether the life is full); poison and a stun add nothing, and the
        // clock goes on. A bar at its maximum has no clock: it begins when the bar drops below the maximum
        var maxSp = GetPoint(EPoint.MAX_SP);
        var maxHp = GetPoint(EPoint.MAX_HP);
        if (Mana < maxSp && !Dead)
        {
            if (!_lastManaRegenTime.HasValue)
            {
                _lastManaRegenTime = ctx.Timestamp;
            }
            else if (ctx.ElapsedSince(_lastManaRegenTime.Value) >= NaturalRecovery.Interval)
            {
                if (!(FeelsPoison || FeelsBleeding || IsDisabled))
                {
                    var step = NaturalRecovery.Sp((long)maxSp, RecoveryNow(), RecoversSpiritByMagic, Health >= maxHp);
                    Mana = Math.Min((int)maxSp, Mana + PlayerUtils.BonusRules.Regen(step, GetBonus(EApplyType.SP_REGEN), _regenScale));
                    spChanged = true;
                }

                _lastManaRegenTime = RegenDue(ctx, _lastManaRegenTime.Value, NaturalRecovery.Interval);
            }
        }
        else
        {
            _lastManaRegenTime = null;
        }

        if (Health < maxHp && !Dead)
        {
            if (!_lastHealthRegenTime.HasValue)
            {
                _lastHealthRegenTime = ctx.Timestamp;
            }
            else if (ctx.ElapsedSince(_lastHealthRegenTime.Value) >= NaturalRecovery.Interval)
            {
                if (!(FeelsPoison || FeelsBleeding || IsDisabled))
                {
                    var step = NaturalRecovery.Hp((long)maxHp, RecoveryNow());
                    Health = Math.Min((int)maxHp, Health + PlayerUtils.BonusRules.Regen(step, GetBonus(EApplyType.HP_REGEN), _regenScale));
                    hpChanged = true;
                }

                _lastHealthRegenTime = RegenDue(ctx, _lastHealthRegenTime.Value, NaturalRecovery.Interval);
            }
        }
        else
        {
            _lastHealthRegenTime = null;
        }

        DrinkElixirs(ctx);

        if (HpRecovery > 0 || SpRecovery > 0)
        {
            RecoverFromPotions(ctx, ref hpChanged, ref spChanged);
        }

        // the regeneration and the potions move the life and the SP only: a packet for each that moved
        if (hpChanged) this.SendPointChange(EPoint.HP, Health - hpBefore);
        if (spChanged) this.SendPointChange(EPoint.SP, Mana - spBefore);
        SendVitalsIfChanged(ctx);
    }

    /// <summary>Each second the pools give back 7 % of the maximum at most; full, they empty</summary>
    private void RecoverFromPotions(TickContext ctx, ref bool hpChanged, ref bool spChanged)
    {
        if (Dead)
        {
            HpRecovery = SpRecovery = 0;
            return;
        }

        if (_lastRecovery is not { } last)
        {
            _lastRecovery = ctx.Timestamp;
            return;
        }

        if (ctx.ElapsedSince(last) < TimeSpan.FromSeconds(1)) return;
        _lastRecovery = ctx.Timestamp;

        var (maxHp, maxSp) = ((long)GetPoint(EPoint.MAX_HP), (long)GetPoint(EPoint.MAX_SP));
        if (HpRecovery > 0)
        {
            var step = Health >= maxHp ? HpRecovery : PlayerUtils.Potions.Step(HpRecovery, maxHp);
            if (Health < maxHp) Health = Math.Min(maxHp, Health + step);
            HpRecovery -= step;
            hpChanged = true;
        }

        if (SpRecovery > 0)
        {
            var step = Mana >= maxSp ? SpRecovery : PlayerUtils.Potions.Step(SpRecovery, maxSp);
            if (Mana < maxSp) Mana = Math.Min(maxSp, Mana + step);
            SpRecovery -= step;
            spChanged = true;
        }
    }

    /// <summary>
    /// Where the next interval counts from: when this one was due, not the tick that noticed it, or every interval
    /// would last up to a tick more, whatever the tick rate. After a pause of a whole interval it starts over: no burst
    /// </summary>
    private static ServerTimestamp RegenDue(TickContext ctx, ServerTimestamp last, TimeSpan interval)
    {
        var due = ctx.Clock.Advance(last, interval);
        return ctx.ElapsedSince(due) < interval ? due : ctx.Timestamp;
    }

    /// <summary>
    /// Expired (<see cref="IsExpired"/>), in the sash window, in the trade window, in the open private shop or with a write in
    /// flight (<see cref="Inventory.Mark"/>): it stays where it is.
    /// <para>
    /// Every way out of a cell asks it. Move in the bag, move onto the equipment, drop and destroy ask
    /// <see cref="CanUnequip"/>, which ends here (one place for those four); use, use on an item, give, sell to an NPC,
    /// add to a trade, add to the sash window, refine, a quest taking it, clearing the bag and the shop's own sale ask
    /// <c>IsHeld</c> where they start. A new way out of a cell asks it too;
    /// <c>ItemDropPersistenceTests.HeldItems</c> tries each hold against the four.
    /// </para>
    /// </summary>
    internal bool IsHeld(ItemInstance item) => AutoElixirs.IsOn(item) || IsHeldElsewhere(item);

    /// <summary><see cref="IsHeld"/> but for an elixir that is on, which a use still switches off</summary>
    internal bool IsHeldElsewhere(ItemInstance item) =>
        IsKey(item) || IsExpired(item) || SashWindow.Holds(item) || Trade?.Holds(this, item) == true || OwnShop?.Holds(item) == true ||
        (Inventory is Inventory bag && bag.IsBusy(item));

    internal Inventory Bag => (Inventory)Inventory;

    /// <summary>
    /// Past the end of its duration: it only leaves through the expiry (<see cref="CheckExpiry"/>). Moving, using,
    /// dropping, selling, giving it or a quest taking it is refused, from its end on and while its delete is in flight, so no write puts
    /// its row back (a move saves the row) and nothing is paid for it. A clock not started yet is not past its end.
    /// </summary>
    internal bool IsExpired(ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (_itemManager.GetItem(item.ItemId) is not { } proto) return false;
        if (SpecialEnded(item, proto)) return true;
        foreach (var limit in proto.Limits)
        {
            var started = (ELimitType)limit.Type switch
            {
                ELimitType.REAL_TIME => item.Sockets[0] != 0,
                ELimitType.REAL_TIME_START_FIRST_USE => item.Sockets[1] != 0,
                _ => (bool?)null,
            };
            if (started is { } s) return s && _time.GetUtcNow().ToUnixTimeSeconds() > item.Sockets[0];
        }

        return false;
    }

    /// <summary>The last expiry delete started (<see cref="CheckExpiry"/>); tests wait on it</summary>
    internal Task ExpiryInFlight { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Items with a duration in their proto limits, as the original's real-time limit: socket 0 is
    /// the end (unix seconds), from when the item is first seen here if it has none. REAL_TIME_START_FIRST_USE: the
    /// clock starts when it is first worn (socket 1, the uses), socket 0 holding the duration until then. An item past
    /// its end is deleted in the database first, then taken out of memory (<see cref="RemoveExpired"/>).
    /// No allocation and no I/O here: only the write-behind queue is given work.
    /// </summary>
    private void CheckExpiry()
    {
        if (_deadLettered) return; // see PersistAsync
        var now = _time.GetUtcNow().ToUnixTimeSeconds();
        if (Inventory is Inventory bag)
        {
            var items = bag.ItemList;
            for (var i = 0; i < items.Count; i++) CheckExpiry(items[i], now, false);
        }

        foreach (var slot in WornSlots)
        {
            if (Inventory.EquipmentWindow.GetItem(slot) is { } item) CheckExpiry(item, now, true);
        }

        foreach (var item in ((Equipment)Inventory.EquipmentWindow).Belt)
        {
            if (item is not null) CheckExpiry(item, now, false);
        }
    }

    private void CheckExpiry(ItemInstance item, long now, bool worn)
    {
        var proto = _itemManager.GetItem(item.ItemId);
        if (proto is null) return;
        if (CheckRealTimeSpecial(item, proto, now)) return;
        foreach (var limit in proto.Limits)
        {
            var type = (ELimitType)limit.Type;
            if (type is not (ELimitType.REAL_TIME or ELimitType.REAL_TIME_START_FIRST_USE)) continue;

            var sockets = item.Sockets;
            var started = type == ELimitType.REAL_TIME ? sockets[0] != 0 : sockets[1] != 0;
            if (!started)
            {
                if (type == ELimitType.REAL_TIME_START_FIRST_USE && !worn) return;
                var duration = type == ELimitType.REAL_TIME_START_FIRST_USE && sockets[0] != 0 ? sockets[0] :
                    limit.Value != 0 ? (long)limit.Value : DEFAULT_ITEM_DURATION;
                sockets[0] = (int)Math.Min(int.MaxValue, now + duration);
                if (type == ELimitType.REAL_TIME_START_FIRST_USE) sockets[1] = 1;
                _writeBehind?.SaveItem(item, _session);
                this.SendItem(item);
            }
            else if (now > sockets[0] && !_expiring.Contains(item) && !Bag.IsBusy(item)) // a write in flight ends first
            {
                _expiring.Add(item);
                Bag.Mark(item); // until its row is gone (RemoveExpired) or the delete failed (_expireFailed)
                ExpiryInFlight = ExpireAsync(item);
            }

            return;
        }
    }

    // Off the tick after the first await: only the database and the cache, memory is the tick's (RemoveExpired)
    private async Task ExpireAsync(ItemInstance item)
    {
        using var move = MoveScope.Begin(MoveReason.Expired);
        try
        {
            await _itemRepository.DeleteItemAsync(item).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            // refused (dead letter: the player is disconnected and gets it back on login, where it expires again);
            // it stays in _expiring, so this session does not try again
            _logger.LogError(e, "Could not delete the expired item {ItemId}", item.Id);
            _expireFailed.Enqueue(item);
            return;
        }

        _expired.Enqueue(item);
        try
        {
            await item.DestroyAsync(_cacheManager).ConfigureAwait(false);
        }
        catch (Exception e)
        {
            _logger.LogWarning(e, "Could not remove the expired item {ItemId} from the cache", item.Id);
        }
    }

    /// <summary>Tick: the items whose rows are gone leave the inventory or the body (the look is sent again)</summary>
    private void RemoveExpired()
    {
        while (_expireFailed.TryDequeue(out var failed)) Bag.Unmark(failed);
        while (_expired.TryDequeue(out var item))
        {
            Bag.Unmark(item);
            _expiring.Remove(item);
            // only where it still is: a slot's new item is not touched
            if (!ReferenceEquals(GetItem(item.Window, (ushort)item.Position), item)) continue;
            RemoveItem(item);
            this.SendRemoveItem(item.Window, (ushort)item.Position);
        }
    }

    public override EBattleType GetBattleType()
    {
        return EBattleType.MELEE;
    }

    public override int GetMinDamage()
    {
        if (Form is { } form) return (int)form.DamageRange.ElementAtOrDefault(0); // the weapon does not count in a form
        var weapon = Inventory.EquipmentWindow.Weapon;
        if (weapon is null) return 0;
        var item = _itemManager.GetItem(weapon.ItemId);
        if (item is null) return 0;
        return item.Values[3];
    }

    public override int GetMaxDamage()
    {
        if (Form is { } form) return (int)form.DamageRange.ElementAtOrDefault(1);
        var weapon = Inventory.EquipmentWindow.Weapon;
        if (weapon is null) return 0;
        var item = _itemManager.GetItem(weapon.ItemId);
        if (item is null) return 0;
        return item.Values[4];
    }

    public override int GetBonusDamage()
    {
        if (Form is not null) return 0;
        var weapon = Inventory.EquipmentWindow.Weapon;
        if (weapon is null) return 0;
        var item = _itemManager.GetItem(weapon.ItemId);
        if (item is null) return 0;
        return item.Values[5];
    }

    public int Alignment => Player.Alignment;

    /// <summary>500 rank points (a tenth of the alignment is shown) back towards zero, the bean and the points in one write unit</summary>
    internal async Task EatZenBeanAsync(ItemInstance bean)
    {
        if (Player.Alignment >= 0)
        {
            this.SendText(Texts.Items.ZenBeanNotNeeded);
            return;
        }

        // worked out where it is given. It cannot be 0 there: nothing yields between the check above and the effect (in a write
        // unit the item's row is only queued), and another bean meanwhile already finds the rank this one raised
        var gain = 0;
        await UseOneAsync(bean, effect: () =>
        {
            gain = Math.Clamp(-Player.Alignment, 0, 5000);
            AddAlignment(gain);
        }, undo: () => AddAlignment(-gain));
        this.SendText(Texts.Items.ZenBeanEaten, (gain + 9) / 10); // the shown points are whole
    }

    public void AddAlignment(int amount)
    {
        var before = Player.Alignment;
        Player.Alignment = AlignmentRules.Clamp((long)before + amount);
        if (before / 10 != Player.Alignment / 10)
        {
            this.SendCharacterUpdate();
        }

        if (before / 10 >= 0 && Player.Alignment / 10 < 0 && DeathItemRules is { Enabled: true } rules) this.SendText(Texts.Combat.RankNegative, rules.MinLevel);
    }

    public override void AddPoint(EPoint point, int value)
    {
        if (value == 0)
        {
            return;
        }

        switch (point)
        {
            case EPoint.LEVEL:
                if (LevelUp(value)) TellGuildOfMe();
                break;
            case EPoint.EXPERIENCE:
                if (AtLastLevel || _experienceManager.GetNeededExperience((byte)GetPoint(EPoint.LEVEL)) == 0)
                {
                    // we cannot add experience if no level up is possible (at the last level none is taken)
                    return;
                }

                var before = Player.Experience;
                Player.Experience = AddedExperience(Player.Experience, value);

                if (value > 0)
                {
                    var partialLevelUps = CalcPartialLevelUps(before, GetPoint(EPoint.EXPERIENCE),
                        GetPoint(EPoint.NEEDED_EXPERIENCE));
                    if (partialLevelUps > 0)
                    {
                        if (!Dead)
                        {
                            Health = GetPoint(EPoint.MAX_HP);
                            Mana = GetPoint(EPoint.MAX_SP);
                        }

                        for (var i = 0; i < partialLevelUps; i++)
                        {
                            RecalculateStatusPoints();
                        }
                    }

                    var levelled = CheckLevelUp();
                    if ((levelled || partialLevelUps > 0) && !AtLastLevel)
                    {
                        var needed = GetPoint(EPoint.NEEDED_EXPERIENCE); // a level gained starts its quarters again
                        var done = LevelSteps(Player.Experience, needed);
                        for (var step = levelled ? 1 : LevelSteps(before, needed) + 1; step <= done; step++) ShowPoint(EPoint.LEVEL_STEP, 1, step);
                    }
                }

                break;
            case EPoint.GOLD:
                var gold = Player.Gold + value;
                Player.Gold = (uint)Math.Min(uint.MaxValue, Math.Max(0, gold));
                SavePlayerSnapshot();
                break;
            case EPoint.ST:
                Player.St += (byte)value;
                break;
            case EPoint.DX:
                Player.Dx += (byte)value;
                break;
            case EPoint.HT:
                Player.Ht += (byte)value;
                RecalculateMaxHpSp();
                break;
            case EPoint.IQ:
                Player.Iq += (byte)value;
                RecalculateMaxHpSp();
                break;
            case EPoint.HP:
                if (value <= 0)
                {
                    // 0 gets ignored by client
                    // Setting the Hp to 0 does not register as killing the player
                }
                else if (value > GetPoint(EPoint.MAX_HP))
                {
                    Health = GetPoint(EPoint.MAX_HP);
                }
                else
                {
                    Health = value;
                }

                break;
            case EPoint.SP:
                if (value <= 0)
                {
                    // 0 gets ignored by client
                }
                else if (value > GetPoint(EPoint.MAX_SP))
                {
                    Mana = GetPoint(EPoint.MAX_SP);
                }
                else
                {
                    Mana = value;
                }

                break;
            case EPoint.STATUS_POINTS:
                Player.AvailableStatusPoints += (uint)value;
                break;
            case EPoint.STAT_RESET_COUNT:
                Player.StatResetCount = (uint)Math.Max(0, Player.StatResetCount + value);
                break;
            case EPoint.SKILL:
                Player.AvailableSkillPoints += (uint)value;
                break;
            case EPoint.SUB_SKILL:
                break; // worked out from the level and the skills (SupportPointsLeft): learning a skill is what spends one
            case EPoint.HORSE_SKILL:
                SetRidingPoints(RidingPoints + value);
                break;
            case EPoint.PLAY_TIME:
                Player.PlayTime += (uint)value;
                break;
            default:
                _logger.LogError("Failed to add point to {Point}, unsupported", point);
                break;
        }
    }

    internal static int CalcPartialLevelUps(uint before, uint after, uint requiredForNextLevel)
    {
        if (after >= requiredForNextLevel) return 0;

        return LevelSteps(after, requiredForNextLevel) - LevelSteps(before, requiredForNextLevel);
    }

    /// <summary>The quarters of a level done, 0 to 3: a quarter is the experience for the next level divided by four, rounded down</summary>
    internal static int LevelSteps(uint experience, uint requiredForNextLevel)
    {
        var quarter = requiredForNextLevel / 4;
        return quarter == 0 ? 0 : (int)Math.Min(3, experience / quarter);
    }

    public override void SetPoint(EPoint point, uint value)
    {
        switch (point)
        {
            case EPoint.LEVEL:
                var targetLevel = Math.Max((uint)1, value);

                if (_experienceManager.MaxLevel > 0)
                {
                    targetLevel = Math.Min(targetLevel, _experienceManager.MaxLevel);
                }

                if (targetLevel == Player.Level)
                {
                    break;
                }

                if (_experienceManager.MaxLevel == 0)
                {
                    // Fallback for setups without exp.csv: allow explicit GM level assignment.
                    Player.Level = (byte)targetLevel;
                    RecalculateStatusPoints();
                }
                else if (targetLevel > Player.Level)
                {
                    LevelUp((int)(targetLevel - Player.Level));
                }
                else
                {
                    Player.Level = (byte)targetLevel;
                    RecalculateStatusPoints();
                }

                // Setting the level (GM) redraws the gain like the original's point reset:
                // one draw times the levels above 1
                RefreshPvpMode();
                var (hp, sp) = RollLevelGain();
                Player.RandomHp = (uint)(Player.Level - 1) * hp;
                Player.RandomSp = (uint)(Player.Level - 1) * sp;
                RecalculateMaxHpSp();

                this.SendCharacterUpdate();
                TellGuildOfMe();
                break;
            case EPoint.EXPERIENCE:
                if (AtLastLevel) break; // none is taken at the last level
                Player.Experience = value;
                CheckLevelUp();
                break;
            case EPoint.GOLD:
                Player.Gold = value;
                SavePlayerSnapshot();
                break;
            case EPoint.PLAY_TIME:
                Player.PlayTime = value;
                break;
            case EPoint.SKILL:
                Player.AvailableSkillPoints = (byte)value;
                break;
            default:
                _logger.LogError("Failed to set point to {Point}, unsupported", point);
                break;
        }
    }

    private static readonly TimeSpan PartyBonusCheckInterval = TimeSpan.FromSeconds(1);
    private ServerTimestamp? _lastPartyBonusCheck;

    private bool _partyPlacesTurn; // every second look of CheckPartyBonus (every 2 s) tells the places: nothing of its own runs in the tick
    private PartyPlacesTold _partyPlacesTold;
    private PlaceView[]? _partyPlacesBuffer;
    private PlaceView[]? _partyPlacesParty;

    /// <summary>
    /// B2-39, kind 5: every 2 seconds, where the party's members are who are on this map (the same copy) and out of sight (beyond the view distance), to a client
    /// that asked for notices. Sent only when something changed, and an empty one, once, when nobody is out of sight any more. Nothing in an arena match, a duel
    /// or a guild war, where a position told is a position seen. A packet waits in the connection's queue and is written later, so a payload is not reused (a 13 to 97 byte array, only when something changed)
    /// </summary>
    private void TellPartyPlaces()
    {
        if (!NoticesAsked) return;
        var party = Party;
        if (party is null && !_partyPlacesTold.Holds) return;
        var count = 0;
        var hash = 0;
        if (party is not null)
        {
            var mates = MatesOf(party.Members);
            var view = _partyPlacesParty ??= new PlaceView[PartyData.MaxMembers];
            var buffer = _partyPlacesBuffer ??= new PlaceView[Notice.PartyPlacesMax];
            var n = Math.Min(mates.Length, view.Length);
            for (var i = 0; i < n; i++) view[i] = mates[i] is { } m ? ViewOfPlace(m) : new PlaceView(0, null, 0, 0, true, false);
            count = PartyPlaces.Far(ViewOfPlace(this), view.AsSpan(0, n), VIEW_DISTANCE, buffer, out hash);
        }

        if (!_partyPlacesTold.Changed(count, hash)) return;
        var payload = Notice.PartyPlacesBuffer(count);
        for (var i = 0; i < count; i++) Notice.SetPartyPlace(payload, i, _partyPlacesBuffer![i].Id, _partyPlacesBuffer[i].X, _partyPlacesBuffer[i].Y);
        this.SendNotice(Notice.PartyPlaces(payload));
    }

    // Guarded: every later state that hides a player, and every later kind of war, must be added to this flag
    private static PlaceView ViewOfPlace(PlayerEntity p) => new(p.Player.Id, p.Map, p.PositionX, p.PositionY, p.LeftTheGame, p.InMatch || p.InDuel || p.InWarFight);

    /// <summary>
    /// Once a second, for each player from a different start (a tenth of a second apart by character id, so not all in one tick): the places of the party,
    /// every 2 s; and every <see cref="RoleLookInterval"/> the bonus of the member's role (<see cref="LookAtRole"/>), which comes and goes with the party,
    /// the leader's Leadership and the distance to him. A player with no party and no role costs nothing here
    /// </summary>
    internal void CheckPartyBonus(TickContext ctx)
    {
        _lastPartyBonusCheck ??= ctx.Rewind(TimeSpan.FromMilliseconds(Player.Id % 10 * 100));
        if (ctx.ElapsedSince(_lastPartyBonusCheck.Value) < PartyBonusCheckInterval) return;
        _lastPartyBonusCheck = ctx.Timestamp;
        if (_heldEffects.Count > 0) PutBackGuildEffects();
        if (_guildEffects) LookAtGuildEffects();
        if (Player.HorseName is not null) LookAtHorseName();
        if (_partyPlacesTurn = !_partyPlacesTurn) TellPartyPlaces();
        if (Party is null && _role == 0) return;
        _lastRoleLook ??= ctx.Rewind(TimeSpan.FromMilliseconds(Player.Id % 30 * 100));
        if (ctx.ElapsedSince(_lastRoleLook.Value) < RoleLookInterval) return;
        _lastRoleLook = ctx.Timestamp;
        LookAtRole();
    }

    private void Inventory_OnSlotChanged(object? sender, SlotChangedEventArgs args)
    {
        CountOreSlot(args.Slot, args.ItemInstance);
        RecalculateEquipmentBonus();
        switch (args.Slot)
        {
            case EquipmentSlot.WEAPON:
                if (args.ItemInstance is not null)
                {
                    var item = _itemManager.GetItem(args.ItemInstance.ItemId);
                    Player.MinWeaponDamage = item?.MinWeaponDamage ?? 0;
                    Player.MaxWeaponDamage = item?.MaxWeaponDamage ?? 0;
                }
                else
                {
                    Player.MinWeaponDamage = 0;
                    Player.MaxWeaponDamage = 0;
                }

                break;
        }
    }

    /// <summary>
    /// The attack the character window shows (points 29 and 30, from and to): <see cref="Entity.AttackBeforeVictim"/> at the weapon's lowest
    /// and highest roll and a hit rate of 1, so no victim, no defence, no bonus against a race. With a bell or a fan it is the normal hit, not the magic of the skills
    /// </summary>
    private uint ShownAttack(int weaponRoll) => (uint)Math.Max(AttackBeforeVictim(weaponRoll, 1), 0);

    /// <summary>The party's attacker bonus the window last showed (it is part of every hit, so of the attack shown)</summary>

    public override uint GetPoint(EPoint point)
    {
        switch (point)
        {
            case EPoint.LEVEL:
                return Player.Level;
            case EPoint.EXPERIENCE:
                return AtLastLevel ? 0 : Player.Experience;
            case EPoint.NEEDED_EXPERIENCE:
                return AtLastLevel ? 0 : _experienceManager.GetNeededExperience(Player.Level);
            case EPoint.HP:
                return (uint)Health;
            case EPoint.SP:
                return (uint)Mana;
            case EPoint.STAMINA:
                return _stamina.Enabled ? (uint)Math.Max(0, Player.Stamina) : 0;
            case EPoint.MAX_STAMINA:
                return (uint)MaxStamina;
            case EPoint.MAX_HP:
                return KeptMax(life: true);
            case EPoint.MAX_SP:
                return KeptMax(life: false);
            case EPoint.ST:
                return BodyStat(Player.St, GetBonus(EApplyType.STR), HorseRules.Stats(RidingLevel).Str); // the food and the worn items that give strength
            case EPoint.HT:
                return BodyStat(Player.Ht, GetBonus(EApplyType.CON), HorseRules.Stats(RidingLevel).Vit); // the defence: the horse's VIT and the bonus count; the life is worked out from the own VIT and the bonus
            case EPoint.DX:
                return BodyStat(Player.Dx, GetBonus(EApplyType.DEX), HorseRules.Stats(RidingLevel).Dex);
            case EPoint.IQ:
                return BodyStat(Player.Iq, GetBonus(EApplyType.INT), HorseRules.Stats(RidingLevel).Int);
            case EPoint.ATTACK_SPEED: // the speed the server counts (170 at most): the client paces its swings by this point
                return AttackSpeed;
            case EPoint.MOVE_SPEED: // the speed the server counts (200 at most): the client paces its steps by this point
                return MovementSpeed;
            case EPoint.GOLD:
                return Player.Gold;
            case EPoint.MIN_WEAPON_DAMAGE:
                return Player.MinWeaponDamage;
            case EPoint.MAX_WEAPON_DAMAGE:
                return Player.MaxWeaponDamage;
            case EPoint.MIN_ATTACK_DAMAGE:
                return ShownAttack(GetMinDamage());
            case EPoint.MAX_ATTACK_DAMAGE:
                return ShownAttack(GetMaxDamage());
            case EPoint.ATTACK_GRADE:
                if (Player.PlayerClass.GetClass() == EPlayerClass.LYCAN)
                {
                    return LycanAttackGrade(GetPoint(EPoint.LEVEL), GetPoint(EPoint.HT), GetPoint(EPoint.DX), GetPoint(EPoint.IQ),
                        GetBonus(EApplyType.ATT_GRADE_BONUS), RidingLevel);
                }

                return AttackGrade(GetPoint(EPoint.LEVEL), GetPoint(EPoint.ST),
                    _jobManager.Get(Player.PlayerClass)?.AttackStatus is EPoint stat and (EPoint.ST or EPoint.DX or
                        EPoint.IQ or EPoint.HT)
                        ? GetPoint(stat)
                        : GetPoint(EPoint.ST), GetBonus(EApplyType.ATT_GRADE_BONUS), RidingLevel > 0, RidingLevel,
                    Player.PlayerClass.GetClass() == EPlayerClass.SURA && Player.SkillGroup == ESkillGroup.BRANCH_A);
            case EPoint.DEFENCE:
            case EPoint.DEFENCE_GRADE:
                // the level and the vitality are what it is worked out from, and there are many ways to change them (a level, a point, a point taken back, a command): the value is
                // worked out again when it is read and either has moved, never on a tick
                if (_defenceFrom != DefenceKey()) CalculateDefence();
                return (uint)Math.Max(0L, _defence + Math.Max(0L,
                    GetBonus(EApplyType.DEF_GRADE_BONUS) + GetBonus(EApplyType.DEF_GRADE)) - DefenceCut);
            // For the character window only: no damage reads them (the classic game shows them and never uses them). A form (a player that
            // became a monster) shows the same numbers as its physical ones
            case EPoint.MAGIC_ATTACK_GRADE:
                if (Form is not null) return GetPoint(EPoint.ATTACK_GRADE);
                return (uint)Math.Max(0L, 2L * GetPoint(EPoint.LEVEL) + 2L * GetPoint(EPoint.IQ) + GetBonus(EApplyType.MAGIC_ATT_GRADE));
            case EPoint.MAGIC_DEFENCE_GRADE:
                if (Form is not null) return GetPoint(EPoint.DEFENCE_GRADE);
                if (_defenceFrom != DefenceKey()) CalculateDefence();
                var armour = (long)_armourPart + GetBonus(EApplyType.DEF_GRADE_BONUS) + GetBonus(EApplyType.DEF_GRADE);
                return (uint)Math.Max(0L, GetPoint(EPoint.LEVEL) + (3L * GetPoint(EPoint.IQ) + GetPoint(EPoint.HT)) / 3 + armour / 2 +
                    GetBonus(EApplyType.MAGIC_DEF_GRADE));
            case EPoint.STATUS_POINTS:
                return Player.AvailableStatusPoints;
            case EPoint.STAT_RESET_COUNT:
                return Player.StatResetCount;
            case EPoint.PLAY_TIME:
                return (uint)TimeSpan.FromMilliseconds(Player.PlayTime).TotalMinutes;
            case EPoint.SKILL:
                return Player.AvailableSkillPoints;
            case EPoint.SUB_SKILL:
                return Skills is PlayerSkills support ? support.SupportPointsLeft() : 0; // worked out, not kept: see SupportPointsLeft
            case EPoint.HORSE_SKILL:
                return (uint)RidingPoints;
            case EPoint.ATTACK_BONUS: // his own attack, with the form's percent on top
                return (uint)FormAttackPercent;
            case EPoint.LEVEL_STEP or EPoint.ATTACK_BONUS_INSECT or EPoint.ATTACK_BONUS_DESERT or EPoint.ATTACK_BONUS_TREE or EPoint.DEFENCE_BONUS:
                return 0; // a step is told when it is gained; nothing gives the others yet
            default:
                if (_pointToApply.TryGetValue(point, out var applyType))
                {
                    var bonus = GetBonus(applyType);
                    return bonus > 0 ? (uint)bonus : 0;
                }

                // once per point: the hit reads ATTACK_BONUS and others on every attack, and this logged each time,
                // with a new array of every EPoint to check it (rule 5 and 8)
                if ((uint)point < (uint)_unimplementedLogged.Length && !_unimplementedLogged[(int)point] &&
                    Enum.IsDefined(point))
                {
                    _unimplementedLogged[(int)point] = true;
                    _logger.LogWarning("Point {Point} is not implemented on player (logged once)", point);
                }

                return 0;
        }
    }

    private async Task PersistAsync()
    {
        await YangSettledAsync(); // a yang unit of the market is in flight: its outcome first
        // The logout save is a unit of its own, whatever flow began it (a kick or a close inside a write unit)
        _writeBehind?.DetachUnit();
        if (_deadLettered || _yangUnknown)
        {
            return; // memory has a change the database refused; the next login reads the database
        }

        await _dbLock.WaitAsync();
        try
        {
            // despawned and disposed by the tick: the save that ran with the despawn already has everything
            if (Volatile.Read(ref _scopeDisposed) == 1) return;

            using (var unit = BeginWriteUnit())
            {
                // Skills, the time left of the affects (the original saves them at logout) and the character in
                // one transaction, after what was queued before (FIFO). On the tick: only the logout
                // (World.DespawnPlayerAsync) gets here, and it runs there (S1-60, S1-53)
                Skills.Save();
                SaveAffects();
                SaveWornTimes();
                SaveElixirs();
                BookOreClocks();
                SyncRow();
                var playerManager = _scope.ServiceProvider.GetRequiredService<IPlayerManager>();
                await playerManager.SetPlayerAsync(Player);
                try
                {
                    await unit.CommitAsync();
                }
                catch (DeadLetterException e) when (e.InnerException is null && _deadLettered)
                {
                    return; // discarded: an earlier change (a book read) was refused; memory has it, the next login reads the database
                }
            }

            _saved = true;
            // The character is in the database: a bar it refuses (alone, queued behind it) must neither disconnect
            // nor fail the warp. It is not in the unit: refused with the character, it would take it along.
            _exiting = true;
            try
            {
                await QuickSlotBar.PersistAsync();
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Saving the quick slots of {Name} failed", Name);
            }
        }
        finally
        {
            _dbLock.Release();
            // Dekker with Dispose (flag store, then count load in Wait(0), which has a lock-free fast path):
            // without the barrier this load can pass the release and both sides miss the scope
            Thread.MemoryBarrier();
            // Dispose ran while this save held the lock: it left the scope to us
            if (_disposeRequested) TryDisposeScope();
        }
    }

    // The handlers that run, by packet name, under the lock; the TaskCompletionSource is made only when somebody waits (no allocation for each packet)
    private readonly object _handlersLock = new();
    private readonly List<string> _running = [];
    private TaskCompletionSource? _handlersIdle;

    /// <summary>How long a handler may run after its player left before one warning names its packet (a test shortens it)</summary>
    internal TimeSpan HandlerWarnAfter { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>How long a warp waits for the handlers that still run before one line in the log names them (it goes on waiting; a test shortens it)</summary>
    internal TimeSpan HandlerWarpWait { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Lines the warp wrote about handlers that kept it waiting (read by tests)</summary>
    internal int SlowHandlerWarnings { get; private set; }

    private string RunningNames()
    {
        lock (_handlersLock) return string.Join(", ", _running);
    }

    /// <summary>
    /// Counts a packet handler of this player that was just started (<paramref name="packet"/> names it in the logs) and ends the count when
    /// <paramref name="handling"/> ends. Call it on the same turn that started the handler. The scope of the player is not disposed while one runs:
    /// the last one to end disposes it if the player was disposed meanwhile (as the save does), so a handler in the middle of founding a guild or
    /// reading the storage never meets a disposed context. Work that a handler starts without awaiting it is not counted: it must be awaited or take a
    /// scope of its own (the guild and storage handlers were looked through once: none starts such work on the services of the player).
    /// </summary>
    internal async Task RunHandlerAsync(string packet, Task handling)
    {
        lock (_handlersLock) _running.Add(packet);
        try
        {
#pragma warning disable VSTHRD003 // a handler started by the caller on this turn
            await handling;
#pragma warning restore VSTHRD003
        }
        finally
        {
            TaskCompletionSource? idle = null;
            lock (_handlersLock)
            {
                _running.Remove(packet);
                if (_running.Count == 0)
                {
                    idle = _handlersIdle;
                    _handlersIdle = null;
                }
            }

            idle?.TrySetResult();
            Thread.MemoryBarrier(); // store-load, as in Dispose: the count is visible before the flag is read
            if (_disposeRequested) TryDisposeScope();
        }
    }

    /// <summary>
    /// Ends when no handler of this player runs (all of them, not only the last one). After <see cref="HandlerWarpWait"/> one line in the log names
    /// the packets, and it goes on waiting: nothing of the old side may be written after the hand-over. Never blocks a thread: the warp is in the tick.
    /// </summary>
    internal async Task WaitForHandlersAsync()
    {
        Task idle;
        lock (_handlersLock)
        {
            if (_running.Count == 0) return;
            idle = (_handlersIdle ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
        }

#pragma warning disable VSTHRD003 // completed by the handlers of this player, never by a task that waits for this one
        try
        {
            await idle.WaitAsync(HandlerWarpWait);
        }
        catch (TimeoutException)
        {
            SlowHandlerWarnings++;
            _logger.LogWarning("The warp of {Name} still waits for handlers: {Packets}", Name, RunningNames());
            await idle;
        }
#pragma warning restore VSTHRD003
    }

    /// <summary>One warning, a while after the player left, naming the packets whose handlers still run (they keep the scope of the player open)</summary>
    internal async Task<bool> WarnOfLateHandlersAsync()
    {
        await Task.Delay(HandlerWarnAfter);
        var names = RunningNames();
        if (names.Length == 0) return false;
        _logger.LogWarning("{Name} left {Seconds:F0} s ago and these handlers still run: {Packets}", Name, HandlerWarnAfter.TotalSeconds, names);
        return true;
    }

    private bool HandlersRun
    {
        get
        {
            lock (_handlersLock) return _running.Count > 0;
        }
    }

    /// <summary>
    /// Disposes _scope (its DbContext) unless a save holds it; then the save does it when it ends. Never waits:
    /// Dispose runs in the tick (Map.Update), and a second OnCloseAsync can still be saving this player on its
    /// connection thread. Disposing under it closed the SQLite connection with an active statement ("Tick failed",
    /// SQLite Error 5) or failed the save with ObjectDisposedException.
    /// </summary>
    private void TryDisposeScope()
    {
        if (HandlersRun || !_dbLock.Wait(0)) return; // try-acquire, never blocks: the holder sees _disposeRequested on release
        try
        {
            if (Interlocked.Exchange(ref _scopeDisposed, 1) == 0) _scope.Dispose();
        }
        finally
        {
            _dbLock.Release();
        }
    }

    /// <summary>Queues the player row and waits for its commit; throws if it was refused or the player is dead-lettered</summary>
    internal async Task SavePlayerCommittedAsync()
    {
        await YangSettledAsync();
        if (_yangUnknown) throw new DeadLetterException("The outcome of a yang unit of this player is not known: nothing of it is written again");
        if (_writeBehind is null)
        {
            return;
        }

        if (_deadLettered)
        {
            throw new DeadLetterException("A change of this player was refused before (write-behind dead letter)");
        }

        SyncRow();
        await _writeBehind.SavePlayerCommittedAsync(Player, _session);
    }

    /// <summary>The player's row as it is now and the guild's credit, as one unit (inside <see cref="AssemblingYang"/>)</summary>
    internal Task DonateGuildExperienceAsync(GuildDonation donation)
    {
        if (_deadLettered || _handedOver || _yangUnknown) throw new DeadLetterException("Nothing of this session is written any more");
        SyncRow();
        return _writeBehind!.DonateGuildExperienceAsync(Player, donation, _session);
    }

    /// <summary>
    /// A change of the money of his guild with his row, in one unit: a withdrawal's row has the yang already, memory gets it when it is
    /// written; a deposit's yang has left memory before
    /// </summary>
    internal Task MoveGuildMoneyAsync(GuildMoney money)
    {
        if (_deadLettered || _handedOver || _yangUnknown) throw new DeadLetterException("Nothing of this session is written any more");
        SyncRow();
        var memory = Player.Gold;
        if (money.Amount < 0) Player.Gold = (uint)(memory - money.Amount);
        try
        {
            return _writeBehind!.MoveGuildMoneyAsync(Player, money, _session); // copies the row before it returns
        }
        finally
        {
            Player.Gold = memory;
        }
    }

    /// <summary>
    /// Queues a copy of the player row (no I/O, safe in the tick). Also on every gold change, so the queue (FIFO)
    /// commits a loss before the gain that follows it (drop then pickup, pay then get the item): no dupe after a
    /// crash. Code that moves value between an item and gold does it in one unit (<see cref="BeginWriteUnit"/>).
    /// </summary>
    // ponytail: the tick snapshot and a handler's (shop unit) run on different threads until S1-01; a tick
    // snapshot in the middle of a unit can be queued before it.
    internal void SavePlayerSnapshot()
    {
        if (_deadLettered || _handedOver || _yangUnknown)
        {
            return; // see PersistAsync
        }

        if (_yangFlight > 0 && !_assembling)
        {
            _snapshotDue = true; // a yang unit is in flight: one is written when its outcome is known
            return;
        }

        SyncRow();
        _writeBehind?.SavePlayer(Player, _session);
        if (_yangFlight == 0) _snapshotDue = false; // the snapshot of a unit goes back with it: what was due stays due
    }

    // What the row takes from the entity at each save. The exit first: inside a copy the position is the original map's
    // coordinates, and the database must never have it. The life and the SP too, so a warp or a relogin does not heal.
    // A dead player is saved alive with the life of a restart: where he fell (StandsWhereHeFell; SaveLoggedOutDead keeps the
    // wait), in the town where no restart on the spot is allowed, and at the exit of a copy
    private void SyncRow()
    {
        if (MountVnum != 0 || CalledHorse is not null) HorseRules.Checkpoint(Player, UtcNow.UtcDateTime, _horse, riding: MountVnum != 0); // outside, ridden or beside him: a crash gives no life back
        (Player.PositionX, Player.PositionY) = CopyPlace?.Exit ?? WarpTo ??
            (Dead && !Restart.HereAllowed ? Restart.Town ?? TownPoint() : null) ?? (PositionX, PositionY);
        (Player.Health, Player.Mana) = (CopyPlace?.Restore is not null ? RestoredLife(CopyPlace) : ((long, long)?)null) ?? (Dead
            ? (StandsWhereHeFell && Restart.HereFull) || Restart.TownFull
                ? (GetPoint(EPoint.MAX_HP), GetPoint(EPoint.MAX_SP))
                : (PlayerConstants.RESPAWN_HEALTH, PlayerConstants.RESPAWN_MANA)
            : (Health, Mana));
    }

    /// <summary>The town of this player's empire on its map, if the map has one</summary>
    private (int X, int Y)? TownPoint() => Map is null ? null : TownPointOn(Map);

    /// <summary>The map's own place for who of this empire enters it: where a player with a bad position goes</summary>
    internal (int X, int Y)? TownPointOn(IMap map) =>
        TryGetTownCoordinates(Player.Empire, map, out var c) ? ((int)c.Value.X, (int)c.Value.Y) : null;

    /// <summary>
    /// The copy this player is in closes: it goes to the exit of its place. A warp that cannot be made ends the session: the player must not
    /// stay in a copy that goes away, and the next login is at the exit. On the tick
    /// </summary>
    internal bool LeaveCopy()
    {
        if (CopyPlace is null) return false;
        _ = RunOnTheTickAsync(() =>
        {
            LeaveToExit();
            return Task.CompletedTask;
        });
        return true;
    }

    /// <summary>
    /// The way out a player asks for (the guard, the command): not while it fights, unless it is dead. The server's own ways out (the end of the
    /// copy, a death restart) call <see cref="LeaveToExit"/> and <see cref="LeaveCopy"/> and wait for nothing. False: there is no copy.
    /// </summary>
    internal bool LeaveByWill(int fightSeconds)
    {
        if (CopyPlace is null) return false;
        if (InMatch) this.SendText(Texts.Match.UseArena); // the exit of a match is /arena leave: it puts back what he had and takes what came inside
        else if (!Dead && InFight(fightSeconds)) this.SendText(Texts.Dungeons.Fighting, fightSeconds);
        else LeaveCopy();
        return true;
    }

    internal void LeaveToExit()
    {
        if (CopyPlace is not { } place || LeftTheGame || WarpTo is not null) return;
        var (x, y) = place.Exit;
        if (_world.GetMapAt((uint)x, (uint)y) is { } onExit && place.Slot > 0) (x, y) = Pallasite.Game.Dungeons.DungeonManager.Spread(onExit, (x, y), place.Slot); // not all on one point
        // an exit on a map that is not open would keep him in the copy: he goes to the start of his kingdom
        if (_world.GetMapAt((uint)x, (uint)y) is { } exitMap && !MayEnter(exitMap.Name) &&
            _scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Empire.TryGetValue(Empire, out var start) == true)
            (x, y) = ((int)start.X, (int)start.Y);
        Warp(x, y, entering: false, trusted: true);
        // no way there: the start of his kingdom, and only then the end of the session
        if (WarpTo is null && _scope.ServiceProvider.GetService<IOptions<GameOptions>>()?.Value.Empire.TryGetValue(Empire, out var home) == true)
            Warp((int)home.X, (int)home.Y, entering: false, trusted: true);
        if (WarpTo is null) Connection.Close();
    }

    // The database refused a change of this player (ADR-003): the next login reads it from the database again
    private void OnDeadLettered(uint playerId, long session)
    {
        if (playerId == Player.Id && session == SessionNumber && !_exiting)
        {
            _deadLettered = true;
            _logger.LogError("Disconnecting player {PlayerId}: a change of it could not be saved", playerId);
            Connection.Close();
        }
    }

    /// <summary>
    /// A later selection of this character holds the database: this session writes nothing more and ends. Unlike a
    /// refused bar (<see cref="_exiting"/>) this also counts after the character was committed: the warp that follows
    /// would send the client to a core that reads what the later session left, and this one is not the session of the
    /// character any more.
    /// </summary>
    private void OnSuperseded(uint playerId, long session)
    {
        if (playerId == Player.Id && session == SessionNumber)
        {
            _deadLettered = true;
            _logger.LogWarning("Closing player {PlayerId}: the character was selected again", playerId);
            Connection.Close();
        }
    }

    /// <summary>Queues the skill's row (no I/O): inside <see cref="BeginWriteUnit"/> it goes with the unit</summary>
    internal void SaveSkill(Skill skill)
    {
        if (!_deadLettered) _writeBehind?.SaveSkill(skill, _session);
    }

    /// <summary>Queues the state of a quest (no I/O): inside <see cref="BeginWriteUnit"/> it goes with the unit</summary>
    /// <summary>The quest of a line of the quest page by the index the client was given (the order of the player's quests), or null</summary>
    internal Pallasite.Game.Quest.Quest? QuestOfLetter(uint index) =>
        index is >= 1 and <= 1000 ? Quests.Values.ElementAtOrDefault((int)index - 1) as Pallasite.Game.Quest.Quest : null;

    /// <summary>The lines of the quest page: of the quest with this id, or of all of them (<paramref name="questId"/> null), at login</summary>
    internal void SendQuestLetters(string? questId = null)
    {
        if (questId is null) { QuestStepsAnswered = false; ForgetSkillPathOffer(); _partyPlacesTold.Forget(); } // a login or a warp begins anew: the client may ask again
        foreach (var quest in Quests.Values.OfType<Pallasite.Game.Quest.Quest>())
        {
            if (questId is null) quest.ForgetSteps(); // login and a warp: the panel is sent again
            if (questId is null) quest.ForgetArrows(); // the whole list is sent at login and after a warp
            if (questId is null || quest.State.QuestId == questId) quest.SendLetter();
        }
    }

    internal void SaveQuestState(QuestStateData state)
    {
        if (!_deadLettered) _writeBehind?.SaveQuestState(Player.Id, state, _session);
    }

    public IItemManager ItemManager => _itemManager;

    /// <summary>He starts something (a trade, a shop): a question he left unanswered ends, as an empty answer ends it. Only at a real start</summary>
    internal void EndQuestions()
    {
        Storage.EndQuestion(this);
        if (CurrentQuest is Quest.Quest { WaitsAtQuestion: true } q) q.Cancel();
    }

    /// <summary>The experience of a kill after the server rate (BAL-01) of this character's level</summary>
    internal int ScaleExperience(int exp)
    {
        var scaled = (int)Math.Min(int.MaxValue, _specialGains.Experience((long)_rates.ScaleExp(exp, GetPoint(EPoint.LEVEL)) * (100 + GetPoint(EPoint.MALL_EXP_BONUS) + (War?.ExpBonusOf(Empire) ?? 0)) / 100)); // each bonus on the result of the last
        var chance = GetBonus(EApplyType.EXP_DOUBLE_BONUS);
        if (Marriage is not null && Lovers.Experience > 0) scaled = (int)Math.Min(int.MaxValue, (long)scaled * (100 + Lovers.Experience) / 100);
        // the chance of the items: a lucky kill gives the factor (2) times as much, and the cut of the level comes after it (ScaleAndCapExperience)
        // no chance, no roll
        return chance > 0 ? PlayerUtils.BonusRules.Experience(scaled, chance, RollInclusive(1, 100), _expDoubleFactor) : scaled;
    }

    /// <summary>
    /// The share of a kill after the server rate of this level and what the features add (ADR-008), then cut to a tenth
    /// of what the level needs (BAL-04): the cut is last, so no feature goes over it
    /// </summary>
    internal int ScaleAndCapExperience(int exp, IEntity monster) =>
        PartyExperience.Cap((int)Math.Min(int.MaxValue, FeatureEvents.Experience.Apply(ScaleExperience(CopyPercent(exp, monster)), new(this, monster))),
            _experienceManager.GetNeededExperience((byte)GetPoint(EPoint.LEVEL)));

    /// <summary>A copy of a dungeon gives a percent of the experience (the cap of the level comes after it)</summary>
    private static int CopyPercent(int exp, IEntity monster) =>
        monster is MonsterEntity mob && monster.Map is Map { Rules: { } rules } && rules.ExperiencePercentOf(mob) is var percent && percent != 100 ? (int)Math.Min(int.MaxValue, (long)exp * percent / 100) : exp;

    internal ILogger PlayerLogger => _logger;

    internal PlayerSession? Session => _session;

    /// <summary>
    /// Can be in a trade now, and keep being: alive, in the world, not leaving (quit, warp, close), this session the
    /// live one for the database and the queue taking writes. Checked when a trade is accepted and again when it is done.
    /// </summary>
    internal bool CanKeepTrade => Map is not null && CanReceiveReward && !YangBusy;

    /// <summary>Alive, not leaving, this session the live one and the queue taking writes: what a quest reward needs</summary>
    internal bool CanReceiveReward => !Dead && SessionGoesOn;

    /// <summary>Dead or alive: not leaving, this session the live one and the queue taking writes</summary>
    private bool SessionGoesOn =>
        !LeftTheGame && WarpTo is null && !_handedOver && !_exiting && !_deadLettered &&
        !ConnectionClosed && (_writeBehind is null || _writeBehind.Accepting && _writeBehind.IsCurrent(_session));

    /// <summary>A quest reward waits for the database: no other is given meanwhile</summary>
    internal bool RewardPending { get; set; }

    /// <summary>The experience total after adding <paramref name="value"/>: never below 0 and never wrapping above the unsigned maximum</summary>
    internal static uint AddedExperience(uint total, int value) => (uint)Math.Clamp((long)total + value, 0, uint.MaxValue);

    /// <summary>Queues the row of an item (no I/O): inside <see cref="BeginWriteUnit"/> it goes with the unit</summary>
    internal void QueueItem(ItemInstance item)
    {
        if (!_deadLettered && KeyRunOf(item) is null) _writeBehind?.SaveItem(item, _session);
    }

    /// <summary>The player refuses to be asked for a trade (<c>/refuse_trade</c>); for the session, until the options window (F2-25) keeps it</summary>
    internal bool RefusesTrades { get; set; }

    /// <summary>The player blocks requests to join a party (the box of the options window, sent as <c>/setblockmode</c> and saved with the character): no party of the finder takes him</summary>
    internal bool RefusesParty => Blocks(Friends.BlockMode.PartyRequest);

    /// <summary>The player has this box of the options window on (<see cref="Friends.BlockMode"/>)</summary>
    internal bool Blocks(Friends.BlockMode what) => ((Friends.BlockMode)Player.BlockMode & what) != 0;

    /// <summary>Staff may use the moderation commands (the operator group may all)</summary>
    internal bool IsStaff => Groups.Count > 0 && _scope.ServiceProvider.GetService<ICommandManager>() is { } commands && commands.CanUseCommand(this, StaffPermission);

    /// <summary>The permission that makes somebody staff for the boxes of the options window: the one of the moderation commands (a group for supporters has not got it)</summary>
    internal const string StaffPermission = "ban";

    /// <summary>This player refuses <paramref name="what"/> from <paramref name="asker"/>: the box is on, and the one who asks is not staff</summary>
    internal bool RefusesFrom(PlayerEntity asker, Friends.BlockMode what) => Blocks(what) && !asker.IsStaff;

    /// <summary>The flag of a guild war fight is on</summary>
    internal bool InWarFight => _activeAffects.Exists(a => a.Type == WarFlagAffect);

    /// <summary>The shortcut of the quick bar that points at this cell of the bag goes: the item left it (a trade, one place for every flow that takes an item away)</summary>
    internal void ClearShortcutsOf(ushort cell) => (QuickSlotBar as QuickSlotBar)?.ClearItemAt(cell);

    /// <summary>
    /// This pile is about to leave the bag, used up or stacked away. For a potion or a timed booster its shortcut goes on to the
    /// first other pile of the same item; for anything else it goes away with it (<see cref="QuickSlotBar.Reconcile"/>).
    /// </summary>
    internal void ShortcutsGoOn(ItemInstance gone)
    {
        if (QuickSlotBar is not QuickSlotBar bar || gone.Window != WindowType.INVENTORY || _itemManager.GetItem(gone.ItemId) is not { } proto ||
            !proto.IsType(EItemType.USE) || proto.Subtype is not (Potions.USE_POTION or Potions.USE_POTION_NODELAY or
                PacketHandlers.Game.ItemUseHandler.USE_ABILITY_UP or PacketHandlers.Game.ItemUseHandler.USE_AFFECT)) return;

        ItemInstance? next = null;
        foreach (var item in ((Inventory)Inventory).ItemList)
        {
            if (!ReferenceEquals(item, gone) && item.ItemId == gone.ItemId && item.Position < Inventory.Size &&
                (next is null || item.Position < next.Position)) next = item;
        }

        if (next is not null) bar.GoOn(gone, next);
    }

    /// <summary>The old list of a trade, kept for the dungeon entry until it asks <see cref="WhyNot"/> and for the parity test: <see cref="CanKeepTrade"/> and no shop, dialog or window of an NPC open</summary>
    internal bool CanStartTrade => CanKeepTrade && NoWindowOpen;

    private bool NoWindowOpen => Shop is null && CurrentQuest is null && !SashWindow.IsOpen && OwnShop is null && Visiting is null && !Storage.IsActive;

    /// <summary>Trades done in memory whose write the database has not decided yet: nothing the trade gave is spent meanwhile</summary>
    internal int PendingTrades { get; set; }

    private long? _lastTradeOpen;

    /// <summary>At most one trade opened a second by the same player (the click that opens it sends two packets)</summary>
    internal bool TryOpenTrade()
    {
        var now = _time.GetTimestamp();
        if (_lastTradeOpen is { } last && _time.GetElapsedTime(last, now) < TimeSpan.FromSeconds(1)) return false;
        _lastTradeOpen = now;
        return true;
    }

    /// <summary>The trade ends because this player died or leaves (no-op when there is none)</summary>
    internal void CancelTrade(TradeEnd why) => Trade?.Abort(this, why);

    /// <summary>
    /// Memory may have what the database does not (a trade it did not take): this session writes nothing more and
    /// the connection closes, so the next login reads the database. As the queue does for a dead letter.
    /// </summary>
    internal void AbortSession(string why)
    {
        _deadLettered = true;
        _logger.LogError("Closing the session of {PlayerId}: {Why}", Player.Id, why);
        Connection.Close();
    }

    /// <summary>
    /// Queues the trade of two players as one write unit (items with the session of their new owner, the row of both
    /// characters). No I/O; the task is the database's answer.
    /// </summary>
    internal static Task QueueTradeAsync(PlayerEntity first, PlayerEntity second,
        IReadOnlyList<(ItemInstance Item, PlayerSession? Session)> items, Pallasite.Game.Persistence.Entities.MarketSale? sale = null)
    {
        first.SyncRow();
        second.SyncRow();
        return first._writeBehind?.QueueTradeAsync(items, first.Player, first._session, second.Player,
            second._session, sale) ?? Task.CompletedTask;
    }

    /// <summary>Changes until the scope is disposed reach the database together (see <see cref="Shop"/>)</summary>
    internal WriteBehindQueue? WriteBehind => _writeBehind;

    /// <summary>The flags of the server (QM-09), null in a test without them</summary>
    internal ServerFlags? ServerFlags => _serverFlags ??= _scope.ServiceProvider.GetService<ServerFlags>(); // looked up once
    private ServerFlags? _serverFlags;

    /// <summary>The kingdom war's service, for its winners' bonus; null in a test without it</summary>
    private KingdomWar.KingdomWarService? War => _war ??= _scope.ServiceProvider.GetService<KingdomWar.KingdomWarService>();
    private KingdomWar.KingdomWarService? _war;

    /// <summary>Percent of drop his kingdom has for winning a war</summary>
    internal int WarDropBonus => War?.DropBonusOf(Empire) ?? 0;

    /// <summary>The cache every core of the game shares (the lock of an account's storage lives there)</summary>
    internal IRedisStore? SharedCache => _cacheManager.Shared;

    internal IStorageRepository? StorageRepository => _scope.ServiceProvider.GetService<IStorageRepository>();

    /// <summary>Left the game or lost the connection: what it held (the storage of its account) is free</summary>
    internal bool IsGone => LeftTheGame || _isDisposed || ConnectionClosed;

    /// <summary>Queues the delete of the item's row in the bag (no I/O): inside <see cref="BeginWriteUnit"/> it goes with the unit</summary>
    internal void QueueItemDelete(ItemInstance item)
    {
        if (!_deadLettered && !item.IsKey && KeyRunOf(item) is null) _writeBehind?.DeleteItem(item.Id, Player.Id, _session);
    }

    internal WriteBehindQueue.UnitScope BeginWriteUnit() => _writeBehind?.BeginUnit() ?? default;

    /// <summary>
    /// A write unit that is dropped, none of its rows written, when it is left without <c>CommitAsync</c> or <c>Release</c>: for the
    /// flows that put their memory back on an exception (<see cref="BeginWriteUnit"/> queues at Dispose either way)
    /// </summary>
    internal WriteBehindQueue.UnitScope BeginCommitUnit() => _writeBehind?.BeginCommitUnit() ?? default;

    protected override void OnNewNearbyEntity(IEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        entity.ShowEntity(Connection);
    }

    protected override void OnRemoveNearbyEntity(IEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        entity.HideEntity(Connection);
    }

    /// <summary>In an arena match nothing changes hands (a drop, gold, a pick up): fighters bring their own equipment and take nothing out</summary>
    private bool RefuseInMatch()
    {
        if (!InMatch) return false;
        this.SendText(Texts.Match.NoTransfer);
        return true;
    }

    public async Task DropItemAsync(ItemInstance item, byte count)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (RefuseInMatch() || RefuseHidden()) return;
        if (KeyRunOf(item) is { } run)
        {
            if (count <= item.Count && TryTakeDrop()) run.DropKey(this, item);
            return;
        }

        using var move = MoveScope.Begin(MoveReason.Dropped);
        if (count > item.Count)
        {
            return;
        }

        if (count == 0)
        {
            count = item.Count; // like the original: 0 drops the whole stack, never a 0-count item
        }

        if (!CanUnequip(item))
        {
            SayWhy(WhyNotTakeOff(item)); // the weapon stays on under a weapon costume (F2-05)
            return;
        }

        // the flags of an item count when it is dropped: what is marked not to be dropped, or not to be given away, stays in the bag. The one way
        // an item of the player reaches the ground is here (the loot of a monster is not his); a trade, a shop or a reward never lays one down
        if (item.Bound || _itemManager.GetItem(item.ItemId) is { } proto && (proto.AntiFlags & WayOut.Ground) != 0)
        {
            this.SendText(Texts.Items.CannotDrop);
            return;
        }

        if (!TryTakeDrop())
        {
            return;
        }

        Bag.Mark(item);
        try
        {
            await DropMarkedAsync(item, count);
        }
        finally
        {
            Bag.Unmark(item);
        }
    }

    private async Task DropMarkedAsync(ItemInstance item, byte count)
    {
        if (item.Count == count)
        {
            // Like DestroyItemAsync: the database first (if it throws, nothing changed); once the row is gone the
            // item is on the ground, even if the cache cleanup throws.
            var removed = false;
            try
            {
                // Delete only this instance (by Guid; the vnum would hit every stack of the same item).
                await _itemRepository.DeleteItemAsync(item);
                RemoveItem(item);
                this.SendRemoveItem(item.Window, (ushort)item.Position);
                removed = true;
                await item.DestroyAsync(_cacheManager);
            }
            finally
            {
                if (removed)
                {
                    // Its row is gone and the ground item keeps its id: pickup inserts the row again (the queue inserts
                    // what it does not find), and the movement log follows one item from the drop to whoever takes it.
                    (Map as Map)?.AddGroundItem(item, PositionX, PositionY);
                }
            }

        }
        else
        {
            item.Count -= count;
            try
            {
                await _itemRepository.SaveItemToDatabaseAsync(item);
            }
            catch
            {
                item.Count += count; // nothing was written: the stack stays as it was
                throw;
            }

            this.SendItem(item);

            try
            {
                var proto = _itemManager.GetItem(item.ItemId);
                if (proto is null)
                {
                    _logger.LogCritical("Failed to find proto {ProtoId} for instanced item {ItemId}",
                        item.ItemId, item.Id);
                    return;
                }

                // The split part is the same item: it keeps the sockets and bonuses of the stack
                var part = _itemManager.CreateItem(proto, count);
                part.SplitFrom = item.Id;
                part.Sockets = [.. item.Sockets];
                part.Attributes = [.. item.Attributes];
                (Map as Map)?.AddGroundItem(part, PositionX, PositionY);
            }
            finally
            {
                // the row is stored; its cache entry is removed (the write-behind queue writes it after the
                // commit), and a cache failure never undoes the drop
                await ForgetCachedItemAsync(item);
            }
        }
    }

    /// <summary>
    /// Takes <paramref name="count"/> (less than the stack) from a stack: the database first, so a refused write
    /// throws with the stack as it was. Called inside a write unit (the sale), where the save does not wait for the
    /// commit: the cache entry is removed, not written, so a refused unit (dead letter) cannot leave the smaller
    /// stack in the cache for the next login while the database has the whole one.
    /// </summary>
    internal async Task TakeFromStackAsync(ItemInstance item, byte count)
    {
        ArgumentNullException.ThrowIfNull(item);
        Bag.Mark(item);
        try
        {
            await TakeFromMarkedStackAsync(item, count);
        }
        finally
        {
            Bag.Unmark(item);
        }
    }

    private async Task TakeFromMarkedStackAsync(ItemInstance item, byte count)
    {
        item.Count -= count;
        try
        {
            await _itemRepository.SaveItemToDatabaseAsync(item);
        }
        catch
        {
            item.Count += count; // nothing was written: the stack stays as it was
            throw;
        }

        this.SendItem(item);
        await ForgetCachedItemAsync(item);
    }

    /// <summary>
    /// Inside a write unit the save does not wait for the commit, and a refused or discarded unit (dead letter)
    /// never touches the cache: so code in a unit removes the item's cache entry instead of writing it. A miss reads
    /// the database; the queue caches the row after the commit.
    /// </summary>
    internal async Task ForgetCachedItemAsync(ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(item);
        await _cacheManager.Server.DelAsync("item:" + item.Id);
    }

    public async Task PickupAsync(IGroundItem groundItem)
    {
        ArgumentNullException.ThrowIfNull(groundItem);
        if (Map is null) return;
        if (RefuseInMatch()) return;

        if (this.DistanceTo(groundItem) > PICKUP_MAX_DISTANCE)
        {
            return;
        }

        if (groundItem is GroundItem { KeyOf: { } keys } key)
        {
            keys.PickKey(this, key);
            return;
        }

        // While the ownership lasts, only the owner picks the item up; a member of the owner's party who picks it up hands it to the owner
        // (who must be able to receive a reward, on this map, within PartyExperience.Range of the item, and have room). A stranger, in a party or not, is refused.
        PlayerEntity? receiver = null;
        if (!string.IsNullOrEmpty(groundItem.OwnerName) && !string.Equals(groundItem.OwnerName, Name))
        {
            receiver = groundItem.Item.ItemId == 1 ? null : OwnerInMyParty(groundItem);
            if (receiver is null)
            {
                this.SendText(Texts.Items.NotYours);
                return;
            }
        }

        // Yang that would take the character to the limit stays on the ground, whole: nothing is split or lost, and the
        // pile is picked up when there is room (YangLimit)
        List<(PlayerEntity Player, uint Yang)> shares = [];
        if (groundItem.Item.ItemId == 1)
        {
            shares = SharesOfYang(groundItem.Amount);
            if (YangLimit.RefusesAdding((long)GetPoint(EPoint.GOLD) + YangComing, shares[0].Yang))
            {
                this.SendText(Texts.Items.PickupTooMuchYang);
                return;
            }

            if (YangBusy)
            {
                // another yang unit of his is not known yet: when it is, everything is asked again, the pile and who is near too
                await YangSettledAsync();
                if (_yangUnknown) throw new DeadLetterException("The outcome of a yang unit of this player is not known: nothing of it is written again");
                await PickupAsync(groundItem);
                return;
            }
        }

        // The map only removes the item on the next tick: claim it now so a repeated (or parallel) pickup
        // can't credit it twice.
        if (!groundItem.TryClaim())
        {
            return;
        }

        var item = groundItem.Item;
        if (item.ItemId == 1)
        {
            // each higher purse is committed before the yang leaves the ground; what is refused goes back to it (ADR-003 5b)
            await PickUpYangAsync(groundItem, shares);
            return;
        }

        // A dead letter (ADR-003) or a stopped queue (also while the commit was awaited) means the row was not
        // written, so the item is still only on the ground: release it. Any other exception (a cache step after the
        // commit) keeps the claim: the row may be stored already.
        using var itemMove = MoveScope.Begin(MoveReason.PickedUp, item.SplitFrom);
        StoreResult result;
        try
        {
            // like the original: the stacks of its kind first, then a slot; what fits is taken and the rest stays on the ground
            result = await (receiver ?? this).StoreAsync(item, allOrNothing: false);
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
        {
            groundItem.ReleaseClaim();
            throw;
        }

        if (result.Stored == 0)
        {
            groundItem.ReleaseClaim();
            this.SendText(Texts.Items.InventoryFull);
            return;
        }

        var itemName = _itemManager.GetItem(item.ItemId)?.TranslatedName ?? Texts.Items.UnknownItem.Format(this.Language);
        var told = receiver ?? this; // who gets the item is told
        if (item.Count > 0 && !result.Placed)
        {
            groundItem.ReleaseClaim(); // some of it joined a stack: the rest waits on the ground
            told.SendText(Texts.Items.PickedUpPartly, result.Stored, itemName);
            return;
        }

        told.SendText(Texts.Items.PickedUp, result.Stored, itemName);
        Map.DespawnEntity(groundItem);
    }

    /// <summary>The owner of <paramref name="groundItem"/> when he is in this player's party, online, alive, on this map and near the item; else null</summary>
    private PlayerEntity? OwnerInMyParty(IGroundItem groundItem)
    {
        if (Party is not { } party || _world.GetPlayer(groundItem.OwnerName!) is not PlayerEntity owner) return null;
        if (!owner.CanReceiveReward || owner.Map != Map || owner.Party?.Id != party.Id) return null;
        return MathUtils.DistanceApprox(owner.PositionX - groundItem.PositionX, owner.PositionY - groundItem.PositionY) < PartyExperience.Range
            ? owner : null;
    }

    /// <summary>At most <see cref="MAX_DROPS_PER_SECOND"/> drops (items and gold) per second</summary>
    private bool TryTakeDrop()
    {
        var now = _time.GetTimestamp();
        if (_time.GetElapsedTime(_dropWindowStart, now) >= TimeSpan.FromSeconds(1))
        {
            _dropWindowStart = now;
            _dropsInWindow = 0;
        }

        if (_dropsInWindow >= MAX_DROPS_PER_SECOND)
        {
            this.SendText(Texts.Items.DroppingTooFast);
            return false;
        }

        _dropsInWindow++;
        return true;
    }

    public async Task DropGoldAsync(uint amount)
    {
        if (RefuseInMatch() || RefuseHidden()) return;
        if (YangBusy)
        {
            this.SendText(Texts.Market.Busy);
            return;
        }

        var proto = _itemManager.GetItem(1);

        if (proto is null)
        {
            _logger.LogCritical("Cannot find proto for gold. This must never happen");
            return;
        }

        if (amount > GetPoint(EPoint.GOLD))
        {
            return; // We can't drop more gold than we have ^^
        }

        if (PendingTrades > 0)
        {
            this.SendText(Texts.Trade.StillSaving);
            return;
        }

        if (!TryTakeDrop())
        {
            return;
        }

        // Like the item drop (ADR-003 5b): the lower gold is committed before the gold is on the ground; if it is
        // refused (dead letter), nothing is dropped
        using var move = MoveScope.Begin(MoveReason.YangDropped);
        SetPoint(EPoint.GOLD, GetPoint(EPoint.GOLD) - amount);
        try
        {
            await SavePlayerCommittedAsync();
        }
        catch
        {
            SetPoint(EPoint.GOLD, GetPoint(EPoint.GOLD) + amount);
            throw;
        }

        this.SendPoints();

        var item = _itemManager.CreateItem(proto); // count will be overwritten as it's gold
        (Map as Map)?.AddGroundItem(item, PositionX, PositionY, amount, lifetime: GroundItem.GoldDropLifetime);
    }

    /// <summary>
    /// Stops the affect timers and leaves the open shop; every despawn (logout, quit, kick, phase select, warp, lost connection) ends
    /// here through the map. To persist the player use <see cref="OnDespawnAsync"/>
    /// </summary>
    public override void OnDespawn()
    {
        CurrentQuest?.Cancel(); // nobody is left to answer the dialog
        if (Campfire is not null) (_fishing ??= Services.GetRequiredService<Fishing.FishingService>()).EndCampfire(this);
        ClearAffects();
        TakeCompassArrowAway(); // no event of his is left behind
        Shop?.Close(this); // logout, lost connection and map change (warp) all end here
        Storage.Close(this, notify: false);
        OwnShop?.Close(Shops.ShopEndReason.Left); // the items never left the bag: nothing to give back
        Visiting?.Leave(this);
        CancelTrade(TradeEnd.Left);
        _pvp.Leave(this);
        if (LeavesThisWorld) _pvp.Forget(this); // the session ends here; at a warp the player goes on, and keeps the block
        // one who logs out on a war's copy logs in where he was before: the place ends here, and the save writes the exit
        if (WarpTo is null && CopyPlace is { Map.ForGuildWar: true }) (_world as World)?.RemovePlace(Player.Id);
    }

    public async Task OnDespawnAsync()
    {
        // leaving the world dead counts as restarting on the spot, by a warp too (he arrives alive); before the save, so that it writes the
        // experience and the effect used up. Only the way out of the game keeps the wait and the place
        if (Dead)
        {
            SettleDeathLoss(tell: false);
            if (WarpTo is null) SaveLoggedOutDead();
        }

        if (StaffWatching && WarpTo is null) RecordWatching("watching ended: left the game");
        if (WarWatching) Services.GetService<GuildWars.GuildWarManager>()?.WatcherLeft(this);
        if (CarriesWarFlag) Services.GetService<GuildWars.GuildWarManager>()?.DropFlag(this); // a logout or a warp: it stays where he was
        CancelTrade(TradeEnd.Left); // the save below is no reason to leave it open
        OwnShop?.Close(Shops.ShopEndReason.Left);
        await PersistAsync();
    }

    /// <summary>
    /// Item drop rate in percent (the original's item drop rate, base 100). Premium doubles the drop chance in
    /// <see cref="Pallasite.Game.Services.DropProvider.CalculateDropPercentages"/>, not here: the original's
    /// premium rate is also 100 by default.
    /// </summary>
    public int GetMobItemRate() => 100; // todo: configurable server rate (BAL-01)

    public int GetPremiumRemainSeconds(EPremiumType type)
    {
        _logger.LogTrace("GetPremiumRemainSeconds not implemented yet");
        return 0; // todo: implement premium system
    }

    /// <summary>The move packets of a cast dropped because the motion is not one this player can announce</summary>
    internal int MotionsRefused { get; set; }

    public bool IsUsableSkillMotion(ESkill motion) => CheckSkillMotion((int)motion, 0, out _) == MotionVerdict.Ok;

    /// <summary>
    /// The move packet of a cast (the motion number is the skill's own plus 25 for each grade; 101 to 106 are the guild's, 121 to 123 the
    /// horse's): a class motion is refused in the saddle, a horse motion on foot, and a class motion must belong to a skill the player has, at a
    /// grade he has reached (<see cref="PlayerSkills.CheckMotion"/>). <paramref name="argument"/> comes back with the loops cut to what the skill gives.
    /// </summary>
    internal MotionVerdict CheckSkillMotion(int motion, byte argument, out byte checkedArgument)
    {
        checkedArgument = argument;
        if (motion is < 1 or > 127) return MotionVerdict.Close;
        var horse = motion is >= 121 and <= 123;
        if (MountVnum != 0 ? motion < SkillMotions.FirstSharedMotion : horse) return MotionVerdict.Refuse; // no foot skill in the saddle, no riding motion on foot
        return Skills is PlayerSkills skills ? skills.CheckMotion(motion, ref checkedArgument) : MotionVerdict.Ok;
    }

    public bool HasUniqueGroupItemEquipped(uint itemProtoId)
    {
        _logger.LogTrace("HasUniqueGroupItemEquipped not implemented yet");
        return false; // todo: implement unique group item system
    }

    public bool HasUniqueItemEquipped(uint itemProtoId)
    {
        {
            var item = Inventory.EquipmentWindow.GetItem(EquipmentSlot.UNIQUE1);
            if (item is not null && item.ItemId == itemProtoId)
            {
                return true;
            }
        }
        {
            var item = Inventory.EquipmentWindow.GetItem(EquipmentSlot.UNIQUE2);
            if (item is not null && item.ItemId == itemProtoId)
            {
                return true;
            }
        }

        return false;
    }

    // The server clock up to which the session's play time is counted; null until the entry is accepted. It is
    // entity state, set and read on the tick only (the entry, and the one way out), so it needs no lock.
    internal TimeSpan? PlayTimeCountedTo { get; set; }

    public Task CalculatePlayedTimeAsync()
    {
        // an entry that was never accepted has no session to count
        if (PlayTimeCountedTo is not { } countedTo) return Task.CompletedTask;

        var now = Connection.Server.Clock.Elapsed;
        if (now <= countedTo) return Task.CompletedTask;

        AddPoint(EPoint.PLAY_TIME, (int)(now - countedTo).TotalMilliseconds);
        // counted up to now: a second call adds only what came after
        PlayTimeCountedTo = now;
        return Task.CompletedTask;
    }

    public ItemInstance? GetItem(WindowType window, ushort position)
    {
        (window, position) = ToInternalItemPosition(window, position);

        switch (window)
        {
            case WindowType.INVENTORY:
                if (position >= Inventory.Size)
                    return Inventory.EquipmentWindow.GetItem(position);
                return Inventory.GetItem(position);
            case WindowType.EQUIPMENT:
                return Inventory.EquipmentWindow.GetItem((EquipmentSlot)position);
        }

        return null;
    }

    public bool IsSpaceAvailable(ItemInstance item, WindowType window, ushort position)
    {
        ArgumentNullException.ThrowIfNull(item);
        (window, position) = ToInternalItemPosition(window, position);

        switch (window)
        {
            case WindowType.INVENTORY:
                if (Bag.IsBeltCell(position)) return !Bag.Sealed && BeltTakes(item, position) && Inventory.EquipmentWindow.GetItem(position) is null;

                if (position >= Inventory.Size)
                {
                    // Equipment
                    // Make sure item fits in equipment window
                    if (IsEquippable(item) && !IsPolymorphed && Inventory.EquipmentWindow.IsSuitable(_itemManager, item, position) &&
                        WhyNotWearSpecial(item) is null)
                    {
                        return Inventory.EquipmentWindow.GetItem(position) is null;
                    }
                }

                // Inventory
                return Inventory.IsSpaceAvailable(item, position);
        }

        return false;
    }

    public bool IsEquippable(ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var proto = _itemManager.GetItem(item.ItemId);
        if (proto is null)
        {
            // Proto for item not found
            return false;
        }

        if (proto.WearFlags == 0 && !proto.IsType(EItemType.COSTUME))
        {
            // No wear flags -> not wearable
            return false;
        }

        // the mark of the special place with no special type (the old items of the data, potions) is not worn
        if ((EWearFlags)proto.WearFlags == EWearFlags.UNIQUE && !proto.IsType(EItemType.UNIQUE))
        {
            return false;
        }

        if (WhyNotWear(proto) is not null) return false;

        // the weapon costume: only over a worn weapon of its type (VALUE3 = the weapon's subtype)
        if (proto.IsType(EItemType.COSTUME) && proto.IsSubtype(EItemSubtype.COSTUME_WEAPON))
        {
            return Inventory.EquipmentWindow.Weapon is { } weapon && _itemManager.GetItem(weapon.ItemId) is { } weaponProto &&
                   weaponProto.IsType(EItemType.WEAPON) && weaponProto.Subtype == proto.Values.ElementAtOrDefault(3);
        }

        return true;
    }

    /// <summary>
    /// The worn weapon can't come off while a weapon costume is worn; everything else can
    /// </summary>
    internal bool CanUnequip(ItemInstance item) =>
        !(IsPolymorphed && item.Window == WindowType.INVENTORY && IsWornPosition(item.Position)) && // the equipment stays on in a form
        !(IsWornBelt(item) && !BeltKeepsAll(null)) &&
        (Inventory.EquipmentWindow.CostumeWeapon is null || item != Inventory.EquipmentWindow.Weapon ||
         !LooksLikeTheWeapon(_itemManager.GetItem(item.ItemId))) && !IsHeld(item);

    // a weapon other than arrows, a rod or a pick: what the weapon costume shows over
    private static bool LooksLikeTheWeapon(ItemData? proto) =>
        proto is not null && (proto.IsType(EItemType.WEAPON) && proto.Subtype != (byte)EWeaponType.ARROW ||
                              proto.IsType(EItemType.ROD) || proto.IsType(EItemType.PICK));

    public async Task<bool> DestroyItemAsync(ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (IsKey(item) || AutoElixirs.IsOn(item)) return false; // a key of a dungeon, or an elixir that is on, is not destroyed by hand
        using var move = MoveScope.BeginIfNone(MoveReason.Destroyed);
        Bag.Mark(item);
        try
        {
            return await DestroyMarkedAsync(item);
        }
        finally
        {
            Bag.Unmark(item);
        }
    }

    private async Task<bool> DestroyMarkedAsync(ItemInstance item)
    {
        // The database first (login loads the inventory from it): if it throws, nothing changed. Once the row is
        // gone the item leaves the inventory too, even if the cache cleanup below throws.
        await _itemRepository.DeleteItemAsync(item);
        RemoveItem(item);
        this.SendRemoveItem(item.Window, (ushort)item.Position);
        await item.DestroyAsync(_cacheManager);
        return true;
    }

    public async Task<bool> TakeItemAsync(ItemInstance item, byte count)
    {
        ArgumentNullException.ThrowIfNull(item);
        using var move = MoveScope.BeginIfNone(MoveReason.Quest);
        // Only the inventory: an equipped item is worn, not handed over. An expired one only leaves through the expiry
        // (F2-05): the quest checked it when it was given, but its end may come while the dialog waits. One in the
        // sash window (F2-04) stays there too.
        if (Dead || count == 0 || count > item.Count || item.Window != WindowType.INVENTORY ||
            item.Position >= Inventory.Size || !ReferenceEquals(Inventory.GetItem((ushort)item.Position), item) ||
            IsHeld(item))
        {
            return false;
        }

        Bag.Mark(item);
        try
        {
            return await TakeMarkedItemAsync(item, count);
        }
        finally
        {
            Bag.Unmark(item);
        }
    }

    private async Task<bool> TakeMarkedItemAsync(ItemInstance item, byte count)
    {
        if (count == item.Count)
        {
            // Like ItemDestroyHandler: out of the inventory now, then the database and the cache. Refused (dead
            // letter): the row is still there, so the item goes back to its slot, in memory too
            var position = item.Position;
            RemoveItem(item);
            this.SendRemoveItem(item.Window, (ushort)position);
            try
            {
                await item.DestroyAsync(_cacheManager, _itemRepository);
            }
            catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
            {
                UndoMoves((item, position, position));
                throw;
            }
        }
        else
        {
            item.Count -= count;
            this.SendItem(item);
            // The save is only queued (and dropped for a dead-lettered player): the cache entry is removed, not
            // written, so the next login never loads a stack the database does not have
            await _itemRepository.SaveItemAsync(item);
            await ForgetCachedItemAsync(item);
        }

        return true;
    }

    public void RemoveItem(ItemInstance item)
    {
        ArgumentNullException.ThrowIfNull(item);
        switch (item.Window)
        {
            case WindowType.INVENTORY:
                if (item.Position >= Inventory.Size)
                {
                    // Equipment
                    var worn = IsWornPosition(item.Position);
                    Inventory.RemoveEquipment(item);
                    if (!worn) break;
                    this.SendCharacterUpdate();
                    this.SendPoints();
                }
                else
                {
                    // Inventory
                    Inventory.RemoveItem(item);
                }

                break;
        }
    }

    /// <summary>
    /// Puts the item (already taken out of its slot in memory) at the given slot and writes it. If the database
    /// refuses (dead letter) or the queue stops before the commit (shutdown), the item goes back to the slot it came
    /// from (<see cref="UndoMoves"/>) and the exception is rethrown.
    /// </summary>
    public async Task SetItemAsync(ItemInstance item, WindowType window, ushort position)
    {
        ArgumentNullException.ThrowIfNull(item);
        Bag.Mark(item);
        try
        {
            await SetMarkedItemAsync(item, window, position);
        }
        finally
        {
            Bag.Unmark(item);
        }
    }

    private async Task SetMarkedItemAsync(ItemInstance item, WindowType window, ushort position)
    {
        (window, position) = ToInternalItemPosition(window, position);
        var from = item.Position; // the item still has the slot it is leaving
        try
        {
            await SetItemAtAsync(item, window, position);
            if (IsWornPosition(position) && from < Inventory.Size) ShowPutOn(item); // only the handlers put items on: never at login
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
        {
            UndoMoves((item, from, position));
            throw;
        }
    }

    /// <summary>
    /// The database refused these moves (dead letter): each item leaves the slot it was moved to (if it got there)
    /// and goes back to the one the database still has, in memory too. The points are recalculated and the client
    /// is sent the real slots. Positions are internal ones of the inventory window (equipment after it).
    /// </summary>
    internal void UndoMoves(params ReadOnlySpan<(ItemInstance Item, uint From, uint To)> moves)
    {
        var inventory = (Inventory)Inventory;
        foreach (var (item, _, to) in moves)
        {
            if (to >= Inventory.Size ? Inventory.EquipmentWindow.GetItem((ushort)to) != item : Inventory.GetItem((ushort)to) != item)
            {
                continue; // never got there (or something else is there)
            }

            item.Position = to; // removal goes by the item's position
            if (to >= Inventory.Size) Inventory.RemoveEquipment(item);
            else Inventory.RemoveItem(item);
        }

        foreach (var (item, from, _) in moves)
        {
            item.PlayerId = Player.Id;
            item.Window = WindowType.INVENTORY;
            item.Position = from;
            bool back;
            if (from >= Inventory.Size)
            {
                back = Inventory.EquipmentWindow.GetItem((ushort)from) is null;
                if (back) Inventory.SetEquipment(item, (ushort)from); // memory only, like its removal
            }
            else
            {
                back = inventory.PutBack(item);
            }

            if (!back)
            {
                _logger.LogError("Could not put item {Id} back in slot {Position} after a refused move", item.Id, from);
            }
        }

        foreach (var (_, from, to) in moves)
        {
            if (to != from)
            {
                var (window, position) = ToClientItemPosition(WindowType.INVENTORY, to);
                this.SendRemoveItem(window, position);
            }
        }

        foreach (var (item, _, _) in moves)
        {
            this.SendItem(item);
        }

        this.SendCharacterUpdate();
        this.SendPoints();
    }

    private async Task SetItemAtAsync(ItemInstance item, WindowType window, ushort position)
    {
        switch (window)
        {
            case WindowType.INVENTORY:
                // a cell of the belt's bag is past the bag too, but is placed like one of the bag
                if (IsWornPosition(position))
                {
                    // Equipment
                    if (Inventory.EquipmentWindow.GetItem(position) is null)
                    {
                        if (_itemManager.GetWearSlot(item.ItemId) == EquipmentSlot.HAIR)
                        {
                            await PutOnHairStyleAsync(item, position);
                        }
                        else
                        {
                            Inventory.SetEquipment(item, position);
                            await item.SetAsync(_cacheManager, Player.Id, window, position, _itemRepository);
                        }

                        this.SendCharacterUpdate();
                        this.SendPoints();
                        RaiseQuestEvent(new(QuestEventKind.Equip, item.ItemId));
                    }
                }
                else
                {
                    // Inventory
                    if (!await Inventory.PlaceItemAsync(item, position))
                    {
                        _logger.LogWarning("Failed to place item {ItemId} in inventory slot {Position}", item.ItemId,
                            position);
                        // a cell of the belt may refuse the item itself: the caller took it out of its place, so it goes back
                        if (Bag.IsBeltCell(position))
                        {
                            if (item.Position >= Inventory.Size && !Bag.IsBeltCell(item.Position)) Inventory.SetEquipment(item, (ushort)item.Position);
                            else Bag.PutBack(item);
                        }
                    }
                }

                break;
        }
    }

    public override void ShowEntity(IConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (Hidden && !(connection is IGameConnection { Player: { } viewer } && IsSeenBy(viewer))) return; // nothing of him
        // his own screen only: the guild panel is his, and what changes in a guild has a message of its own (NotifyGuild, GuildMembership)
        if (ReferenceEquals(connection, Connection)) SendGuildInfo();
        this.SendCharacter(connection);
        this.SendCharacterAdditional(connection);
        ShowWalkMode(connection);
        OwnShop?.SendSign(connection); // whoever comes into view sees the sign
    }

    public override void HideEntity(IConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (Hidden && !(connection is IGameConnection { Player: { } viewer } && IsSeenBy(viewer))) return; // he was taken from this screen when he hid
        connection.Send(new RemoveCharacter { Vid = Vid }); // out of view is not offline: that is told when he leaves the world (World.NotifyGuild)
    }

    /// <summary>Sum of all active affect bonuses for the given stat (passive + timed).</summary>
    public int GetAffectBonus(EApplyType applyOn) => _affectBonus[(byte)applyOn];

    /// <summary>Remove all passive (IsPassive=true) affects from the list without sending AffectRemove
    /// — caller will immediately re-add them with fresh values.</summary>
    public void ClearPassiveAffects()
    {
        _activeAffects.RemoveAll(a =>
        {
            if (a.IsPassive && a.ExpiryEventId >= 0) _events.CancelEvent(a.ExpiryEventId); // the skills' own have no end and no event
            return a.IsPassive;
        });
        Array.Clear(_affectBonus);
        _maxDirty = true;
        foreach (var affect in _activeAffects) _affectBonus[(byte)affect.ApplyOn] += affect.Value;
    }

    /// <summary>
    /// Whether an affect already on this player is at least as good as the one that would replace it, in value and in time
    /// left (an affect with no end is the longest). A buff of another player never takes the place of one like that.
    /// </summary>
    internal bool HasAtLeast(uint type, EApplyType applyOn, int value, int seconds)
    {
        var existing = _activeAffects.Find(a => a.Type == type && a.ApplyOn == applyOn);
        if (existing is null || existing.Value < value) return false;
        var left = SecondsLeftOf(existing);
        return seconds > 0 ? left >= seconds : existing.Duration <= 0;
    }

    private int SecondsLeftOf(ActiveAffect existing) => existing.Duration <= 0 ? int.MaxValue
        : existing.SpCost > 0 ? existing.SecondsLeft
        : _events.Remaining(existing.ExpiryEventId) is { } time ? (int)Math.Ceiling(time.TotalSeconds) : 0;

    /// <summary>The seconds an affect of this type has left (a very large number when it has no end), or null when he has none</summary>
    internal int? AffectSecondsLeft(uint type, EApplyType applyOn) =>
        _activeAffects.Find(a => a.Type == type && a.ApplyOn == applyOn) is { } existing ? SecondsLeftOf(existing) : null;

    /// <summary>Whether the affect of this kind that is on is better than one of this value and length: more, or as much for as long or longer</summary>
    internal bool Outdoes(uint type, EApplyType applyOn, int value, int seconds) =>
        _activeAffects.Find(a => a.Type == type && a.ApplyOn == applyOn) is { } on && (on.Value > value || (on.Value == value && SecondsLeftOf(on) >= seconds));

    /// <summary>
    /// For a write unit that gives affects: the rows as they will be with them, in the unit. They go on the player only once the write is made, so a
    /// refused one leaves neither
    /// </summary>
    internal void QueueAffectsWith(AffectData[] added) =>
        QueueAffects([.. AffectsToSave().Where(a => !Array.Exists(added, b => b.Type == a.Type && b.ApplyOn == a.ApplyOn)), .. added]);

    /// <summary>Add or replace an affect. Duration &lt;= 0 means infinite (no EventSystem event).
    /// For passive skill bonuses use isPassive=true so they are batch-cleared on re-apply.</summary>
    /// <param name="evenIfZero">add it with a value of 0 too: a marker such as the book affects (USE_AFFECT)</param>
    public void AddAffect(uint type, EApplyType applyOn, int value, uint flag, int duration, int spCost,
        bool isPassive = false, bool evenIfZero = false)
    {
        AssertTheTick();
        if (value == 0 && !evenIfZero) return;
        var seen = Seen;
        var wasHidden = Hidden;

        // Replace existing affect with same type+applyOn
        var existing = _activeAffects.FirstOrDefault(a => a.Type == type && a.ApplyOn == applyOn);
        if (existing is not null)
        {
            if (existing.ExpiryEventId >= 0) _events.CancelEvent(existing.ExpiryEventId);
            _activeAffects.Remove(existing);
            _affectBonus[(byte)existing.ApplyOn] -= existing.Value;
            _maxDirty = true;
            if (!isPassive) Connection.Send(new AffectRemove { Type = type, ApplyOn = ItemEffects.PointOf(applyOn) });
        }

        var affect = new ActiveAffect
        {
            Type = type, ApplyOn = applyOn, Value = value, Flag = flag,
            SpCost = spCost, IsPassive = isPassive, Duration = duration,
        };

        if (spCost > 0)
        {
            // An affect with an SP cost drains it every second and ends when the SP runs out or the time is up
            affect.SecondsLeft = duration > 0 ? duration : int.MaxValue;
            affect.ExpiryEventId = _events.EnqueueEvent(() =>
            {
                if (Mana >= spCost)
                {
                    Mana -= spCost;
                    this.SendPointChange(EPoint.SP, -spCost);
                    if (--affect.SecondsLeft > 0) return OneSecond;
                }

                // a crimson soul that ran out of SP goes whole, also the part that costs nothing by itself
                if (type == (uint)ESkill.CRIMSON_WOLF_SOUL && Mana < spCost) RemoveAffects(type);
                else RemoveAffect(affect);
                return TimeSpan.Zero;
            }, OneSecond, retryAfter: OneSecond); // removed, the affect would stay on and cost nothing
        }
        else if (duration > 0)
        {
            affect.ExpiryEventId = _events.EnqueueEvent(() =>
            {
                RemoveAffect(affect);
                return TimeSpan.Zero;
            }, TimeSpan.FromSeconds(duration));
        }

        _activeAffects.Add(affect);
        _affectBonus[(byte)applyOn] += value;
        _maxDirty = true;
        if (type == ReviveInvisibleAffect) ReviveProtected = true;
        if (type == PlayerUtils.TimedItems.Unseen) UnseenByMonsters = true;
        if (type == PolymorphAffect) FormChanged();
        Hidden = ComputeHidden(); // before the update below: it goes to the ones who may see him

        Connection.Send(new AffectAdd
        {
            Type = type,
            PointApplyOn = ItemEffects.PointOf(applyOn),
            ApplyValue = value,
            Flag = flag,
            Duration = duration <= 0 ? -1 : duration,
            SpCost = spCost
        });

        var pointsSent = AffectChanged(applyOn);
        if (!isPassive) SaveAffects();

        SendIfSeenChanged(seen, pointsSent); // the effect starts for whoever is around (a character update)
        if (Hidden && !wasHidden) WentHidden();
    }

    /// <summary>The flags of the affects on; the passive skills show none</summary>
    public ulong AffectFlags
    {
        get
        {
            var flags = CarriedFlagEffect;
            foreach (var affect in _activeAffects)
            {
                if (!affect.IsPassive) flags |= affect.Flag;
            }

            return flags;
        }
    }

    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);

    /// <summary>
    /// As the original: the points the affect changes again, on add, end (expiry, SP out, death) and
    /// removal. A new speed goes to this player and the ones around (a character update), so they see it run faster and the
    /// movement check measures with it
    /// </summary>
    /// <summary>True when it sent the points: <see cref="SendIfSeenChanged"/> then does not send them again for the same change</summary>
    private bool AffectChanged(EApplyType applyOn)
    {
        switch (applyOn)
        {
            case EApplyType.ENERGY: // the worn bonuses are worked out again, with its share or without it
                RecalculateEquipmentBonus();
                this.SendPoints();
                return true;
            case EApplyType.DEF_GRADE_BONUS or EApplyType.DEF_GRADE or EApplyType.MALL_DEF_BONUS:
                CalculateDefence();
                break;
            case EApplyType.MAGIC_ATT_GRADE or EApplyType.MAGIC_DEF_GRADE:
                this.SendPoints(); // the character window shows the new numbers
                return true;
            case EApplyType.MOV_SPEED or EApplyType.ATTACK_SPEED:
                CalculateMovement();
                CalculateAttackSpeed();
                break;
            case EApplyType.MAX_HP_PCT or EApplyType.MAX_SP_PCT or EApplyType.MAX_HP or EApplyType.MAX_SP:
                ClampHpSp(); // when it ends (or is taken away) life and SP are cut to the lower maximum, as the equipment does
                this.SendPoints();
                return true;
            case EApplyType.CON or EApplyType.INT:
                if (applyOn == EApplyType.CON) CalculateDefence(); // the defence is of the vitality
                ClampHpSp(); // the maximum moved: the life and spirit above a lower one are cut
                this.SendPoints();
                return true;
            case EApplyType.STR or EApplyType.DEX or EApplyType.ATT_GRADE_BONUS or EApplyType.RESIST_MAGIC
                or EApplyType.CRITICAL_PCT or EApplyType.PENETRATE_PCT or EApplyType.MALL_ATTACK_BONUS
                or EApplyType.MALL_EXP_BONUS or EApplyType.MALL_ITEM_BONUS or EApplyType.MALL_GOLD_BONUS:
                this.SendPoints(); // the character window shows the new numbers
                return true;
        }

        return false;
    }

    /// <summary>What the others see of the affects: the speeds and the flags</summary>
    private (byte Movement, byte Attack, ulong Flags, uint From, uint To) Seen =>
        (MovementSpeed, AttackSpeed, AffectFlags, GetPoint(EPoint.MIN_ATTACK_DAMAGE), GetPoint(EPoint.MAX_ATTACK_DAMAGE));

    /// <summary>
    /// As the original after an affect change: one character update if the speeds or the flags changed (a speed potion
    /// changes both), and the points if a speed did
    /// </summary>
    private void SendIfSeenChanged((byte Movement, byte Attack, ulong Flags, uint From, uint To) before, bool pointsSent = false)
    {
        var now = Seen;
        if (now == before) return;
        // the others see the speeds and the flags; the attack the window shows is the player's own, and rides on the points a speed sends anyway
        if ((now.Movement, now.Attack, now.Flags) != (before.Movement, before.Attack, before.Flags)) this.SendCharacterUpdate();
        if ((now.Movement, now.Attack, now.From, now.To) != (before.Movement, before.Attack, before.From, before.To) && !pointsSent) this.SendPoints();
    }

    /// <summary>
    /// The saved affects back, once in the game: the original also waits for the game phase before it loads them, the
    /// client drops them while it loads. Their time goes on from what was left: it counts while online only.
    /// </summary>
    public void RestoreAffects()
    {
        if (_loadedAffects is { } saved) PutBack(saved);
        if (_arrivesMounted)
        {
            _arrivesMounted = false;
            GetOnHorse(anywhere: true); // every refusal of a mount still holds: refused, he stands on foot
        }

        if (_arrivesWithLoss is { } taken)
        {
            _arrivesWithLoss = null;
            TellLoss(taken);
        }

        // after a load only, with or without affects: the maximum is final now (the passives came with the skills)
        if (!_lifeToRestore) return;
        _lifeToRestore = false;
        War?.TellBonus(this);
        RestoreLife();
        this.SendPoints();
        var protect = ComeBackFromDeath();
        // a dungeon copy is an entry as any; arena and war copies give none, unless their rules say he stands up
        if (CopyPlace is { } place && place.Map.Rules is not Dungeons.DungeonRun) protect = ProtectAtLogin;
        ProtectAtLogin = 0;
        if (protect > 0 && !Dead)
        {
            // just in the game: the monsters do not take him for a while, as after a restart on the spot
            AddAffect(ReviveInvisibleAffect, EApplyType.NONE, 0, (uint)EAffectFlags.REVIVE_INVISIBLE, protect, 0, evenIfZero: true);
        }
    }

    private void PutBack(AffectData[] saved)
    {
        foreach (var a in saved)
        {
            if (a.Type == MarkRow)
            {
                RestoreMark(a);
                continue;
            }

            if (a.Type == SavedAffectRows.FruitOfLife)
            {
                _fruitAgainAt = DateTimeOffset.FromUnixTimeSeconds(a.Value);
                continue;
            }

            if (a.Type == SavedAffectRows.GuildOfEffects)
            {
                _heldGuild = (uint)a.Value;
                continue;
            }

            if (GuildSkills.IsAffect(a.Type))
            {
                _heldEffects.Add(a);
                continue;
            }

            if (a.Type == HiredHorseRow)
            {
                _hiredUntil = HitClock + TimeSpan.FromSeconds(HiredSecondsLeft(a.Duration, _horse)); // what was left goes on, from the moment he is back; on foot, he mounts by the key
                continue;
            }

            if (a.Type >= SavedAffectRows.CooldownBase)
            {
                (Skills as PlayerSkills)?.RestoreCooldown(a.Type - SavedAffectRows.CooldownBase, a.Duration);
                continue;
            }

            // a form of a monster that is gone from the table ends here, as if its time were up (right or not at all)
            if (a.Type == PolymorphAffect && Services.GetService<IMonsterManager>()?.GetMonster((uint)a.Value) is null) continue;
            var duration = a.Duration;
            if (LongestSeconds(a.Type) is { } longest)
            {
                // a row of these with no time would never end; one too long would hold the recovery for as long
                if (duration <= 0) continue;
                duration = Math.Min(duration, longest);
            }

            AddAffect(a.Type, (EApplyType)a.ApplyOn, a.Value, a.Flag, duration, a.SpCost, evenIfZero: true);
        }

        _loadedAffects = null; // from now on every change is saved
        _heldSince = HitClock;
        if (_heldEffects.Count > 0) PutBackGuildEffects(); // at once when the war is known, before the life is restored
    }

    /// <summary>The longest a poison, a fire, a stun or a slow can have, in seconds; null for any other effect</summary>
    // ponytail: the durations of the skill table have no bound of their own: 30 s of stun and 60 s of slow are above what is given (our choice)
    private int? LongestSeconds(uint type)
    {
        var skills = Services.GetService<IOptions<GameOptions>>()?.Value.Skills ?? new SkillsOptions();
        int Ticks(int ticks) => (Math.Max(1, ticks) - 1) * skills.StatusIntervalSeconds + 1;
        return type switch
        {
            PoisonAffect => Ticks(skills.PoisonTicks),
            BurningAffect => Ticks(skills.FireTicks),
            BleedAffect => Ticks(LycanSkills.BleedTicks),
            StunAffect => Math.Max(30, Math.Max(skills.BonusStunSeconds, skills.CrushStunSeconds)),
            SlowAffect => Math.Max(60, skills.BonusSlowSeconds),
            _ => null,
        };
    }

    private (long Health, long Mana) _savedLife;
    private bool _lifeToRestore;

    /// <summary>
    /// The life and the SP of the last save, within the maximum the equipment and the affects give now (it may be less
    /// than at the save: a level, an item or an affect less). Life at least 1. A row with no life (0: never written with
    /// one, as the rows of tests) comes back with all of both. A dead player is saved alive (SyncRow). A new character is created with the maximum of its
    /// class at level 1 (PlayerManager).
    /// </summary>
    private void RestoreLife()
    {
        var (maxHp, maxSp) = ((long)GetPoint(EPoint.MAX_HP), (long)GetPoint(EPoint.MAX_SP));
        var (hp, sp) = _savedLife;
        (Health, Mana) = hp <= 0 ? (maxHp, maxSp) : (Math.Clamp(hp, 1, Math.Max(1, maxHp)), Math.Clamp(sp, 0, maxSp));
    }

    /// <summary>
    /// The affects as the original saves them: not the passive skills (set again at login), nor the
    /// ones it never saves (the war flag, the revive invisibility, premium) nor Muyeong, which its
    /// load drops. Each with the seconds it has left.
    /// </summary>
    internal List<AffectData> AffectsToSave()
    {
        var rows = new List<AffectData>();
        foreach (var a in _activeAffects)
        {
            // in a match the saves hold what the exit will have (a logout, an absence that ends): only what he brought
            if (CopyPlace?.Brought is { } brought && !brought.Contains((a.Type, a.ApplyOn))) continue;
            if (a.IsPassive || (a.Flag & HidingFlag) != 0 || a.Type is ReviveInvisibleAffect or WarFlagAffect or (uint)ESkill.FLAME_SPIRIT ||
                a.Type is >= PremiumAffectFirst and <= PremiumAffectLast)
            {
                continue;
            }

            var left = a.Duration <= 0 ? 0
                : a.SpCost > 0 ? a.SecondsLeft
                : _events.Remaining(a.ExpiryEventId) is { } time ? Math.Max(1, (int)Math.Ceiling(time.TotalSeconds)) : 1;
            rows.Add(new AffectData(a.Type, (byte)a.ApplyOn, a.Value, a.Flag, left, a.SpCost));
        }

        AppendGuildEffects(rows);
        (Skills as PlayerSkills)?.AppendCooldowns(rows);
        AppendMark(rows);
        AppendFruit(rows);
        if (Hired) rows.Add(new AffectData(HiredHorseRow, 0, 0, 0, Math.Max(1, (int)Math.Ceiling((_hiredUntil - HitClock).TotalSeconds)), 0));
        return rows;
    }

    internal const uint QuestBoostAffect = 600; // ours; outside what death leaves (KeptOnDeath): as a potion's
    private const uint ReviveInvisibleAffect = 215, WarFlagAffect = 222; // the original's affect numbers, named in our words
    private const uint PremiumAffectFirst = 500, PremiumAffectLast = 509;
    internal const uint StunAffect = 210, PolymorphAffect = 220, ChatBlockAffect = 223;
    private const uint PoisonAffect = 209, SlowAffect = 211, BurningAffect = 216;
    private const uint BleedAffect = 217; // our own number (not a skill's: 221 to 238 are the wards and boosts)

    private protected override bool SlowsTheSpeed => false;

    /// <summary>Poisoned: by the bites that run, or by the affect alone, which comes back at a login with its time left and bites no more</summary>
    internal bool FeelsPoison => IsPoisoned || _activeAffects.Exists(a => a.Type == PoisonAffect);

    /// <summary>Bleeding, as <see cref="FeelsPoison"/>: by the bites that run, or by the affect that came back at a login</summary>
    internal bool FeelsBleeding => IsBleeding || _activeAffects.Exists(a => a.Type == BleedAffect);

    internal void CurePoison()
    {
        ClearPoison();
        RemoveAffects(PoisonAffect);
    }

    private protected override void OnBadStatusRemoved()
    {
        foreach (var type in (ReadOnlySpan<uint>)[PoisonAffect, BurningAffect, StunAffect, SlowAffect, BleedAffect]) RemoveAffects(type);
    }

    internal override void RemoveGoodAffects()
    {
        for (var i = _activeAffects.Count - 1; i >= 0; i--)
        {
            var affect = _activeAffects[i];
            if (!affect.IsPassive && PlayerSkills.IsGoodAffect(affect.Type)) RemoveAffect(affect);
        }
    }

    /// <summary>In an arena match the stuns have diminishing returns (docs/design/combat/arenas.md, "Stuns")</summary>
    private const int StunWindowSeconds = 10;

    private TimeSpan _stunWindowStart;
    private int _stunsInWindow;

    /// <summary>
    /// Only in an arena match: from the start of the first stun that counted, the next 10 seconds are a window. The second stun in it lasts half as
    /// long and the third does nothing (a refused stun is not counted and does not move the window). After the window the next stun is a first one.
    /// Outside a match every stun is whole. Tick only, no allocation.
    /// </summary>
    private protected override TimeSpan StunAllowed(TimeSpan duration)
    {
        if (!InMatch) return duration;
        if (NoStunWindow()) return duration;
        return _stunsInWindow >= 2 ? TimeSpan.Zero : duration / 2;
    }

    /// <summary>In an arena match the slows have a window of their own (docs/design/combat/arenas.md, "Slow in a match"): the first lasts at most <see cref="FirstSlowSeconds"/>, the second half of that, the third nothing</summary>
    private const int FirstSlowSeconds = 4;

    private TimeSpan _slowWindowStart;
    private int _slowsInWindow;

    internal int SlowCountInWindow => _slowsInWindow;

    private bool NoSlowWindow() => _slowsInWindow == 0 || HitClock - _slowWindowStart >= TimeSpan.FromSeconds(StunWindowSeconds);

    private protected override TimeSpan SlowAllowed(TimeSpan duration)
    {
        if (!InMatch) return duration;
        var first = TimeSpan.FromSeconds(FirstSlowSeconds);
        if (NoSlowWindow()) return duration < first ? duration : first;
        return _slowsInWindow >= 2 ? TimeSpan.Zero : (duration < first ? duration : first) / 2;
    }

    private protected override void SlowBegun()
    {
        if (!InMatch) return;
        if (NoSlowWindow())
        {
            _slowWindowStart = HitClock;
            _slowsInWindow = 1;
        }
        else
        {
            _slowsInWindow++;
        }
    }

    private bool NoStunWindow() => _stunsInWindow == 0 || HitClock - _stunWindowStart >= TimeSpan.FromSeconds(StunWindowSeconds);

    /// <summary>Counted only where the stun really begins: one that does nothing, or that is cut below what is still on, is not</summary>
    private protected override void StunBegun()
    {
        if (!InMatch) return;
        if (NoStunWindow())
        {
            _stunWindowStart = HitClock;
            _stunsInWindow = 1;
        }
        else
        {
            _stunsInWindow++;
        }
    }

    /// <summary>The client draws poison, fire, stun and slow from the affects, so each also goes on as one</summary>
    private protected override void OnStatusStarted(EDamageType? dot, int seconds, bool stun = false, bool slow = false,
        int slowPercent = 0, bool bleed = false)
    {
        if (bleed)
        {
            AddAffect(BleedAffect, EApplyType.NONE, 0, (uint)EAffectFlags.POISON, seconds, 0, evenIfZero: true);
        }
        else if (stun)
        {
            AddAffect(StunAffect, EApplyType.NONE, 0, (uint)EAffectFlags.STUN, seconds, 0, evenIfZero: true);
        }
        else if (slow)
        {
            AddAffect(SlowAffect, EApplyType.MOV_SPEED, -slowPercent, (uint)EAffectFlags.SLOW, seconds, 0);
        }
        else if (dot == EDamageType.POISON)
        {
            AddAffect(PoisonAffect, EApplyType.NONE, 0, (uint)EAffectFlags.POISON, seconds, 0, evenIfZero: true);
        }
        else if (dot == EDamageType.FIRE)
        {
            AddAffect(BurningAffect, EApplyType.NONE, 0, (uint)EAffectFlags.FIRE, seconds, 0, evenIfZero: true);
        }
    }

    /// <summary>
    /// As the original at death: every affect goes (skill buffs, potions, poison, stun, polymorph, quest
    /// affects) but the chat block, 500 to 599 (premium, the books, auto potions...) and the ones it never saves (the
    /// war flag, the revive invisibility). Passive skills are points there, not affects: they stay.
    /// </summary>
    private void ClearAffectsOnDeath()
    {
        for (var i = _activeAffects.Count - 1; i >= 0; i--)
        {
            var a = _activeAffects[i];
            if (a.IsPassive || KeptOnDeath(a.Type)) continue;
            RemoveAffect(a); // tells the client and saves, as the original sends each AffectRemove
        }
    }

    internal static bool KeptOnDeath(uint type) =>
        type is ChatBlockAffect or WarFlagAffect or PlayerUtils.TimedItems.Unseen or >= 500 and < 600;

    /// <summary>Turned into a monster (the polymorph affect): status points do not move then (S2-06)</summary>
    internal bool IsPolymorphed => _activeAffects.Exists(a => a.Type == PolymorphAffect);

    /// <summary>The original's gate before a skill: no skill stunned or polymorphed; dead, the server
    /// checks too instead of trusting the client</summary>
    internal bool CannotUseSkills =>
        Dead || MountVnum != 0 || // in the saddle every active skill is refused, the buffs on oneself too (horse.md; the riding skills are an exception when they exist)
        IsDisabled || _activeAffects.Exists(a => a.Type is PolymorphAffect);

    /// <summary>
    /// Stunned, by the timer of the status (<see cref="Entity.IsStunned"/>) or by the affect, which also comes back at a login (with its time left, at
    /// least a second, so it ends by itself). The client does not send a step, a hit, a shot, a skill or an order to mount while it lasts, so the server
    /// refuses them: the one question all those paths ask. Chat, whispers, closing windows and the use of items stay as they are
    /// </summary>
    internal bool IsDisabled =>
        IsStunned || _activeAffects.Exists(a => a.Type == StunAffect || ((EAffectFlags)a.Flag & EAffectFlags.STUN) != 0);

    /// <summary>Queues the affects as they are now (no I/O: also from the tick, when one ends)</summary>
    // ponytail: the whole set on every change (a list and an array, 1 DELETE + N INSERT per player and batch, coalesced);
    // write only what changed if profiling ever shows the buffs of a fight here
    internal void SaveAffects() => QueueAffects([.. AffectsToSave()]);

    private void QueueAffects(AffectData[] affects)
    {
        // not before RestoreAffects: an empty list would delete what the last session saved
        if (_deadLettered || _handedOver || _loadedAffects is not null) return;
        _writeBehind?.SaveAffects(Player.Id, affects, _session);
    }

    /// <summary>
    /// The original's chat block (ChatBlockAffect, a GM's punishment): true while it lasts, after telling the
    /// player, as the original's chat (with the time left) and whisper (only that it is blocked)
    /// </summary>
    internal AccountMute Mute { get; } = new(); // the mute of the account (S2-50): the chat reads it

    internal bool IsChatBlocked(bool withTimeLeft)
    {
        var block = _activeAffects.Find(a => a.Type == ChatBlockAffect);
        if (block is null) return false;

        var left = !withTimeLeft || block.Duration <= 0 ? 0
            : _events.Remaining(block.ExpiryEventId) is { } time ? (int)Math.Ceiling(time.TotalSeconds) : 0;
        var (text, a, b, c) = ChatBlock(left);
        this.SendText(text, a, b, c);
        return true;
    }

    /// <summary>The original's chat block message: its text, and the numbers it names in their order</summary>
    internal static (Text Text, int A, int B, int C) ChatBlock(int seconds)
    {
        if (seconds <= 0) return (Texts.Chat.Blocked, 0, 0, 0);

        int hours = seconds / 3600, minutes = seconds % 3600 / 60;
        seconds %= 60;
        return (hours, minutes) switch
        {
            (> 0, > 0) => (Texts.Chat.BlockedHoursMinutesSeconds, hours, minutes, seconds),
            (> 0, _) => (Texts.Chat.BlockedHoursSeconds, hours, seconds, 0),
            (_, > 0) => (Texts.Chat.BlockedMinutesSeconds, minutes, seconds, 0),
            _ => (Texts.Chat.BlockedSeconds, seconds, 0, 0),
        };
    }

    /// <summary>An affect of this type, on <paramref name="applyOn"/> if given</summary>
    internal bool HasAffect(uint type, EApplyType? applyOn = null)
    {
        AssertReadOnTick("HasAffect read outside the tick"); // Debug only: a walk of a list the tick changes
        return _activeAffects.Exists(a => a.Type == type && (applyOn is null || a.ApplyOn == applyOn));
    }

    /// <summary>For the staff: one line for each affect on him, as <c>type: apply value</c></summary>
    internal List<string> AffectsNow() =>
        _activeAffects.Where(a => !a.IsPassive).Select(a => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{a.Type}: {a.ApplyOn} {a.Value}")).ToList();

    /// <summary>Remove every non-passive affect of the given type (e.g. all buffs of one skill).</summary>
    /// <returns>True if at least one affect was removed.</returns>
    public bool RemoveAffects(uint type)
    {
        var removed = false;
        for (var i = _activeAffects.Count - 1; i >= 0; i--)
        {
            var affect = _activeAffects[i];
            if (affect.Type != type || affect.IsPassive) continue;

            RemoveAffect(affect);
            removed = true;
        }

        return removed;
    }

    /// <summary>Remove an affect by type+applyOn, cancel its expiry event, and notify the client.</summary>
    public void RemoveAffect(uint type, EApplyType applyOn)
    {
        var affect = _activeAffects.FirstOrDefault(a => a.Type == type && a.ApplyOn == applyOn);
        if (affect is not null) RemoveAffect(affect);
    }

    /// <summary>Remove this affect instance (not another one with the same type, such as a passive).</summary>
    private void RemoveAffect(ActiveAffect affect)
    {
        AssertTheTick();
        var seen = Seen;
        if (!_activeAffects.Remove(affect)) return;
        var wasHidden = Hidden;
        _affectBonus[(byte)affect.ApplyOn] -= affect.Value;
        _maxDirty = true;
        if (affect.Type == ReviveInvisibleAffect)
        {
            ReviveProtected = false;
            PositionChanged = true; // the aggressive monsters near look at him again (Map.UpdateView)
        }
        else if (affect.Type == (uint)ESkill.FEAR && !affect.IsPassive) PositionChanged = true; // and those Fear held back
        else if (affect.Type == PlayerUtils.TimedItems.Unseen)
        {
            UnseenByMonsters = false;
            PositionChanged = true; // and those the fish held back
        }

        if (affect.ExpiryEventId >= 0) _events.CancelEvent(affect.ExpiryEventId);
        Connection.Send(new AffectRemove { Type = affect.Type, ApplyOn = ItemEffects.PointOf(affect.ApplyOn) });
        if (affect.Type == PolymorphAffect) FormChanged();

        var pointsSent = AffectChanged(affect.ApplyOn);
        if (!affect.IsPassive) SaveAffects(); // ended, used up or removed: not back at the next login

        SendIfSeenChanged(seen, pointsSent); // the effect ends for whoever is around (still only the ones who see him, if he was hidden)
        if (wasHidden && !ComputeHidden())
        {
            Hidden = false;
            CameOut();
        }
    }

    /// <summary>
    /// Drop every affect and cancel their timers (expiry and SP drain) without telling the client; called when
    /// the player leaves the world, so no event keeps running on an entity that is gone.
    /// </summary>
    public void ClearAffects()
    {
        foreach (var affect in _activeAffects)
        {
            if (affect.ExpiryEventId >= 0) _events.CancelEvent(affect.ExpiryEventId);
        }

        _activeAffects.Clear();
        Array.Clear(_affectBonus);
        _maxDirty = true;
        ReviveProtected = false;
        UnseenByMonsters = false;
    }

    /// <summary>Server-side (window, position) to the slot id the original client expects
    /// (equipment lives after the inventory pages, at CLIENT_EQUIPMENT_START).</summary>
    public (WindowType Window, ushort Position) ToClientItemPosition(WindowType internalWindow, long internalPosition)
    {
        if (internalWindow == WindowType.EQUIPMENT)
            return (WindowType.INVENTORY, (ushort)(CLIENT_EQUIPMENT_START + internalPosition));

        if (internalWindow == WindowType.INVENTORY && internalPosition >= Inventory.Size)
            return (WindowType.INVENTORY, (ushort)(CLIENT_EQUIPMENT_START + (internalPosition - Inventory.Size)));

        return (internalWindow, (ushort)internalPosition);
    }

    /// <summary>Client slot id to the server-side (window, position).</summary>
    public (WindowType Window, ushort Position) ToInternalItemPosition(WindowType clientWindow, ushort clientPosition)
    {
        if (clientWindow == WindowType.INVENTORY)
        {
            if (clientPosition >= CLIENT_EQUIPMENT_START)
                return (WindowType.INVENTORY, (ushort)(Inventory.Size + (clientPosition - CLIENT_EQUIPMENT_START)));

            return (WindowType.INVENTORY, clientPosition);
        }

        if (clientWindow == WindowType.EQUIPMENT)
        {
            // Some client code paths use EQUIPMENT with relative slot ids, others with absolute c_Equipment_* ids.
            if (clientPosition >= CLIENT_EQUIPMENT_START)
                return (WindowType.INVENTORY, (ushort)(Inventory.Size + (clientPosition - CLIENT_EQUIPMENT_START)));

            return (WindowType.INVENTORY, (ushort)(Inventory.Size + clientPosition));
        }

        return (clientWindow, clientPosition);
    }

    public void Disconnect()
    {
        ForgetTakingPart();
        Inventory.OnSlotChanged -= Inventory_OnSlotChanged;
        Connection.Close();
    }

    public override string ToString()
    {
        return Player.Name + "(Player)";
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_isDisposed) return;

        if (disposing)
        {
            Storage.Close(this, notify: false); // the account's storage is free for its other characters
            if (_writeBehind is not null)
            {
                _writeBehind.PlayerDeadLettered -= OnDeadLettered;
                _writeBehind.SessionSuperseded -= OnSuperseded;
            }

            _disposeRequested = true; // before the try, so a save releasing the lock now sees it
            Thread.MemoryBarrier(); // store-load: the flag must be visible before Wait(0) reads the count
            bool anyRunning;
            lock (_handlersLock) anyRunning = _running.Count > 0;
            if (anyRunning) _ = WarnOfLateHandlersAsync();
            TryDisposeScope();
        }

        _isDisposed = true;
    }
}
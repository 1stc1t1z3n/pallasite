using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types;
using Pallasite.Game.Drops;

namespace Pallasite.Game.Extensions;

public class GameOptions
{
    /// <summary>
    /// Contains the in-game shop webpage address
    /// </summary>
    public string InGameShop { get; set; } = "https://example.com/";

    /// <summary>
    /// Contains the starting locations for each empire.
    /// <remarks>Index 0 will always contain a invalid empire coordinates</remarks>
    /// </summary>
    public Dictionary<EEmpire, Coordinates> Empire { get; set; } = new();

    /// <summary>The Zen Bean: gives back up to 500 rank points of a negative rank, never past zero. 0: none</summary>
    public uint ZenBeanItem { get; set; } = 70102;

    public NameChangeOptions NameChange { get; set; } = new();
    /// <summary>The stamina of running (docs/design/characters/running-stamina.md)</summary>
    public StaminaOptions Stamina { get; set; } = new();

    public SkillsOptions Skills { get; set; } = new SkillsOptions();

    public DropOptions Drops { get; set; } = new DropOptions();

    public GuildOptions Guild { get; set; } = new GuildOptions();

    public BattleOptions Battle { get; set; } = new BattleOptions();

    public PvpOptions Pvp { get; set; } = new();

    public RestartOptions Restart { get; set; } = new();

    /// <summary>The experience a monster takes when it kills a character (docs/design/characters/game-loop-and-balance.md, section 2.5)</summary>
    public DeathOptions Death { get; set; } = new();

    /// <summary>The two special equipment places and the items that sit there (docs/design/items/special-slots.md)</summary>
    public SpecialItemsOptions Special { get; set; } = new();

    /// <summary>Belts and their own bag (docs/design/items/belts.md). Not classic: off</summary>
    public BeltOptions Belts { get; set; } = new();

    /// <summary>Mining (docs/design/items/mining.md)</summary>
    public Mining.MiningOptions Mining { get; set; } = new();

    public MonsterSkillsOptions MonsterSkills { get; set; } = new();

    public ChatOptions Chat { get; set; } = new ChatOptions();

    public Pallasite.Game.Friends.FriendsOptions Friends { get; set; } = new();

    public PrivateShopOptions PrivateShops { get; set; } = new();

    /// <summary>The storage of an account: the fee of the first opening</summary>
    public StorageOptions Storage { get; set; } = new();

    public MarketOptions Market { get; set; } = new();

    public RatesOptions Rates { get; set; } = new RatesOptions();

    /// <summary>Named periods and what only drops in them (docs/design/events/event-periods.md)</summary>
    public Periods.PeriodsOptions Periods { get; set; } = new();

    public KingdomWar.KingdomWarOptions KingdomWar { get; set; } = new();

    public SashOptions Sash { get; set; } = new SashOptions();

    public DungeonOptions Dungeons { get; set; } = new();

    /// <summary>The Lycan (docs/guide/configuration/game.md)</summary>
    public PlayerUtils.LycanOptions Lycan { get; set; } = new();

    /// <summary>What a character is given when it is made (docs/guide/configuration/game.md)</summary>
    public NewCharacterOptions NewCharacter { get; set; } = new();

    /// <summary>How the data files are read (docs/guide/configuration/game.md)</summary>
    public DataOptions Data { get; set; } = new();

    /// <summary>The quests (QM-10)</summary>
    public QuestOptions Quests { get; set; } = new();

    /// <summary>The party finder (docs/design/social/party-finder.md)</summary>
    public PartyFinderOptions PartyFinder { get; set; } = new();

    /// <summary>The leader's call of a member (docs/design/social/party-roles.md)</summary>
    public PartyOptions Party { get; set; } = new();

    /// <summary>The channels of the realm (empty: one, with no configuration). See <see cref="Pallasite.Game.Channels.ChannelInfo"/></summary>
    // Empty by default: a list set here would be appended to by the configuration binder instead of replaced
    public IReadOnlyList<ChannelEntry> Channels { get; set; } = [];

    /// <summary>
    /// <c>/channel N</c> changes channel inside the game (docs/design/world/channels.md). Off, as the classic game: one logs out and picks another
    /// </summary>
    public bool ChangeChannelInGame { get; set; }

    public bool ChannelsAreValid => Channels.Count == 0 ||
        Channels.Select(c => c.Id).Distinct().Count() == Channels.Count && Channels.All(c => c.IsValid);

    public const string ChannelsError = "Game:Channels: ids are 1 to 99 and not repeated, Name is 1 to 32 characters, Port 0 to 65535, MaxPlayers 1 to 100000, BusyPercent 1 to 100, ReservedSeconds 0 to 3600";

    public RespawnOptions Respawn { get; set; } = new();

    /// <summary>How long a logout or a committed save waits for a yang unit of the market whose outcome is not known; then it goes on without writing the row</summary>
    public int YangUnitWaitSeconds { get; set; } = 30;

    public const int MinYangUnitWaitSeconds = 1;
    public const int MaxYangUnitWaitSeconds = 300;
    public static string YangUnitWaitError => $"Game:YangUnitWaitSeconds must be between {MinYangUnitWaitSeconds} and {MaxYangUnitWaitSeconds}";
    public bool YangUnitWaitIsValid => YangUnitWaitSeconds is >= MinYangUnitWaitSeconds and <= MaxYangUnitWaitSeconds;

    public PortalOptions Portals { get; set; } = new();

    /// <summary>Guild land (docs/design/guilds/guild-land.md)</summary>
    public GuildLandOptions GuildLand { get; set; } = new();

    /// <summary>The wait before a log out, a change of character or a quit (docs/design/world/logout-wait.md)</summary>
    public LogoutOptions Logout { get; set; } = new();

    public MapsOptions Maps { get; set; } = new();

    /// <summary>The horse (docs/design/characters/horse.md)</summary>
    public HorseOptions Horse { get; set; } = new();

    /// <summary>The polymorph balls (docs/design/characters/polymorph.md)</summary>
    public PolymorphOptions Polymorph { get; set; } = new();

    /// <summary>Fishing (docs/design/items/fishing.md)</summary>
    public Fishing.FishingOptions Fishing { get; set; } = new();

    /// <summary>Marriage (docs/design/social/marriage.md)</summary>
    public Marriages.MarriageOptions Marriage { get; set; } = new();

    /// <summary>The quiz event (docs/design/events/quiz-event.md)</summary>
    public Quiz.QuizOptions Quiz { get; set; } = new();

    /// <summary>
    /// Seconds between the snapshots of an online player (position, gold, level...) put in the write-behind
    /// queue (ADR-003). A crash loses at most this much of the player row; gold changes are saved at once.
    /// </summary>
    public int PlayerSnapshotSeconds { get; set; } = 30;

    /// <summary>
    /// Ticks of the world a second. The game goes at the same speed at any rate: a lower one costs less CPU and answers
    /// later (up to a tick for each packet). Not below <see cref="MinTickRate"/>: two hits received in different ticks
    /// look up to a tick closer than they were sent, and the attack speed check (S2-04) leaves the fastest legit
    /// pace (a dagger's, ~117 ms with a limit of ~48) room for the 40 ms of the original's pulse, not for much more.
    /// </summary>
    public int TickRate { get; set; } = 100;

    /// <summary>The language of an account that never chose one (<c>/language</c>): "pt" or "en"</summary>
    public string DefaultLanguage { get; set; } = "pt";

    /// <summary>The original's ticks per second</summary>
    public const int MinTickRate = 25;

    /// <summary>10 ms: the sleep of the tick thread is ~1 ms precise</summary>
    public const int MaxTickRate = 100;
}

/// <summary>
/// How fast the monsters of a map come back (docs/design/monsters/dynamic-respawn.md). With one channel for everybody, a place with many hunters
/// would run dry: when few of the map's monsters stand, the ones that die come back sooner.
/// </summary>
public class PolymorphOptions
{
    /// <summary>False: the balls do nothing yet, as before, and are not used up</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>How many levels above his own the monster of a ball may be at level 1; falling in a straight line to 0 at <see cref="NoMarginFromLevel"/></summary>
    public int MarginAtLevel1 { get; set; } = 20;

    /// <summary>From this level on the monster may not be above his own level</summary>
    public int NoMarginFromLevel { get; set; } = 70;

    /// <summary>The seconds of a form with no skill</summary>
    public int BaseSeconds { get; set; } = 180;

    /// <summary>More seconds for every level of the Polymorph skill (0 to 40)</summary>
    public int SecondsPerSkillLevel { get; set; } = 15;

    /// <summary>The percent the form adds to his own attack with no skill</summary>
    public int BaseAttackPercent { get; set; } = 10;

    /// <summary>More percent for every level of the skill</summary>
    public int AttackPercentPerSkillLevel { get; set; } = 1;

    internal bool IsValid => MarginAtLevel1 >= 0 && NoMarginFromLevel > 1 && BaseSeconds > 0 && SecondsPerSkillLevel >= 0 && BaseAttackPercent >= 0 &&
                             AttackPercentPerSkillLevel >= 0;

    internal const string Error = "Game:Polymorph: MarginAtLevel1, SecondsPerSkillLevel and the attack percents cannot be negative, BaseSeconds is above 0 and NoMarginFromLevel above 1";

    /// <summary>The highest monster level a player of <paramref name="level"/> may become: his own plus a margin that falls to 0</summary>
    internal int MaxMonsterLevel(int level) =>
        level + (level >= NoMarginFromLevel ? 0 : MarginAtLevel1 * (NoMarginFromLevel - level) / (NoMarginFromLevel - 1));
}

public class RespawnOptions
{
    /// <summary>On or off for the maps that <see cref="DynamicMaps"/> does not name. Off by default: the times are those of the files</summary>
    public bool Dynamic { get; set; }

    /// <summary>
    /// The lowest factor of the respawn time (the time of a point times the share of the map's monsters that stand, never under this).
    /// 1/3: a map nearly empty brings them back in a third of the time
    /// </summary>
    public double MinFactor { get; set; } = 1.0 / 3.0;

    /// <summary>Maps that switch it off or on, or have another lowest factor; the others follow <see cref="Dynamic"/> and <see cref="MinFactor"/></summary>
    public Dictionary<string, DynamicMapOptions> DynamicMaps { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>No lower: a factor of 0.01 would bring them back a hundred times as fast</summary>
    public const double LowestFactor = 0.1;

    /// <summary>
    /// On by default: the respawn of the classic game. Each place of the map fires every <c>time</c> seconds of its data, counted from its own
    /// start, and at a turn fills what is missing: a group is missing once the body of the leader it came with is gone, whatever is left of its
    /// followers. The dynamic respawn is ignored then (one warning at start). A dungeon's copies keep their own rules.
    /// Off: a group comes back when all of it is dead.
    /// </summary>
    public bool Classic { get; set; } = true;

    /// <summary>
    /// With <see cref="Classic"/>: a place does not fill while the monsters left there without a leader number this many of its largest groups
    /// or more. 0, the default: no such limit, only the ceiling of <see cref="LeaderlessCeiling"/> groups
    /// </summary>
    public int MaxLeaderlessGroups { get; set; }

    /// <summary>
    /// With <see cref="Classic"/>. Off: every place's clock starts within 16 s of the start of the map, so they fire in step. On: the first turn of each
    /// place is a random moment of its own time, so the map fills evenly
    /// </summary>
    public bool SpreadClocks { get; set; }

    /// <summary>Technical protection, always on: the most a place keeps without a leader, in its largest groups, so a ground cannot grow without end</summary>
    public const int LeaderlessCeiling = 10;

    public bool IsValid => MaxLeaderlessGroups >= 0 && ValidFactor(MinFactor) && DynamicMaps.All(m => !string.IsNullOrWhiteSpace(m.Key) && m.Value is not null &&
                                                                         (m.Value.MinFactor is not { } f || ValidFactor(f)));

    private static bool ValidFactor(double f) => f is >= LowestFactor and <= 1;

    public const string Error = "Game:Respawn: MinFactor and the MinFactor of each map in DynamicMaps are 0.1 to 1, DynamicMaps has names of maps and MaxLeaderlessGroups is 0 or more";
}

/// <summary>One map's own say in <see cref="RespawnOptions"/> (a value that is left out follows the general one)</summary>
public class DynamicMapOptions
{
    public bool? Enabled { get; set; }

    public double? MinFactor { get; set; }
}

/// <summary>One channel of <c>Game:Channels</c>: <c>Host</c> and <c>Port</c> are where the client reaches it (the release tools write them in the manifest and in the client's list)</summary>
public class ChannelEntry
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string? Host { get; set; }
    public int Port { get; set; }
    public int MaxPlayers { get; set; } = 500;
    public int BusyPercent { get; set; } = 70;

    /// <summary>Seconds a place stays for an account that lost its connection while the channel is full (0: none)</summary>
    public int ReservedSeconds { get; set; } = 120;

    public bool IsValid => Id is >= 1 and <= 99 && Name.Length is >= 1 and <= 32 && Port is >= 0 and <= 65535 &&
                           MaxPlayers is >= 1 and <= 100_000 && BusyPercent is >= 1 and <= 100 && ReservedSeconds is >= 0 and <= 3600;
}

/// <summary>The copies of a map that dungeons run in (DG-02, docs/design/dungeons/instances.md)</summary>
public class DataOptions
{
    /// <summary>The code page of the names the players read, <c>TranslatedName</c> in <c>item_proto</c> and <c>mob_proto</c> (the internal <c>Name</c> stays EUC-KR, the code page of the drop files): <c>windows-1252</c> (Western data, the default) or <c>EUC-KR</c> (Korean data)</summary>
    public string NameEncoding { get; set; } = DataNames.Default;
}

public class DungeonOptions
{
    /// <summary>Copies that may exist at once in this process (the target of DG-09 is 30). 0: none can be made</summary>
    public int MaxCopies { get; set; } = 30;

    /// <summary>Copies of the arena that may exist at once (its own cap: the dungeons' copies and the arena's do not take each other's places)</summary>
    public int MaxArenaCopies { get; set; } = 10;

    /// <summary>What the prize of a dungeon file may give (see <c>DungeonLimits</c>)</summary>
    public Pallasite.Game.Dungeons.DungeonLimits Limits { get; set; } = new();

    /// <summary>Monsters that one step of a phase may put at once, groups counted (60; at most 1500: a realm raises it after measuring its own tick)</summary>
    public int MaxMonstersAtOnce { get; set; } = Pallasite.Game.Dungeons.DungeonFile.MaxMonstersAtOnce;

    /// <summary>
    /// Monsters that the dungeon copies of the server are held to together (6000): a running copy counts with what lives in it, never less than half
    /// of its number at once (the file's <c>monstersAtOnce</c>, else <see cref="MaxMonstersAtOnce"/>); a new one, counted whole, that would pass
    /// this is refused at the entry. Copies that fill a floor at once can pass it
    /// </summary>
    public int MaxMonstersOfCopies { get; set; } = Pallasite.Game.Dungeons.DungeonLimits.DefaultMonstersOfCopies;

    /// <summary>Seconds a copy with no player in it lives before it closes by itself (so a copy nobody entered cannot stay)</summary>
    public int IdleSeconds { get; set; } = 300;

    /// <summary>Seconds a character that is not in the world keeps its place on a copy (a lost connection, the way in)</summary>
    public int AbsentSeconds { get; set; } = 180;

    /// <summary>Copies of one owner (a party) that no player has entered yet: so one owner cannot take every copy by asking again and again</summary>
    public int MaxWaitingPerOwner { get; set; } = 1;

    /// <summary>Seconds between two copies made by the same account at the guard (0: no wait)</summary>
    public int EntryEverySeconds { get; set; } = 20;

    /// <summary>Seconds a dungeon copy with no player and no place lives (a party that left it: the copy is of no use to anybody)</summary>
    public int EmptySeconds { get; set; } = 15;

    /// <summary>Copies of dungeons that one account has open at once, whoever came in (a party or alone)</summary>
    public int MaxLivePerAccount { get; set; } = 2;

    /// <summary>Copies of dungeons that all the accounts of one address have open at once (a shared home or a café: 10; 0: no limit). Staff are not counted</summary>
    public int MaxLivePerAddress { get; set; } = 10;

    /// <summary>
    /// The share, in percent, of the life of the monsters put in a phase that one character must have dealt to monsters, taken from them, or given back to members
    /// (a strengthening or a cleansing on a member counts half of it) for the phase to count as one he took part in (0 to 100). See docs/design/dungeons/instances.md section 4
    /// </summary>
    public int PhaseWorkPercent { get; set; } = 1;

    /// <summary>
    /// The acts a character must have in a phase besides that share (0 to 100; a blow that did damage, a blow taken from a monster, a healing that gave life back:
    /// one each). One blow of a strong character is more than the share of a small phase. Two casts on members are enough alone
    /// </summary>
    public int PhaseActs { get; set; } = 5;

    /// <summary>Seconds after the last hit given or taken in which a character cannot leave a copy by its own will (0: no wait). The dead may</summary>
    public int FightSeconds { get; set; } = 10;

    /// <summary>Seconds with a phase under way and nobody acting (damage, a heal, a blessing) after which the copy closes, with a warning 120 s before (0: never; else 30 to 86400)</summary>
    public int NoActCloseSeconds { get; set; } = 600;

    /// <summary>Tries of the prize that waits (and could not be given because it threw) before the server stops trying by itself and writes a line for the staff; it stays claimable at the guard (1 to 20)</summary>
    public int ClaimTries { get; set; } = 3;

    /// <summary>Seconds between the win of a dungeon and the moment everybody still inside is sent to the exit</summary>
    public int WonSeconds { get; set; } = 60;

    /// <summary>Seconds after a win during which a character that was away (logged out, copy still open) gets its prize when it is back (0 to 600; 0: only who is there)</summary>
    public int PrizeWaitSeconds { get; set; } = 120;

    /// <summary>Percent of the phases that ran while a character was inside, in which he must have acted (damage, a heal or a blessing given), to have the prize and the experience of the win; at least one phase (0 to 100)</summary>
    public int PrizeActPercent { get; set; } = 50;

    /// <summary>The hour the day of the prizes starts, <c>HH:mm</c> on the clock of <see cref="TimeZone"/> (docs/design/dungeons/instances.md section 4)</summary>
    public string DayStart { get; set; } = "06:00";

    /// <summary>The time zone of the day of the prizes (an id of the system, <c>Europe/Lisbon</c>)</summary>
    public string TimeZone { get; set; } = "Europe/Lisbon";

    /// <summary>Seconds the members of a party have to answer "Enter" when the leader opens the entrance (5 to 60); 0: nobody is asked</summary>
    public int ConsentSeconds { get; set; } = 20;

    /// <summary>Seconds a leader waits to ask again after a member refused (0 to 600)</summary>
    public int RefusalWaitSeconds { get; set; } = 30;

    public const int MaxCopiesLimit = 500;
    public const int MinIdleSeconds = 10;
    public const int MaxSeconds = 86_400;

    public bool IsValid => MaxCopies is >= 0 and <= MaxCopiesLimit && IdleSeconds is >= MinIdleSeconds and <= MaxSeconds &&
                           AbsentSeconds is >= MinIdleSeconds and <= MaxSeconds && MaxWaitingPerOwner is >= 1 and <= 10 &&
                           EntryEverySeconds is >= 0 and <= 3600 && EmptySeconds is >= 1 and <= 3600 && MaxLivePerAccount is >= 1 and <= 10 &&
                           FightSeconds is >= 0 and <= 300 && WonSeconds is >= 1 and <= 600 && (ConsentSeconds == 0 || ConsentSeconds is >= 5 and <= 60) && RefusalWaitSeconds is >= 0 and <= 600 && PrizeWaitSeconds is >= 0 and <= 600 && PrizeActPercent is >= 0 and <= 100 && MaxLivePerAddress is >= 0 and <= 500 && PhaseWorkPercent is >= 0 and <= 100 && PhaseActs is >= 0 and <= 100 &&
                           MaxArenaCopies is >= 0 and <= MaxCopiesLimit && (NoActCloseSeconds == 0 || NoActCloseSeconds is >= 30 and <= MaxSeconds) && ClaimTries is >= 1 and <= 20 &&
                           MaxMonstersAtOnce is >= 1 and <= Pallasite.Game.Dungeons.DungeonFile.MaxMonstersAtOnceLimit && MaxMonstersOfCopies is >= 1 and <= 1_000_000 && Dungeons.DungeonDay.TryParseStart(DayStart, out _) && TimeZoneInfo.TryFindSystemTimeZoneById(TimeZone, out _);

    public const string Error = "Game:Dungeons: MaxCopies and MaxArenaCopies are 0 to 500, NoActCloseSeconds is 0 or 30 to 86400, ClaimTries is 1 to 20, IdleSeconds and AbsentSeconds are 10 to 86400, MaxWaitingPerOwner is 1 to 10, EntryEverySeconds is 0 to 3600, EmptySeconds is 1 to 3600, MaxLivePerAccount is 1 to 10, FightSeconds is 0 to 300, WonSeconds is 1 to 600, ConsentSeconds is 0 or 5 to 60, RefusalWaitSeconds is 0 to 600, PrizeWaitSeconds is 0 to 600, PrizeActPercent is 0 to 100, MaxLivePerAddress is 0 to 500, PhaseWorkPercent is 0 to 100, PhaseActs is 0 to 100, DayStart is HH:mm and TimeZone is a time zone of the system, MaxMonstersAtOnce is 1 to 1500, MaxMonstersOfCopies is 1 to 1000000";
}

/// <summary>BAL-11: the sash</summary>
public class SashOptions
{
    public const int DefaultMaxAbsorption = 20;

    /// <summary>The original's own maximum</summary>
    public const int OriginalMaxAbsorption = 25;

    /// <summary>
    /// The most a sash absorbs, in percent. A combination never gives more, and a sash with more (an older one) counts as this
    /// where its bonus is read; the item is not changed.
    /// </summary>
    public int MaxAbsorption { get; set; } = DefaultMaxAbsorption;

    public bool IsValid => MaxAbsorption is >= 1 and <= OriginalMaxAbsorption;
}

/// <summary>BAL-01: the server rates, in percent (100 is x1)</summary>
public class RatesOptions
{
    /// <summary>
    /// The most the timed experience bonuses (the 30-minute ring, the potions, the grilled fish) give together, in percent; one that alone
    /// gives more keeps its own. Worn items are not counted
    /// </summary>
    public int TimedExpBonusCap { get; set; } = 100;

    /// <summary>
    /// The experience rate by level range: each band applies from its level up to the next band. Empty: x1 for every level.
    /// A level below the first band is x1 too. The rate is the one of the level of the character that gets the experience
    /// (the killer, and a party's members near the kill).
    /// </summary>
    // Empty by default: a list set here would be appended to by the configuration binder instead of replaced
    public IReadOnlyList<ExpRateBand> Exp { get; set; } = [];

    /// <summary>
    /// Extra experience in percent for a kill shared by a party, for 2, 3, ... 8 members sharing it (seven values). Empty:
    /// <see cref="DefaultPartyBonus"/>. The bonus of the time together (<see cref="PartyTimeBonusPercent"/>) is added to it.
    /// </summary>
    public IReadOnlyList<int> PartyBonus { get; set; } = [];

    /// <summary>
    /// Seconds a party member counts as taking part after hitting a monster, being hit by one, healing, blessing or cleansing another
    /// member (S2-68, docs/design/social/party-taking-part.md). One who has not shares no experience of a kill and does not count for the bonus.
    /// 0 turns the rule off: every member alive and near shares, as in the original
    /// </summary>
    public int PartyTakePartSeconds { get; set; } = 120;

    /// <summary>The most seconds a blessing on another member counts as taking part, however long the blessing lasts</summary>
    public int PartyBlessingMaxSeconds { get; set; } = 300;

    /// <summary>
    /// Minutes a party has to be together for <see cref="PartyTimeBonusPercent"/> more experience, once: it does not grow, stays while the party lives
    /// (also when members change) and is added to the bonus of the number of members. 0 turns it off
    /// </summary>
    public int PartyTimeBonusMinutes { get; set; } = 60;

    /// <summary>The experience in percent the time together gives, once (<see cref="PartyTimeBonusMinutes"/>)</summary>
    public int PartyTimeBonusPercent { get; set; } = 5;

    /// <summary>The bonus of the time together, in percent, for a party that has been together this long</summary>
    public int PartyTimeBonusFor(TimeSpan together) =>
        PartyTimeBonusMinutes > 0 && together >= TimeSpan.FromMinutes(PartyTimeBonusMinutes) ? PartyTimeBonusPercent : 0;

    /// <summary>The bonus of the public wiki's experience page: 12, 18, 26, 40, 53, 70 and 100 percent for 2 to 8 members</summary>
    public static readonly IReadOnlyList<int> DefaultPartyBonus = [12, 18, 26, 40, 53, 70, 100];

    /// <summary>The party bonus in percent for this many members sharing a kill (none alone)</summary>
    public int PartyBonusFor(int members)
    {
        if (members < 2) return 0;
        var list = PartyBonus.Count == 0 ? DefaultPartyBonus : PartyBonus;
        return list[Math.Min(members - 2, list.Count - 1)];
    }

    /// <summary>
    /// The rate of the items that fall by chance, in percent (100 = x1): it multiplies the chance of every item drop of a
    /// monster or a stone (<c>DropProvider.CalculateDropPercentages</c> is the one place). Not the experience: that is <see cref="Exp"/>.
    /// </summary>
    public int Item { get; set; } = 100;

    /// <summary>The rate of the chance that a kill drops yang, in percent (100 = x1): <c>DropProvider.GoldDropPercent</c></summary>
    public int GoldDrop { get; set; } = 100;

    /// <summary>The rate of the amount of each pile of yang a kill drops, in percent (100 = x1): the pile in <c>DropProvider.CalculateGoldDrops</c></summary>
    public int GoldAmount { get; set; } = 100;

    /// <summary>A value times a rate in percent; in long, so a big rate cannot wrap around, and never below 0</summary>
    public static long Scale(long value, int rate) => Math.Max(0, value) * Math.Clamp(rate, 0, MaxRate) / 100;

    /// <summary>The experience rate in percent for a character of this level</summary>
    public int ExpRateFor(uint level)
    {
        var rate = 100;
        var from = -1L;
        foreach (var band in Exp)
        {
            if (band.From <= level && band.From > from) (rate, from) = (band.Rate, band.From);
        }

        return rate;
    }

    /// <summary>Experience of a kill after the rate; in long, so a big rate cannot wrap around</summary>
    public int ScaleExp(int exp, uint level) => (int)Math.Clamp(exp * (long)ExpRateFor(level) / 100, int.MinValue, int.MaxValue);

    /// <summary>Startup check: no negative rate or level</summary>
    public bool IsValid => Item is >= 0 and <= MaxRate && GoldDrop is >= 0 and <= MaxRate && GoldAmount is >= 0 and <= MaxRate &&
                           Exp.All(b => b.From >= 0 && b.Rate is >= 0 and <= MaxRate) &&
                           (PartyBonus.Count == 0 || PartyBonus.Count == PartyData.MaxMembers - 1) &&
                           PartyBonus.All(b => b is >= 0 and <= MaxPartyBonus) &&
                           PartyTakePartSeconds is >= 0 and <= 3600 && PartyBlessingMaxSeconds is >= 0 and <= 3600 &&
                           PartyTimeBonusMinutes is >= 0 and <= 10_080 && PartyTimeBonusPercent is >= 0 and <= MaxPartyBonus;

    /// <summary>The most a bonus of the list may be, in percent</summary>
    public const int MaxPartyBonus = 1000;

    public const int MaxRate = 100_000;
}

/// <summary>The rate in percent from this level on</summary>
public class ExpRateBand
{
    public int From { get; set; }

    public int Rate { get; set; } = 100;
}

/// <summary>The share a death takes from this level on</summary>
public class DeathBand
{
    public DeathBand()
    {
    }

    public DeathBand(int from, int percent)
    {
        From = from;
        Percent = percent;
    }

    public int From { get; set; }

    public int Percent { get; set; }
}

/// <summary>The loss of experience at a death by a monster, when the character restarts on the spot</summary>
public class DeathOptions
{
    /// <summary>False: a death never takes experience</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>One death in this many takes experience (3: one in three)</summary>
    public int OneIn { get; set; } = 3;

    /// <summary>
    /// A share in percent that is the same at every level. 0 (the default): the share comes from <see cref="Bands"/>, by level
    /// </summary>
    public int SharePercent { get; set; }

    /// <summary>
    /// The share of the experience the next level needs that is lost, in percent, from each level on. Empty: the classic bands
    /// (<see cref="ClassicBands"/>). Used when <see cref="SharePercent"/> is 0
    /// </summary>
    // Empty by default, and the classic bands are used when it is empty: the configuration binder adds to a list that already has items, so
    // a default list would be mixed with the operator's own. What the operator writes replaces them.
    public IReadOnlyList<DeathBand> Bands { get; set; } = [];

    /// <summary>The classic bands: 4 % from level 10, 3 % from 28, 2 % from 45, 1 % from 63</summary>
    public static readonly IReadOnlyList<DeathBand> ClassicBands = [new(10, 4), new(28, 3), new(45, 2), new(63, 1)];

    /// <summary>The share that a death takes at <paramref name="level"/>, in percent</summary>
    public int ShareAt(int level)
    {
        if (SharePercent > 0) return SharePercent;
        var share = 0;
        var from = -1;
        foreach (var band in Bands.Count == 0 ? ClassicBands : Bands)
        {
            if (band.From <= level && band.From > from) (from, share) = (band.From, band.Percent);
        }

        return share;
    }

    /// <summary>Nothing is lost below this level</summary>
    public int MinLevel { get; set; } = 10;

    /// <summary>
    /// The vnums of the items that halve the experience a death takes while worn in one of the two special places (the unique slots). Not used
    /// up by a death. Empty (the default): the Goddess Tear (<see cref="ClassicHalfLossItems"/>); a list here replaces it. The half is taken after
    /// the cap, so what the death text says is what is lost
    /// </summary>
    // Empty by default: the configuration binder adds to a list that already has items.
    public IReadOnlyList<uint> HalfLossItems { get; set; } = [];

    /// <summary>The Goddess Tear (public wiki: a death by a monster takes half while it is worn)</summary>
    public static readonly IReadOnlyList<uint> ClassicHalfLossItems = [70012];

    /// <summary>
    /// One of <see cref="HalfLossItems"/> is worn, as <paramref name="isWorn"/> says; with that list empty, one of the classic list unless
    /// <paramref name="classic"/> is off (<see cref="SpecialItemsOptions.ClassicItems"/>)
    /// </summary>
    public bool Halves(Func<uint, bool> isWorn, bool classic = true)
    {
        ArgumentNullException.ThrowIfNull(isWorn);
        foreach (var vnum in HalfLossItems.Count > 0 || !classic ? HalfLossItems : ClassicHalfLossItems)
        {
            if (isWorn(vnum)) return true;
        }

        return false;
    }

    /// <summary>The most one death takes, before the rate: it is multiplied by the experience rate of the level (<c>Game:Rates:Exp</c>) so that it costs the same time</summary>
    public long CapBase { get; set; } = 800_000;

    /// <summary>The items lost at death with a negative rank</summary>
    public DeathItemsOptions Items { get; set; } = new();

    public bool IsValid => HalfLossItems is not null && HalfLossItems.Count <= 100 && HalfLossItems.All(v => v != 0) && OneIn is >= 1 and <= 1000 && SharePercent is >= 0 and <= 100 && MinLevel is >= 1 and <= 250 && CapBase is >= 0 and <= 1_000_000_000 &&
                           Bands is not null && Bands.All(b => b.From is >= 1 and <= 250 && b.Percent is >= 0 and <= 100);

    public const string Error = "Game:Death: OneIn goes from 1 to 1000, SharePercent from 0 to 100, MinLevel from 1 to 250 and CapBase from 0 to 1000000000; HalfLossItems has up to 100 vnums, none 0; each of Bands has a From from 1 to 250 and a Percent from 0 to 100";

    /// <summary>What a death takes of a character with <paramref name="current"/> experience of a level that needs <paramref name="needed"/>, at a rate in percent. Never more than it has</summary>
    public uint Lost(uint needed, uint current, int ratePercent, int dungeonPercent = 100, int level = 0)
    {
        var share = (long)needed * ShareAt(level) / 100 * Math.Clamp(dungeonPercent, 0, 100) / 100;
        var cap = RatesOptions.Scale(CapBase, ratePercent);
        return (uint)Math.Min(Math.Min(share, cap), current);
    }
}

/// <summary>What a death takes of the bag and of what is worn when the rank is negative (<c>Game:Death:Items</c>, docs/design/combat/pvp-modes.md)</summary>
public class DeathItemsOptions
{
    /// <summary>False: a death never takes items</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Nothing is lost below this level</summary>
    public int MinLevel { get; set; } = 50;

    /// <summary>The chances and the limits by the rank. Empty: those of the public wiki (<see cref="WikiBands"/>); what the operator writes replaces them</summary>
    // Empty by default: the configuration binder adds to a list that already has items.
    public IReadOnlyList<DeathItemsBand> Bands { get; set; } = [];

    /// <summary>The four negative ranks (https://en-wiki.metin2.gameforge.com/index.php/Rank)</summary>
    public static readonly IReadOnlyList<DeathItemsBand> WikiBands = [new(-1, 20, 5, 5, 1), new(-4000, 40, 10, 10, 2), new(-8000, 60, 20, 30, 3), new(-12000, 80, 40, 40, 4)];

    /// <summary>
    /// The vnums of the items that, worn, are what falls in place of everything else. Empty (the default): Lucy's Ring
    /// (<see cref="ClassicGuardItems"/>); a list here replaces it
    /// </summary>
    public IReadOnlyList<uint> GuardItems { get; set; } = [];

    /// <summary>Lucy's Ring (public wiki: he loses the ring instead of the items)</summary>
    public static readonly IReadOnlyList<uint> ClassicGuardItems = [70049];

    /// <summary>The list in use: the operator's, or the classic one unless <paramref name="classic"/> is off (<see cref="SpecialItemsOptions.ClassicItems"/>)</summary>
    public IReadOnlyList<uint> GuardItemsInUse(bool classic = true) => GuardItems.Count > 0 || !classic ? GuardItems : ClassicGuardItems;

    /// <summary>The band of a rank, in the points the client shows: the lowest one it reaches. Null: nothing is lost</summary>
    public DeathItemsBand? BandAt(int points)
    {
        DeathItemsBand? found = null;
        foreach (var band in Bands.Count == 0 ? WikiBands : Bands)
        {
            if (points <= band.AtOrBelow && (found is null || band.AtOrBelow < found.AtOrBelow)) found = band;
        }

        return found;
    }

    public bool IsValid => MinLevel is >= 1 and <= 250 && GuardItems is not null && GuardItems.Count <= 100 && GuardItems.All(v => v != 0) &&
                           Bands is not null && Bands.Count <= 20 && Bands.All(b => b is { AtOrBelow: >= -20_000 and <= -1, BagPercent: >= 0 and <= 100, WornPercent: >= 0 and <= 100, BagItems: >= 0 and <= 200, WornItems: >= 0 and <= 30 });

    public const string Error = "Game:Death:Items: MinLevel goes from 1 to 250; GuardItems has up to 100 vnums, none 0; Bands has up to 20 entries, each with AtOrBelow from -20000 to -1, BagPercent and WornPercent from 0 to 100, BagItems from 0 to 200 and WornItems from 0 to 30";
}

/// <summary>What a death takes of a rank</summary>
/// <param name="AtOrBelow">The rank points, as the client shows them, from which down the band counts</param>
/// <param name="BagPercent">The chance that items of the bag fall</param>
/// <param name="BagItems">At most this many (1 to this many are drawn)</param>
/// <param name="WornPercent">The chance that worn items fall</param>
/// <param name="WornItems">At most this many (1 to this many are drawn)</param>
public sealed record DeathItemsBand(int AtOrBelow, double BagPercent, int BagItems, double WornPercent, int WornItems);

/// <summary>The wait after a death before a player may restart (the original's numbers); a copy or a war may decide its own</summary>
public class RestartOptions
{
    /// <summary>Seconds after the death before "restart here"</summary>
    public int HereSeconds { get; set; } = 10;

    /// <summary>Seconds after the death before "restart in town"</summary>
    public int TownSeconds { get; set; } = 7;

    /// <summary>
    /// Seconds after "restart here" during which no monster takes the player as its target, as the original: players may still hit him,
    /// and his own hit or skill ends it. 0 turns it off. Never saved
    /// </summary>
    public int ProtectSeconds { get; set; } = 5;

    /// <summary>
    /// Seconds after a death in which a player who has not chosen is restarted in town by himself (the same path as the choice). 0 turns it off.
    /// Only for the standard rule: a dungeon, an arena match and a guild war that killed him have their own
    /// </summary>
    public int AutoTownSeconds { get; set; } = 180;

    /// <summary>
    /// Seconds after a character enters the game during which no monster takes him as its target; his own hit or skill ends it
    /// (the classic game: 5). 0 turns it off. Never saved
    /// </summary>
    public int EntryProtectSeconds { get; set; } = 5;
}

/// <summary>Who gets the <c>AttackBroadcast</c> (0xDC), a packet the original client has no struct for (docs/project/reference-client-validation.md, S2-36)</summary>
public enum AttackBroadcastMode
{
    /// <summary>Every player in view, as before: an original client closes on it</summary>
    All,

    /// <summary>Only a connection that showed it knows the packets of this server: it sent one of the headers 0xE0 to 0xEF</summary>
    NewerClients,

    /// <summary>Nobody</summary>
    Off,
}

public class BattleOptions
{
    /// <summary>Who a monster fights when several hit it (<see cref="AggroOptions"/>). Read at start.</summary>
    public AggroOptions Aggro { get; set; } = new();

    /// <summary>
    /// Who is sent the <c>AttackBroadcast</c> (0xDC). <see cref="AttackBroadcastMode.All"/> until a capture of the original client decides (S2-36).
    /// </summary>
    public AttackBroadcastMode AttackBroadcast { get; set; } = AttackBroadcastMode.All;

    /// <summary>
    /// Monsters recover life by their data (<c>RegenDelay</c> seconds, <c>RegenPercentage</c> of the life) once they were not hit, nor
    /// hit anyone, for <see cref="MonsterRegenIdleSeconds"/>. Off: nothing recovers, as before. Read at start.
    /// </summary>
    public bool MonsterRegen { get; set; }

    /// <summary>Seconds without a hit from either side after which a hurt monster is out of combat and recovers (see <see cref="MonsterRegen"/>)</summary>
    public int MonsterRegenIdleSeconds { get; set; } = 10;

    /// <summary>
    /// Whether metin stones recover too. The data gives them a little (1 to 2 %), but they are broken in shifts by many groups, so
    /// off by default: the damage on a stone stays until it breaks.
    /// </summary>
    public bool MonsterRegenStones { get; set; }

    /// <summary>
    /// Percent of a monster's hit on a player, before the element resistance (the original's <c>mob_dam</c> event
    /// flag, the monster damage rate of the attack bonus: 100 unless an event changes it). A change to the configuration applies at
    /// once; a reload with an invalid value is refused with a warning and the previous value stays
    /// (<see cref="BattleSettings"/>).
    /// </summary>
    public int MobDamageRate { get; set; } = 100;

    /// <summary>
    /// Percent more damage a player takes from plain hits and arrows while Berserk is on, at skill power factor 1; the factor of the skill's level
    /// scales it (25: 1, 12, 20 and 31 % at level 1, M1, G1 and P). 0 turns it off
    /// </summary>
    public int BerserkDamageTakenPercent { get; set; } = 25;

    /// <summary>
    /// Fear: percent less damage of plain hits and arrows on its holder, and percent of the arrows that miss him, at skill power factor 1; the
    /// factor of the skill's level scales it, to at most 90. 0 turns off all that Fear does here, also that aggressive monsters do not start on him
    /// </summary>
    public int FearPercent { get; set; } = 30;

    /// <summary>
    /// A monster hits at the pace of its own attack motion: the motion's length × 100 / its mob_proto attack speed,
    /// the time the client takes to play it. False: every monster hits every 2 s, as before. Monsters without a usable
    /// attack motion hit every 2 s either way. A change applies from each monster's next hit.
    /// </summary>
    public bool MobAttackSpeed { get; set; } = true;

    /// <summary>
    /// The classic's pace of the monsters: the wait between two blows is the longer of this many milliseconds scaled by the table's attack speed
    /// (at 100 or more <c>this x 100 / speed</c>, under 100 <c>this x (200 - speed) / 100</c>) and the length of the attack motion, which the speed does not scale. The
    /// motion alone let the monsters hit about 1.4 times as often as the classic. 0: only the motion at the speed, as before. Monsters' skills keep their own
    /// times. A change applies from each monster's next blow; the wait stays between 0.25 and 5 s
    /// </summary>
    public int MinAttackIntervalMs { get; set; } = 2000;

    /// <summary>
    /// How much of an item's HP_REGEN and SP_REGEN bonus counts, in percent: at 100 an item of 30 % makes each natural regeneration step 30 % bigger. The public
    /// sources give the bonus values, not the way it is counted: this is the server's own choice. Applies from a player's next login
    /// </summary>
    public int RegenBonusScalePercent { get; set; } = 100;

    /// <summary>
    /// How many times the experience of a kill a lucky one gives, for a player whose items give EXP_DOUBLE_BONUS (its value is the chance in percent). 2 is
    /// "double", the name of the bonus; the public sources say it is a chance to double, and no more. The server's own reading. Applies from a player's next login
    /// </summary>
    public int ExpDoubleFactor { get; set; } = 2;

    /// <summary>The longest knockback of a player the server takes from a client's claim, in game units: the end is the server's own march along the free ground, never farther than this or than the claim; a longer claim is cut (debug log). Read at start</summary>
    public int MaxKnockbackUnits { get; set; } = 1000;

    /// <summary>The same for a monster as the victim (game units). Read at start</summary>
    public int MaxKnockbackMonsterUnits { get; set; } = 1300;

    /// <summary>
    /// Highest element apply (the attack bonus against an element, applies 94 to 99, and the six element resistances) an item proto may
    /// have; above it the start logs a warning for the proto (docs/design/client/client-systems.md, section 1, risks).
    /// The original's protos go up to 10 and the dragon stones give 10.
    /// </summary>
    public int ElementApplyCap { get; set; } = 20;

    /// <summary>
    /// S2-04: refused attacks far out of reach (past <see cref="AttackAbuseMargin"/>) that close the connection, on
    /// the movement's abuse counter: each is worth 1/this of what closes it, and the counter loses a correction's
    /// worth every 10 s.
    /// </summary>
    public int RefusedAttacksToKick { get; set; } = 10;

    /// <summary>
    /// S2-04: how far past the reach of a normal hit a refused hit starts to count as abuse. Closer, it is only
    /// dropped, as the original drops a hit on a far victim: a target that ran off while the client lags lands there.
    /// </summary>
    public int AttackAbuseMargin { get; set; } = 500;

    /// <summary>
    /// Mana burn (the item bonus): when it fires, the percent of the damage the hit does that is taken from the victim's SP (a player; a monster has none).
    /// Our own choice: no public source gives the amount. Cannot be negative
    /// </summary>
    public int ManaBurnPercent { get; set; } = 100;

    /// <summary>
    /// Percent of the monster table's chances (slow, poison, stun, critical, piercing, SP drain) a monster's plain hit has: at 100 the value of the table is
    /// the percent of the hits. Our own reading, no public source says how the values count. 0: monsters leave nothing. Between 0 and 1000. Read at start
    /// </summary>
    public int MonsterEffectChancePercent { get; set; } = 100;

    /// <summary>
    /// The most helpers a monster with a summon number calls in one fight (docs/design/monsters/monster-helpers.md); only the first 3 for each life of the caller give experience, yang and items.
    /// Our own protection against farming. 0: none is called. Cannot be negative. Read at start
    /// </summary>
    public int MonsterHelpersPerFight { get; set; } = 10;

    /// <summary>
    /// Above 0, the plain hit of a monster with SP drain also takes this percent of its damage from the player's SP, with the chance of the table, as the
    /// mana burn bonus does. Our own addition, off by default: in the classic game the drain is only what hitting the monster costs, which is always on.
    /// Cannot be negative. Read at start
    /// </summary>
    public int MonsterSpDrainPercent { get; set; }

    /// <summary>
    /// Seconds after a monster's stun on a player ends in which no monster (its hits or its skills) stuns him again, so a pack cannot hold him for good. Our own
    /// improvement over the classic game, our choice. 0: off. Between 0 and 60. Read at start
    /// </summary>
    public int MonsterStunRestSeconds { get; set; } = 3;

    /// <summary>
    /// Life and spirit steal (the item bonuses) work on one plain hit or shot in this many, each of the two on its own draw; the bonus is the share of the damage taken
    /// (not the chance). 10 is the classic's number; 1 steals on every hit. Read at login. Cannot be under 1
    /// </summary>
    public int StealOneIn { get; set; } = 10;

    /// <summary>
    /// What a skill that gives life or spirit back on a plain hit (Enchanted Blade) does is a rule of its own: it works on this percent of the plain hits, the skill's percent of the damage
    /// (of the victim's life, for spirit) comes to the player, and the victim loses nothing extra. 80 is the classic's number; 100 works on every hit. From 0 to 100, read at login
    /// </summary>
    public int SkillStealChance { get; set; } = 80;

    /// <summary>
    /// Life and spirit recovery on a kill (the item bonuses): when the bonus fires, the percent of the maximum given back. Our own choice: no public source
    /// gives the amount. Cannot be negative
    /// </summary>
    public int KillRecoverPercent { get; set; } = 10;

    /// <summary>
    /// Spirit recovery when hit (the item bonus): the SP given back when it fires. Our own choice: no public source gives the amount. Cannot be negative
    /// </summary>
    public int HitSpRecover { get; set; } = 5;

    /// <summary>
    /// The reflect bonuses (melee and curse): when one fires, this percent of the damage of the hit goes back to the attacker. Our own choice: the public
    /// description gives the chance and not the amount
    /// </summary>
    public int ReflectPercent { get; set; } = 100;

    /// <summary>
    /// S2-04: hits refused as too fast (the original's attack speed check) that close the connection, on the movement's
    /// abuse counter: each is worth 1/this of what closes it. 50, as the original's limit (50 in a
    /// minute); here the counter loses a correction's worth every 10 s instead of starting over every minute.
    /// 0: never closes it, only logs a warning every 50 such hits, as the original's European locales.
    /// </summary>
    public int FastAttacksToKick { get; set; } = 50;

    /// <summary>
    /// The budget of swings over all the plain hits and shots of a player (skills have their own): what it holds, in swings. A swing is paid when the client
    /// opens it with its blow's move; it is filled by one for each honest interval (the average of the first three blows at the server's attack
    /// speed) with <see cref="HitBudgetMarginPercent"/> on top. A hit with no swing left is dropped and counts on the same score
    /// (<see cref="FastAttacksToKick"/>). 0: no budget, no pace at all. 5 lets a line that stalls for 1.4 seconds
    /// deliver at the highest attack speed
    /// </summary>
    public int HitBudgetSwings { get; set; } = 5;

    /// <summary>How much faster than the honest rate the budget fills, in percent: 15 leaves room for the timing of a real line</summary>
    public int HitBudgetMarginPercent { get; set; } = 15;
}

/// <summary>S2-10: the chat flood limits of each player</summary>
/// <summary>
/// A monster's weight for each one who fights it, apart from the damage that shares the drops and the experience. A hit
/// adds its damage times the factor of its kind; what the target does counts <see cref="TargetFactor"/> times more.
/// After a target is set nobody takes the monster for <see cref="HoldMs"/>; then another takes it when his weight goes
/// over the highest any of this fight has reached. While the monster goes after its target, the target's weight falls.
/// </summary>
public class AggroOptions
{
    /// <summary>A plain hit with a bow</summary>
    public double RangedHitFactor { get; set; } = 1.2;

    /// <summary>Magic, from a skill or a spell</summary>
    public double MagicFactor { get; set; } = 1.2;

    /// <summary>A skill at a distance</summary>
    public double RangedSkillFactor { get; set; } = 1.5;

    /// <summary>What the present target adds, on top of its kind</summary>
    public double TargetFactor { get; set; } = 1.2;

    /// <summary>Milliseconds after a target is set (the same one too) in which nobody takes the monster</summary>
    public int HoldMs { get; set; } = 3000;

    /// <summary>
    /// Milliseconds between two steps of a chase (the monster moving after its target), counted on the clock whatever
    /// the tick rate: 25 a second. Standing and fighting, nothing falls
    /// </summary>
    public int StepMs { get; set; } = 40;

    /// <summary>At each step the target's weight falls by its level divided by this, plus <see cref="DecayFlat"/></summary>
    public int DecayLevelDivisor { get; set; } = 3;

    /// <summary>See <see cref="DecayLevelDivisor"/></summary>
    public int DecayFlat { get; set; } = 1;

    /// <summary>How near another must be to take a target whose weight fell under his</summary>
    public int SwitchRange { get; set; } = 5000;

    /// <summary>
    /// How far, in units (100 a cell), a monster that has no target strolls from the place where it was put: its steps keep inside this circle, and one that is
    /// outside it (it was led away) walks back in. 0: no limit (each step starts from where it stands, and in time it drifts away). Not for a monster that
    /// was led away by a fight: that one goes home as before
    /// </summary>
    public int WanderRadius { get; set; } = 1500;

    /// <summary>Of a hit on a group's leader, the others get the weight divided by this</summary>
    public int LeaderShareDivisor { get; set; } = 2;

    /// <summary>Of a hit on another of a group, the others get the weight divided by this</summary>
    public int MemberShareDivisor { get; set; } = 3;

    internal bool IsValid => Positive(RangedHitFactor) && Positive(MagicFactor) && Positive(RangedSkillFactor) &&
                             Positive(TargetFactor) && HoldMs >= 0 && StepMs > 0 && DecayLevelDivisor > 0 && DecayFlat >= 0 && SwitchRange >= 0 &&
                             LeaderShareDivisor > 0 && MemberShareDivisor > 0 && WanderRadius is >= 0 and <= 100_000;

    private static bool Positive(double factor) => double.IsFinite(factor) && factor > 0;

    /// <summary>A copy of the numbers for a monster, so that a later change of this object cannot reach the tick; the defaults if they are not valid</summary>
    internal AggroOptions Snapshot() => IsValid ? (AggroOptions)MemberwiseClone() : new AggroOptions();
}

public class NameChangeOptions
{
    public const int MaxDays = 3650;

    /// <summary>The item that marks a character for a new name. 0: none</summary>
    public uint Item { get; set; } = 71055;

    /// <summary>Days before a character can change its name again with the item, and for which the old name stays reserved</summary>
    public int Days { get; set; } = 15;
}

public class ChatOptions
{
    /// <summary>
    /// The classic rule of the kingdoms' languages: an ordinary line or a whisper from another kingdom is read only as far as the reader knows that
    /// language (docs/design/social/kingdom-languages.md). false: every line is read by everybody
    /// </summary>
    public bool KingdomLanguages { get; set; } = true;

    /// <summary>
    /// The chat line (normal or shout) that makes this many in <see cref="WindowSeconds"/> is a flood:
    /// it and the next ones in the window are dropped, and <see cref="FloodAction"/> says what else happens. The
    /// original's chat flood counter: 10 in 5 s, so 9 pass. Commands do not count, as there (they have <see cref="CommandsPerWindow"/>). 0: no limit
    /// </summary>
    public int FloodLinesPerWindow { get; set; } = 10;

    /// <summary>The window of <see cref="FloodLinesPerWindow"/>, in seconds (the original's 5)</summary>
    public int WindowSeconds { get; set; } = 5;

    public ChatFloodAction FloodAction { get; set; } = ChatFloodAction.Disconnect;

    /// <summary>
    /// Chat commands a player may send in <see cref="WindowSeconds"/>; the ones past it are dropped silently and
    /// count as <see cref="DroppedMessagesToKick"/> says. The client sends some in bursts (the status buttons, one
    /// "/stat_val" per click; the skill "+" buttons; the cube's "/cube r_info" pages), so the default leaves room
    /// for those: 50 in 5 s. Players in a permission group (GMs) have no limit. 0: no limit
    /// </summary>
    public int CommandsPerWindow { get; set; } = 50;

    /// <summary>
    /// With <see cref="ChatFloodAction.Drop"/>: the dropped lines count on the movement's abuse counter (S2-04),
    /// each worth 1/this of what closes the connection, and the counter loses a correction's worth every 10 s. A
    /// flood that goes on (a bot) closes it; a few seconds of one, a player holding Enter, does not.
    /// </summary>
    public int DroppedMessagesToKick { get; set; } = 100;

    /// <summary>Seconds between two shouts of a player, the original's 15; one sooner is dropped, as there, with a text. 0: none</summary>
    public int ShoutCooldownSeconds { get; set; } = 15;

    /// <summary>The most chat lines (shouts and guild lines together) a process takes from the others each second, and the most whispers, counted apart; over it they are dropped. 0: no limit</summary>
    public int RemoteLinesPerSecond { get; set; } = 200;

    /// <summary>Level a player needs to shout, the original's 15 (3 without a locale); below, its message. 0: any</summary>
    public int ShoutMinLevel { get; set; } = 15;

    /// <summary>
    /// Whispers a player sends in a burst, each less than <see cref="WhisperBurstSeconds"/> after the one before;
    /// the next is a flood and <see cref="WhisperFloodAction"/> says what happens. The original's PMCounter: 4
    /// pass, the 5th closes. A whisper to oneself does not count, as there. 0: no limit
    /// </summary>
    public int WhispersPerBurst { get; set; } = 4;

    /// <summary>The gap after a whisper that ends the burst of <see cref="WhispersPerBurst"/> (the original's 1 s)</summary>
    public int WhisperBurstSeconds { get; set; } = 1;

    /// <summary>What a whisper flood does: as <see cref="FloodAction"/>, with its own counter</summary>
    public ChatFloodAction WhisperFloodAction { get; set; } = ChatFloodAction.Disconnect;
}

/// <summary>S2-10: what a chat flood does besides dropping the line</summary>
public enum ChatFloodAction
{
    /// <summary>Closes the connection at the first flooding line, as the original</summary>
    Disconnect,

    /// <summary>
    /// Only drops the lines and counts them as abuse (<see cref="ChatOptions.DroppedMessagesToKick"/>): an
    /// alternative that does not throw out a player who types too fast
    /// </summary>
    Drop,
}

public class GuildOptions
{
    /// <summary>
    /// Days a player cannot join or create a guild after leaving one (the original's withdraw delay)
    /// </summary>
    public int WithdrawDelayDays { get; set; } = 1;

    /// <summary>
    /// Days a player cannot join or create a guild after disbanding one (the original's disband delay)
    /// </summary>
    public int DisbandDelayDays { get; set; } = 1;

    /// <summary>The most yang a guild keeps: a deposit that would pass it is refused whole (docs/design/guilds/guild-land.md)</summary>
    public uint MaxMoney { get; set; } = 2_000_000_000;

    /// <summary>When what was taken from a guild in 24 hours reaches this, the staff are told once and it is logged; nothing is stopped. 0: never</summary>
    public uint MoneyWarningYang { get; set; } = 100_000_000;

    /// <summary>Lowest level that can found a guild (original: 40)</summary>
    public byte CreateMinLevel { get; set; } = 40;

    /// <summary>Yang the founder pays to the guild manager (original: 200000)</summary>
    public uint CreateFee { get; set; } = 200_000;

    /// <summary>
    /// The NPCs that found and disband guilds: the guard on the square of each kingdom's village, as in the original
    /// </summary>
    public IReadOnlyList<uint> ManagerNpcs { get; set; } = [11000, 11002, 11004];

    /// <summary>Seconds the client's name window may stay open: an answer after that is ignored</summary>
    public int NameWindowSeconds { get; set; } = 120;

    /// <summary>Members a guild needs to declare, accept and start a war (the original's number)</summary>
    public int WarMinMembers { get; set; } = 8;

    /// <summary>Seconds a war runs (the original's number is 30 minutes)</summary>
    public int WarSeconds { get; set; } = 1800;

    /// <summary>Seconds between the accept and the start of a war, so both guilds can gather</summary>
    public int WarStartSeconds { get; set; } = 60;

    /// <summary>Wars on maps of their own (docs/design/guilds/guild-war-maps.md); each kind also needs its map. With several machines their clocks must
    /// agree: a difference near 10 minutes would end a healthy war as a draw</summary>
    public bool WarMapsEnabled { get; set; } = true;

    /// <summary>The map of the arena war (war type 1); empty: there are no arena wars</summary>
    public string WarArenaMap { get; set; } = "";

    /// <summary>The map of the flag war (war type 2); empty: there are no flag wars</summary>
    public string WarFlagMap { get; set; } = "";

    /// <summary>Flags brought home that win the flag war</summary>
    public int WarFlagScore { get; set; } = 10;

    /// <summary>Seconds from the accept of a war on a map of its own to the copy of the map; the war starts <see cref="WarStartSeconds"/> after that</summary>
    public int WarMapReadySeconds { get; set; } = 180;

    /// <summary>Points that win the arena war (no war is won by score in its first 30 seconds)</summary>
    public int WarArenaKills { get; set; } = 100;

    /// <summary>Hours after which a war on a map of its own ends by its score, whatever else (a safety stop)</summary>
    public int WarMapStopHours { get; set; } = 48;

    /// <summary>Copies of war maps at once; a war that gets none is cancelled</summary>
    public int WarMapMaxCopies { get; set; } = 16;

    /// <summary>The Battle Bailiffs: who offers to watch a war (the realm's data puts them in the towns)</summary>
    public IReadOnlyList<uint> WarWatchNpcs { get; set; } = [11001, 11003, 11005];

    /// <summary>Watchers on the copy of one war at most; 0: nobody watches</summary>
    public int WarMaxWatchers { get; set; } = 100;

    /// <summary>Minutes a declaration waits for the answer before it runs out</summary>
    public int DeclarationMinutes { get; set; } = 5;

    /// <summary>Minutes before the same two guilds can declare again after a refusal, a run-out or the end of a war</summary>
    public int DeclareCooldownMinutes { get; set; } = 10;

    /// <summary>Ladder points of a new guild</summary>
    public int LadderStart { get; set; } = 1000;

    /// <summary>Hours in which a repeat war of the same two guilds gives the winner half the ladder gain</summary>
    public int LadderRepeatHours { get; set; } = 12;

    /// <summary>Kills of different victims the winning guild needs in a war for the ladder to move (the war is won either way)</summary>
    public int LadderMinKills { get; set; } = 5;

    /// <summary>Minutes in which a victim killed again by the same guild gives half the points the second time and none after</summary>
    public int RepeatKillMinutes { get; set; } = 5;

    /// <summary>A player killed by an enemy guild in a war may restart where it died. True: as anywhere else</summary>
    public bool WarRestartHere { get; set; } = true;

    /// <summary>Seconds after a war death before either restart; 0: the usual waits (<c>Game:Restart</c>)</summary>
    public int WarRestartSeconds { get; set; }

    /// <summary>
    /// A player killed by an enemy guild in a war who restarts where it died comes back with the whole life and SP (the owner's
    /// rule); the town keeps the usual restart. False: the usual restart in both
    /// </summary>
    public bool WarRestartFull { get; set; } = true;

    /// <summary>
    /// Seconds each guild skill lasts, in the order Blood, Benediction, Holy Armour, Acceleration, Wrath, Casting Aid (six numbers),
    /// (no public source: our choice of default). The party role that lengthens good effects adds its seconds, counted from the caster
    /// </summary>
    public IReadOnlyList<int> SkillSeconds { get; set; } = [300, 300, 180, 180, 180, 180];

    /// <summary>Seconds before the guild can cast the same skill again (for the whole guild, all channels), same order</summary>
    public IReadOnlyList<int> SkillWaitSeconds { get; set; } = [600, 600, 480, 480, 480, 480];

    /// <summary>Guilds that can ask one guild for a war at the same time</summary>
    public int WarMaxAsked { get; set; } = 3;

    /// <summary>Seconds a player waits between two <c>/war</c> or <c>/nowar</c> commands</summary>
    public int WarCommandSeconds { get; set; } = 3;

    /// <summary>Seconds a player waits between two leave, expel or rank commands of the guild window</summary>
    public int MembershipCommandSeconds { get; set; } = 2;

    /// <summary>Seconds a player waits between two requests about the guild skills (raise, cast, refill), whether they were granted or refused: each reads the database</summary>
    public int SkillCommandSeconds { get; set; } = 1;

    /// <summary>Seconds a player waits between two donations of experience to the guild: each reads and writes the database</summary>
    public int DonationCommandSeconds { get; set; } = 1;
}

public class DropOptions
{
    /// <summary>
    /// Seconds only the killer (or their party) can pick up a monster drop. The original uses 10, raised to 30 in
    /// its Europe locales; 30 is this project's choice.
    /// </summary>
    public int OwnershipSeconds { get; set; } = 30;

    /// <summary>
    /// Off by default. On: a monster whose experience is 0 gives nothing (no drops from the tables, no yang, no alignment), as the classic game.
    /// Quest items and dungeon copies keep their own rules. The start says how many monsters with drops of their own have no experience.
    /// </summary>
    public bool NothingWithoutExperience { get; set; }

    /// <summary>
    /// On (the default): the rank of the biggest damager adds to the chance of the items of a kill, +1, +2, +3 or +5 % for the four positive
    /// ranks (<see cref="AlignmentRules.DropBonusPercent"/>); nothing for the neutral and the negative ones. Off: the rank changes no drop
    /// </summary>
    public bool RankBonus { get; set; } = true;

    /// <summary>
    /// Contains the delta chances for normal and boss monsters
    /// <remarks>Delta chance is applied in auxiliary item drop calculations in basis of the monster level that got killed.
    /// Check <see cref="Pallasite.Game.Services.DropProvider"/> for implementation details</remarks>
    /// </summary>
    public DeltaChances Delta { get; set; } = new DeltaChances();

    /// <summary>What a server that sets no <see cref="MetinStones"/> has</summary>
    public static readonly IReadOnlyList<MetinStoneDrop> OriginalMetinStones =
    [
        new(8005, 60, [30, 30, 30, 9, 1]), // metin of battle
        new(8006, 60, [28, 29, 31, 11, 1]), // metin of greed
        new(8007, 60, [24, 29, 32, 13, 2]), // metin of black
        new(8008, 60, [22, 28, 33, 15, 2]), // metin of darkness
        new(8009, 60, [21, 27, 33, 17, 2]), // metin of jealousy
        new(8010, 60, [18, 26, 34, 20, 2]), // metin of soul
        new(8011, 60, [14, 26, 35, 22, 3]), // metin of shadow
        new(8012, 60, [10, 26, 37, 24, 3]), // metin of toughness
        new(8013, 60, [2, 26, 40, 29, 3]), // metin of devil
        new(8014, 60, [0, 26, 41, 30, 3]), // metin of fall
    ];

    /// <summary>What a server that sets no <see cref="SpiritStones"/> has</summary>
    public static readonly IReadOnlyList<uint> OriginalSpiritStones = [.. Enumerable.Range(28030, 14).Select(i => (uint)i)];

    /// <summary>
    /// Contains metin stone info regarding spirit stone chances and rank level chances (+0,+1,+2...)
    /// </summary>
    public IReadOnlyList<MetinStoneDrop> MetinStones { get; set; } = new List<MetinStoneDrop>();

    /// <summary>
    /// Contains the spirit stone ids (at +0) that are used in metin drops
    /// </summary>
    public IReadOnlyList<uint> SpiritStones { get; set; } = new List<uint>();
}

/// <summary>
/// Drop percentage by level difference, index <c>monster level + 15 - player level</c> clamped to 0..30
/// (the classic game's drop table by level difference, no public source). Empty means the classic tables; a configured table has 31 entries.
/// </summary>
public class DeltaChances
{
    /// <summary>Entries of a table: level differences from -15 to +15, as in the classic game</summary>
    public const int Size = 31;

    /// <summary>The classic table for bosses (no public source)</summary>
    public static readonly IReadOnlyList<uint> OriginalBoss =
    [
        1, 3, 5, 7, 15, 30, 60, 90, 91, 92, 93, 94, 95, 97, 99, // -15 .. -1
        100, // 0
        105, 110, 115, 120, 125, 130, 135, 140, 145, 150, 155, 160, 165, 170, 180, // +1 .. +15
    ];

    /// <summary>The table for the other monsters: the one of the experience of a kill too (<see cref="Pallasite.Core.Constants.ExperienceConstants.Table"/>)</summary>
    public static readonly IReadOnlyList<uint> OriginalNormal = Pallasite.Core.Constants.ExperienceConstants.Table;

    // Empty by default: a list set here would be appended to by the configuration binder instead of replaced
    public IReadOnlyList<uint> Boss { get; set; } = [];
    public IReadOnlyList<uint> Normal { get; set; } = [];

    public IReadOnlyList<uint> BossOrOriginal => Boss.Count > 0 ? Boss : OriginalBoss;
    public IReadOnlyList<uint> NormalOrOriginal => Normal.Count > 0 ? Normal : OriginalNormal;

    /// <summary>Startup check: a configured table must have one entry per level difference</summary>
    public bool IsValid => Boss.Count is 0 or Size && Normal.Count is 0 or Size;
}

public class SkillsOptions
{
    /// <summary>The seventh and eighth skills (docs/design/combat/ward-and-boost.md). Off by default</summary>
    public WardAndBoostOptions WardAndBoost { get; set; } = new();

    /// <summary>
    /// Skill book id that is used when creating a specific skill book for a skill
    /// </summary>
    public uint GenericSkillBookId { get; set; } = 50300;

    /// <summary>
    /// Identifier for iterating over skill book ids
    /// </summary>
    public uint SkillBookStartId { get; set; } = 50400;

    /// <summary>The first of the three books of the Leadership, in the order of the grades: to M1, M1 to G1, G1 to P</summary>
    public uint LeadershipBookStartId { get; set; } = 50301;

    /// <summary>The first of the three language books, in the order of the kingdoms: Shinsoo, Chunjo, Jinno (docs/design/social/kingdom-languages.md)</summary>
    public uint LanguageBookStartId { get; set; } = 50311;

    /// <summary>The first of the three books of the Combo; any of them teaches either level</summary>
    public uint ComboBookStartId { get; set; } = 50304;

    /// <summary>The Mining Guide, the only book of the Mining skill. 0: none</summary>
    public uint MiningGuideId { get; set; } = 50600;

    /// <summary>
    /// Consumed player experience when using a skill book
    /// </summary>
    public int SkillBookNeededExperience { get; set; } = 20000;

    /// <summary>
    /// Minimum delay to wait after using a skill book
    /// </summary>
    public int SkillBookDelayMin { get; set; } = 64800;

    /// <summary>
    /// Maximum delay to wait after using a skill book
    /// </summary>
    public int SkillBookDelayMax { get; set; } = 108000;

    /// <summary>
    /// How long after a skill is used its hits still count, in ms: a hit that comes later is refused (the original's
    /// check of too long a skill term). This is the window of a skill the realm's <c>skill_motions.csv</c> does not list, or of every
    /// skill when it has no such file, so it is generous: the longest motion is 2.8 s. 0 turns the window off.
    /// </summary>
    public int CastWindowMs { get; set; } = 3500;

    /// <summary>What the network may add to the time of the last hit of a skill before its hits are refused</summary>
    public int CastWindowMarginMs { get; set; } = 500;

    /// <summary>
    /// The extra targets one shot of a skill may add with AddFlyTargeting: a formula of the skill's power <c>k</c> (a skill number and its
    /// formula). A skill with none takes no extra target: only the arrow shower (47) and the horse's bow skill (140) have them.
    /// </summary>
    public Dictionary<byte, string> ExtraTargets { get; set; } = new()
    {
        [47] = "2 + floor(6 * k)", // arrow shower
        [140] = "5" // horse wild attack (bow)
    };

    /// <summary>The most loops the move packet of a skill may carry: a formula of <c>k</c> (a skill number and its formula), the packet's own 15 at most. A skill with none: no check</summary>
    public Dictionary<byte, string> MotionRepeats { get; set; } = new()
    {
        [46] = "2 + floor(6 * k)" // repetitive shot
    };

    /// <summary>
    /// The skills that end behind their victim (a skill number and the units past the victim): the server puts the player there once for each use
    /// and tells the clients, on ground the line to it allows. A skill not listed does not move its user. The settings are added to these: a skill is turned off by giving it 0 (<c>"32": 0</c>), an empty list turns nothing off.
    /// </summary>
    public Dictionary<byte, int> Leaps { get; set; } = new()
    {
        [32] = 100, // fast attack
        [36] = 100 // insidious poison
    };

    /// <summary>
    /// The hits one cast may land on the same target with attack packets (a skill number and its count); every other
    /// skill: one. The client sends a packet per hit of a skill with more.
    /// </summary>
    public Dictionary<byte, int> HitsPerTarget { get; set; } = new()
    {
        [1] = 3, // three-way cut
        [33] = 3, // rolling dagger
        [46] = 7, // repetitive shot
        [139] = 10, // horse escape
        [140] = 5 // horse wild attack (bow)
    };

    /// <summary>
    /// The hits one cast lands over all its victims when the table gives no <c>MaxHit</c> (0): never unlimited
    /// </summary>
    public int DefaultMaxHit { get; set; } = 12;

    /// <summary>The most different victims one cast may reach, whatever its budget</summary>
    public int MaxTargetsPerCast { get; set; } = 16;

    /// <summary>
    /// A skill's wait is saved with the player, to go on after a relog, when more than this many seconds are left
    /// (shorter ones are not worth a row)
    /// </summary>
    public int CooldownSaveSeconds { get; set; } = 5;

    /// <summary>Seconds between the hits of poison and fire</summary>
    public int StatusIntervalSeconds { get; set; } = 3;

    /// <summary>How many times poison hurts, and how many fire</summary>
    public int PoisonTicks { get; set; } = 10;

    public int FireTicks { get; set; } = 5;

    /// <summary>Poison per mille of the victim's maximum HP at each hit: a player, and a monster by rank (pawn to king)</summary>
    public int PoisonRatePlayer { get; set; } = 50;

    public IReadOnlyList<int> PoisonRateByRank { get; set; } = [80, 50, 40, 30, 25, 1];

    /// <summary>
    /// The chance in percent that poison takes on a victim of a higher level, by levels of difference (0 to 8 or more):
    /// the same level or lower always takes.
    /// </summary>
    public IReadOnlyList<int> PoisonLevelChance { get; set; } = [100, 90, 80, 70, 50, 30, 10, 5, 0];

    /// <summary>The movement speed points a slow takes away</summary>
    public int SlowPoints { get; set; } = 30;

    /// <summary>How many seconds the stun of a skill that sends its target flying lasts, on the target it was used on</summary>
    public int CrushStunSeconds { get; set; } = 4;

    /// <summary>
    /// How many seconds the stun and the slow of the item bonuses (stun and slow chance) last. Our own choice: the public description of the bonuses gives the
    /// chance and not the time
    /// </summary>
    public int BonusStunSeconds { get; set; } = 2;

    /// <summary>How many seconds the stun of the item bonuses lasts on a monster (the classic's number: a player stuns a monster for twice as long)</summary>
    public int BonusStunMonsterSeconds { get; set; } = 4;

    public int BonusSlowSeconds { get; set; } = 20;

    /// <summary>
    /// Milliseconds one pass of a looped motion takes (the double shot's arrows leave one pass apart, 175 ms in the client's motion): the window of such a skill
    /// is its row's time plus this for each arrow after the first, so the last arrow of the level lands and a single hit's window stays as short as before
    /// </summary>
    public int ShotPassMs { get; set; } = 175;

    /// <summary>
    /// The chain lightning: how many victims one use may strike, by skill level (the lowest level of each step and its
    /// count). Below the first step it strikes none. The wait between two victims and how far from the last one the
    /// next is looked for are the other two.
    /// </summary>
    public Dictionary<int, int> ChainLightningSteps { get; set; } = new()
    {
        [1] = 2,
        [9] = 3,
        [19] = 4,
        [24] = 5
    };

    public int ChainLightningDelayMs { get; set; } = 200;

    public int ChainLightningRange { get; set; } = 1000;

    /// <summary>
    /// The toggle that strikes on its own (the sura's Muyeong): the wait before its first strike and between strikes, in
    /// milliseconds, and how far from its user it looks for a victim, in units
    /// </summary>
    public int MuyeongFirstPulseMs { get; set; } = 1000;

    public int MuyeongPulseMs { get; set; } = 3000;

    public int MuyeongRange { get; set; } = 1000;

    /// <summary>How far a skill that throws its victim throws it, in units, and how many times as far a long one does</summary>
    public int CrushSlideLength { get; set; } = 200;

    public int CrushLongMultiplier { get; set; } = 2;

    /// <summary>The ambush from behind or the side, the dagger's addition and the angle that counts as behind</summary>
    public double AmbushBehindAdjust { get; set; } = 1.5;

    public double AmbushOtherAdjust { get; set; } = 1.0;

    public double AmbushDaggerAddition { get; set; } = 0.5;

    public int AmbushBehindAngle { get; set; } = 35;

    /// <summary>What a dagger multiplies the fast attack's damage by</summary>
    public double FastAttackDaggerAdjust { get; set; } = 1.35;
}

/// <summary>The seventh (ward) and eighth (boost) skills (docs/design/combat/ward-and-boost.md). Item numbers are the realm's: 0, the item does not exist</summary>
public class WardAndBoostOptions
{
    public bool Enabled { get; set; }

    /// <summary>The share of the warded skill's damage that a ward at P takes off, in percent (the official 30)</summary>
    public int WardMaxPercent { get; set; } = 30;

    /// <summary>What a boost at P adds to its skill's damage, in percent (the official 20)</summary>
    public int BoostMaxPercent { get; set; } = 20;

    public uint WardManualId { get; set; }
    public uint BoostManualId { get; set; }
    public uint WardBookId { get; set; }
    public uint BoostBookId { get; set; }

    /// <summary>Trains a ward or a boost from grand master up (Soul Stone+)</summary>
    public uint SoulStonePlusId { get; set; }

    /// <summary>Removes the ward and the boost (Scroll of Fluid Training)</summary>
    public uint RemovingScrollId { get; set; }

    /// <summary>A click on this item asks for a window: the two manuals, the Soul Stone+ and the removing scroll</summary>
    internal bool IsWindowItem(uint id) => Enabled && id != 0 && (id == WardManualId || id == BoostManualId || id == SoulStonePlusId || id == RemovingScrollId);

    /// <summary>For a book of these skills: whether it is the boost's; null for any other item</summary>
    internal bool? BookOf(uint id) => !Enabled || id == 0 ? null : id == WardBookId ? false : id == BoostBookId ? true : null;

    internal bool IsValid => WardMaxPercent is >= 0 and <= 100 && BoostMaxPercent is >= 0 and <= 100 &&
                             Items.Where(i => i != 0).Distinct().Count() == Items.Count(i => i != 0);

    private uint[] Items => [WardManualId, BoostManualId, WardBookId, BoostBookId, SoulStonePlusId, RemovingScrollId];

    internal const string Error = "Game:Skills:WardAndBoost: WardMaxPercent and BoostMaxPercent go from 0 to 100 and each item number is used once (0: none)";
}

/// <summary>The PvP modes of the classic game (docs/design/combat/pvp-modes.md)</summary>
public class PvpOptions
{
    /// <summary>The modes are used. Off: in one kingdom only a duel or a war allows a hit, and every player is peaceful</summary>
    public bool Modes { get; set; }

    /// <summary>Below this level a player is protected and cannot choose a mode (15, as the international classic game; 30 in the Korean one)</summary>
    public int ProtectBelowLevel { get; set; } = 15;

    /// <summary>How long the mark of an attacker lasts from the hit that set it</summary>
    public int MarkSeconds { get; set; } = 30;

    /// <summary>The kingdom each map belongs to, where its protected players are safe; a map not listed is neutral</summary>
    public Dictionary<string, EEmpire> HomeMaps { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["metin2_map_a1"] = EEmpire.SHINSOO, ["metin2_map_a3"] = EEmpire.SHINSOO,
        ["metin2_map_b1"] = EEmpire.CHUNJO, ["metin2_map_b3"] = EEmpire.CHUNJO,
        ["metin2_map_c1"] = EEmpire.JINNO, ["metin2_map_c3"] = EEmpire.JINNO,
    };

    /// <summary>
    /// The share of the damage a player does while standing on a map of another kingdom (one of <see cref="HomeMaps"/> that is not his own), in percent: the classic's 90.
    /// It applies to everything a player causes (hits, shots, skills, poison, fire, reflected damage), against players and monsters. A neutral, dungeon, war or arena
    /// map is not in the list, so it never counts. 100 turns it off
    /// </summary>
    public int ForeignMapDamagePercent { get; set; } = 90;

    internal bool IsValid => ProtectBelowLevel is >= 0 and <= 255 && MarkSeconds is > 0 and <= 3600 && ForeignMapDamagePercent is >= 0 and <= 100;

    internal const string Error = "Game:Pvp:ProtectBelowLevel goes from 0 to 255, Game:Pvp:MarkSeconds from 1 to 3600 and Game:Pvp:ForeignMapDamagePercent from 0 to 100";
}

/// <summary>Which maps are open. A realm opens its maps one by one: the client may not have them all, or an event opens one</summary>
public class MapsOptions
{
    /// <summary>
    /// The names of the maps that nobody but the staff enters: a portal answers that the map is not open yet and a teleporter does not offer it. A
    /// character saved on one logs in at his town. Read at start; a name that no map has stops it
    /// </summary>
    public IList<string> Closed { get; set; } = [];

    internal bool IsClosed(string map) => Closed.Contains(map, StringComparer.OrdinalIgnoreCase);
}

/// <summary>The portals between and inside the maps (CT-09)</summary>
public class GuildLandOptions
{
    /// <summary>The most buildings with no group (stones, trees) on one plot</summary>
    public int MaxDecorations { get; set; } = 60;

    /// <summary>Every one of them is sent to who comes near and walked through at each new one: more is a mistake in the file</summary>
    public const int MostDecorations = 500;

    public bool MaxDecorationsIsValid => MaxDecorations is >= 0 and <= MostDecorations;

    /// <summary>
    /// Days the realm is up with no member entering the game after which a guild loses its plot and the buildings on it. 0: never
    /// </summary>
    public int IdleDays { get; set; } = 90;

    /// <summary>Ten years: more is a mistake in the file</summary>
    public const int MostIdleDays = 3650;

    public bool IdleDaysIsValid => IdleDays is >= 0 and <= MostIdleDays;

    /// <summary>Yang the owner of a guild pays to change the ore of its alchemist</summary>
    public uint AlchemistChangeYang { get; set; } = 3_000_000;

    public bool AlchemistChangeYangIsValid => AlchemistChangeYang <= int.MaxValue;
}

public class PortalOptions
{
    /// <summary>How near a player has to walk to go through. Many arrivals of the usual data are 400 units from the portal back: more than 300 makes them start inside it</summary>
    public int Radius { get; set; } = 300;

    /// <summary>Seconds after the last hit given or taken, of a player or a monster, in which no NPC takes him to another place and he opens neither a trade nor a private shop (0: no wait). The portals do not ask it</summary>
    public int FightSeconds { get; set; } = 10;

    /// <summary>
    /// Seconds a player has to be in the world before he may travel to another map, by a portal or an NPC (0: no wait). Every warp is a save, a
    /// session key and a new connection, and the arrival is a step from the way back
    /// </summary>
    public int WarpSeconds { get; set; } = 5;

    /// <summary>Seconds between two portals inside one map (0: no wait)</summary>
    public int GotoSeconds { get; set; } = 1;

    /// <summary>The lowest level that may travel to a map (by a portal or an NPC), by the name of that map; a map that is not here takes any</summary>
    public Dictionary<string, byte> MinLevel { get; } = new(StringComparer.OrdinalIgnoreCase);

    internal byte MinLevelOf(string map) => MinLevel.GetValueOrDefault(map);

    internal const int MaxRadius = 1000;
    internal bool IsValid => Radius is >= 1 and <= MaxRadius && FightSeconds is >= 0 and <= 600 &&
                             WarpSeconds is >= 0 and <= 600 && GotoSeconds is >= 0 and <= 600;
}

/// <summary>The storage of an account</summary>
public class StorageOptions
{
    /// <summary>Yang paid once per account, when the storage is first opened (0: free). Classic: 500</summary>
    public uint OpenFee { get; set; } = 500;

    /// <summary>Seconds between two openings of the storage by the same character (the classic game: 10). 0: none</summary>
    public int ReopenSeconds { get; set; } = 10;

    /// <summary>The fee is below the most yang a character holds, so a player can always have it</summary>
    public bool IsValid => OpenFee < 2_000_000_000 && ReopenSeconds is >= 0 and <= 3600;

    public const string Error = "Game:Storage:OpenFee goes from 0 to 1999999999 yang and Game:Storage:ReopenSeconds from 0 to 3600";
}

/// <summary>The private shops (S2-62)</summary>
public class PrivateShopOptions
{
    /// <summary>
    /// Item (vnum) a player must carry to open a shop; one of it is used up when the shop opens (an opening that is refused spends
    /// nothing). Default 50200, the bundle of the classic game: an operator puts it on sale (a general store) or gives it. 0: none
    /// </summary>
    public uint RequiredItem { get; set; } = 50200;

    /// <summary>
    /// A second item (vnum) that opens a shop and is not used up: carried, it takes the place of <see cref="RequiredItem"/>. Default 71049,
    /// the silk bundle of the classic game. 0: none
    /// </summary>
    public uint KeptItem { get; set; } = 71049;

    /// <summary>
    /// The other numbers of that item, each as <see cref="KeptItem"/>. Empty: 72007, 72008 and 72009 of the classic game. A list replaces them.
    /// None of them works when <see cref="KeptItem"/> is 0
    /// </summary>
    public IReadOnlyList<uint> MoreKeptItems { get; set; } = [];

    private static readonly uint[] ClassicMoreKeptItems = [72007, 72008, 72009];

    /// <summary>This number opens a shop and stays in the bag</summary>
    public bool Keeps(uint item) => item != 0 && KeptItem != 0 && (item == KeptItem || (MoreKeptItems is { Count: > 0 } own ? own : ClassicMoreKeptItems).Contains(item));

    /// <summary>Shops one player may open in a minute (opening and closing both count)</summary>
    public int OpensPerMinute { get; set; } = 6;

    /// <summary>Shop windows one player may ask for in a minute</summary>
    public int VisitsPerMinute { get; set; } = 30;

    /// <summary>A shop opens only where fighting players is banned (the safe zone of a village, <c>NON_PVP</c>). Off: on any map (the classic game)</summary>
    public bool SafeZoneOnly { get; set; }

    /// <summary>The body armour must be taken off to open a shop (the classic game: the shop shows the seller without it)</summary>
    public bool BodyArmourOff { get; set; } = true;

    /// <summary>Level from which a player may open a shop (0: any, as the classic game)</summary>
    public byte MinLevel { get; set; }

    /// <summary>Distance a shop keeps from the NPCs and the other shops (0: none): it must not hide the way to a merchant</summary>
    public int MinDistance { get; set; } = 200;
}


/// <summary>
/// The skills of the monsters (docs/design/monsters/monster-skills.md), on by default. A monster uses them when it has a row, one of <see cref="Monsters"/> or else of
/// <see cref="ClassicRows"/>; which skill and at which level comes from its own slots in the mob_proto. Read at start.
/// </summary>
public class MonsterSkillsOptions
{
    /// <summary>Off: no monster uses a skill</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// For a row without <see cref="MonsterSkillRow.Hits"/>: seconds from the motion to the damage when the motion file has no time
    /// </summary>
    public double FallbackWarningSeconds { get; set; } = 0.6;

    /// <summary>A player is pushed by a boss at most once in this many seconds, whoever the boss: hit again and again he does not slide on (not for the players' skills)</summary>
    public double PushCooldownSeconds { get; set; } = 1;

    /// <summary>Cooldown in seconds when the skill's row has no formula for it</summary>
    public double FallbackCooldownSeconds { get; set; } = 4;

    /// <summary>The operator's rows, by the monster's id: each takes the place of the whole classic row of that monster</summary>
    public Dictionary<uint, MonsterSkillRow> Monsters { get; set; } = new();

    internal MonsterSkillRow? RowFor(uint monster) => Monsters.GetValueOrDefault(monster) ?? Skills.ClassicRows.ByMonster.GetValueOrDefault(monster);

    public const string Error = "Game:MonsterSkills: FallbackWarningSeconds is 0.1 to 10, FallbackCooldownSeconds 1 to 600; in a row Slot is 0 to 4, " +
                                "FirstUseMinSeconds is 0 to 60 and not above FirstUseMaxSeconds (up to 60), ChancePercent 0 to 100, WarningSeconds 0 to 10, " +
                                "StunSeconds 0 to 10, PushUnits 0 to 1000, CooldownSeconds 0 to 600, DamagePercent 0 to 1000; in a hit DelaySeconds is 0 to 10, " +
                                "Distance 0 to 2000, Radius 1 to 1000; a row has at most 10 Hits; a Second row has no Second; PushCooldownSeconds 0 to 60";

    /// <summary>The bounds of what the options say (the data of the skills is clamped to the same bounds where it is read)</summary>
    public bool IsValid => FallbackWarningSeconds is >= MinWarningSeconds and <= MaxWarningSeconds &&
                           FallbackCooldownSeconds is >= MinCooldownSeconds and <= MaxCooldownSeconds && PushCooldownSeconds is >= 0 and <= 60 &&
                           Monsters.Values.All(row => row is not null && row.IsValid);

    public const double MinWarningSeconds = 0.1, MaxWarningSeconds = 10, MinCooldownSeconds = 1, MaxCooldownSeconds = 600;

    /// <summary>A time in seconds from a formula or a file: the value if it is a number inside the bounds (to the nearest one), else the fallback</summary>
    internal static double Bounded(double? seconds, double min, double max, double fallback) =>
        seconds is { } s && double.IsFinite(s) ? Math.Clamp(s, min, max) : fallback;
}

/// <summary>One monster's skill: what the data does not say (see <see cref="MonsterSkillsOptions"/>)</summary>
public class MonsterSkillRow
{
    /// <summary>The slot of the monster's 5 (0 to 4) that holds the skill</summary>
    public int Slot { get; set; }

    /// <summary>Where and when the skill hits, counted from its start. Empty: once, around the monster, at the time of its motion file</summary>
    public IReadOnlyList<MonsterSkillHit> Hits { get; set; } = [];

    /// <summary>Chance in percent at an attack that finds it ready</summary>
    public int ChancePercent { get; set; } = 50;

    /// <summary>Seconds from a use to the next; 0: from the skill's row of <c>skilltable.txt</c>, else <see cref="MonsterSkillsOptions.FallbackCooldownSeconds"/></summary>
    public double CooldownSeconds { get; set; }

    /// <summary>For a skill that has no row in <c>skilltable.txt</c>: each hit is this percent of the monster's melee attack, less the defence</summary>
    public int DamagePercent { get; set; } = 200;

    /// <summary>Above 0: every hit waits this long more, so that the motion warns. Our addition, off by default</summary>
    public double WarningSeconds { get; set; }

    /// <summary>Seconds the main target is stunned; 0: not at all</summary>
    public double StunSeconds { get; set; }

    /// <summary>Units a hit throws each victim away from the monster (the server decides where it ends: not over a wall, not into a safe zone, not out of a copy); 0: not at all</summary>
    public int PushUnits { get; set; }

    /// <summary>The monster's other skill, tried after this one</summary>
    public MonsterSkillRow? Second { get; init; }

    internal SkillData? Stand; // for a skill without a row in the data, made once

    public const int MaxHits = 10;

    public bool IsValid => Slot is >= 0 and <= 4 && ChancePercent is >= 0 and <= 100 && CooldownSeconds is >= 0 and <= 600 && DamagePercent is >= 0 and <= 1000 &&
                           WarningSeconds is >= 0 and <= 10 && StunSeconds is >= 0 and <= 10 && PushUnits is >= 0 and <= 1000 &&
                           Hits is { Count: <= MaxHits } && Hits.All(h => h is { DelaySeconds: >= 0 and <= 10, Distance: >= 0 and <= 2000, Radius: > 0 and <= 1000 }) &&
                           (Second is null || (Second.Second is null && Second.IsValid));
}

/// <summary>One hit of a monster's skill: a point straight ahead of the monster, fixed when the skill starts</summary>
public class MonsterSkillHit
{
    public double DelaySeconds { get; set; }

    /// <summary>Units from the monster towards its target; 0: around the monster itself</summary>
    public int Distance { get; set; }

    /// <summary>Everyone attackable within this many units of the point is hit</summary>
    public int Radius { get; set; }
}

/// <summary>
/// The player market (docs/design/economy/player-market.md): off until the server settings turn it on.
/// </summary>
public class MarketOptions
{
    public bool Enabled { get; set; }
    public byte MinLevel { get; set; } = 20;
    public int MaxListings { get; set; } = 20;
    public int MaxListingsPerDay { get; set; } = 40;

    /// <summary>Listings and box rows of an account together</summary>
    public int MaxTogether { get; set; } = 40;

    /// <summary>The durations a listing may have, in hours (a configured list replaces these, see <c>BindOptions</c>)</summary>
    public IReadOnlyList<int> AllowedHours { get; set; } = [24, 72];

    /// <summary>For this long only the seller sees a listing, and withdrawing it gives the fee back</summary>
    public int HiddenSeconds { get; set; } = 60;

    public int ListingFeePercent { get; set; } = 1;
    public int SaleFeePercent { get; set; } = 4;
    public int HoldSeconds { get; set; } = 60;

    /// <summary>
    /// A hold lasts from <see cref="MinHoldSeconds"/> to <see cref="MaxHoldSeconds"/>: a long one lets a row stay held for long (the
    /// erasure of an account waits for it), a short one leaves no time to pay and seal
    /// </summary>
    public bool HoldSecondsIsValid => HoldSeconds is >= MinHoldSeconds and <= MaxHoldSeconds;

    public const int MinHoldSeconds = 10;
    public const int MaxHoldSeconds = 300;
    /// <summary>
    /// What would switch a guard off by accident: a negative wait, a factor or a count of 0, a limit of 0 or less. A wait of 0 is allowed (a test or a
    /// choice); a factor of 0 would warn at every price and a count of 0 at every sale.
    /// </summary>
    public bool GuardsAreValid => AttemptWaitMilliseconds >= 0 && PurchaseWaitSeconds >= 0 && CollectWaitSeconds >= 0 && SearchWaitSeconds >= 0 &&
                                  SanctionWaitSeconds >= 1 && CoolingMinutes >= 0 && UsualPriceFactor >= 2 && RepeatedSalesWarning >= 1 &&
                                  HoldsWithoutPurchase >= 1 && SearchesPerMinute >= 1 && SearchesPerHour >= 1 && PurchasesPerDay >= 1 && MaxYangPerDay >= 1 &&
                                  MaxHoldsOpen >= 1 && MinPrice >= 1 && MaxPrice >= MinPrice && MaxPrice <= uint.MaxValue; // the window's packets carry a price in 32 bits

    public static string GuardsError =>
        "Game:Market: waits must not be negative, SanctionWaitSeconds at least 1, UsualPriceFactor at least 2, RepeatedSalesWarning, HoldsWithoutPurchase, the limits of searches, " +
        "PurchasesPerDay, MaxYangPerDay and MaxHoldsOpen at least 1, and MaxPrice not below MinPrice (MinPrice at least 1)";

    public static string HoldSecondsError => $"Game:Market:HoldSeconds must be between {MinHoldSeconds} and {MaxHoldSeconds}";
    public int PurchasesPerDay { get; set; } = 30;

    /// <summary>Holds that one account may have open at the same time (all its characters together)</summary>
    public int MaxHoldsOpen { get; set; } = 3;

    /// <summary>Seconds between two purchases of one account</summary>
    public int PurchaseWaitSeconds { get; set; } = 2;

    /// <summary>
    /// Milliseconds between two attempts (listing, withdrawing, buying, collecting) of one player, counted in memory before any database call:
    /// an attempt that fails still reads and waits for the write queue
    /// </summary>
    public int AttemptWaitMilliseconds { get; set; } = 1000;

    /// <summary>Seconds the sanctions service has to answer a purchase; then the purchase is refused with "try later" (the hold is let go)</summary>
    public int SanctionWaitSeconds { get; set; } = 5;

    /// <summary>Searches of one account: one every <see cref="SearchWaitSeconds"/>, so many a minute and an hour (they guard time, not money)</summary>
    public int SearchWaitSeconds { get; set; } = 2;

    public int SearchesPerMinute { get; set; } = 20;

    public int SearchesPerHour { get; set; } = 300;

    /// <summary>Holds of one account in an hour that did not end in a purchase; then it cannot buy for <see cref="CoolingMinutes"/></summary>
    public int HoldsWithoutPurchase { get; set; } = 5;

    public int CoolingMinutes { get; set; } = 10;

    /// <summary>Seconds between two collections of one player (items or yang)</summary>
    public int CollectWaitSeconds { get; set; } = 2;

    /// <summary>How long the sales table is kept, in days (our choice)</summary>
    public int SalesKeptDays { get; set; } = 400;

    /// <summary>Sales between the same two accounts in a day that make a warning for the staff (our choice)</summary>
    public int RepeatedSalesWarning { get; set; } = 5;

    /// <summary>A sale this many times above or below the usual price makes a warning for the staff (our choice); it needs 10 sales to know the usual price</summary>
    public int UsualPriceFactor { get; set; } = 20;

    /// <summary>Yang one account may buy plus sell in the market in a day (our choice, see the design; counted from the sales table in ME4)</summary>
    public long MaxYangPerDay { get; set; } = 4_000_000_000;
    public int FightSeconds { get; set; } = 10;
    public long MinPrice { get; set; } = 100;
    public long MaxPrice { get; set; } = 1_999_999_999;
}

/// <summary>The leader's call of a member to his side (docs/design/social/party-roles.md)</summary>
public class PartyOptions
{
    /// <summary>The Leadership level from which the leader can call a member</summary>
    public int CallFromLeadership { get; set; } = 20;

    /// <summary>Seconds the member has to answer the question of a call</summary>
    public int CallAnswerSeconds { get; set; } = 15;

    /// <summary>Seconds a leader waits between two calls (counted from the question)</summary>
    public int CallWaitSeconds { get; set; } = 30;

    /// <summary>Seconds before the same member is asked again after a "no" or no answer</summary>
    public int CallRetrySeconds { get; set; } = 120;

    /// <summary>Seconds after a hit given or taken in which a member is in a fight and cannot be called (the leader cannot call either)</summary>
    public int CallFightSeconds { get; set; } = 10;

    /// <summary>How far from the leader the member is put, in game units (100 = 1 m); of 12 places around him the first free one is used</summary>
    public int CallRadius { get; set; } = 250;

    public bool IsValid => CallFromLeadership is >= 0 and <= 40 && CallAnswerSeconds is >= 1 and <= 120 && CallWaitSeconds is >= 0 and <= 3600 && CallRetrySeconds is >= 0 and <= 3600 &&
                           CallFightSeconds is >= 0 and <= 300 && CallRadius is >= 50 and <= 1000;
}

/// <summary>The only setting of the party finder</summary>
public class PartyFinderOptions
{
    /// <summary>Off by default: the packets, once they exist, answer "closed"</summary>
    public bool Enabled { get; set; }
}

/// <summary>The horse (docs/design/characters/horse.md); the numbers are those of docs/design/characters/horse-numbers.md, section 1</summary>
public class HorseOptions
{
    /// <summary>Hours with the horse outside (ridden or following) for each point of health lost</summary>
    public int HealthHours { get; set; } = 6;

    /// <summary>The pace of the rest as a percent of the pace stamina is spent</summary>
    public int RestPercent { get; set; } = 50;

    /// <summary>Minutes of riding from a full bar to none at the first level of each kind (beginner, war, military) and the minutes more for each level after it</summary>
    public int BeginnerMinutes { get; set; } = 24;
    public int BeginnerStep { get; set; } = 4;
    public int WarMinutes { get; set; } = 180;
    public int WarStep { get; set; } = 45;
    public int MilitaryMinutes { get; set; } = 720;
    public int MilitaryStep { get; set; } = 50;

    /// <summary>The speed in the saddle as a percent of the speed on foot without any bonus of speed (260: 2.6 times as fast as a person, ours; the bonus of potions and skills does not count in the saddle)</summary>
    public int SpeedPercent { get; set; } = 260;

    /// <summary>The NPC that hires a horse for a ticket (the Stable Boy of the classic game)</summary>
    public uint StableBoyVnum { get; set; } = 20349;

    /// <summary>The lowest character level that may hire a horse</summary>
    public int TicketMinLevel { get; set; } = 10;

    /// <summary>Yang for one ticket (docs/design/characters/horse-numbers.md: 2,000)</summary>
    public int TicketPrice { get; set; } = 2000;

    /// <summary>Seconds a ticket lasts, counted from the hire, ridden or not (600: ten minutes)</summary>
    public int TicketSeconds { get; set; } = 600;

    /// <summary>The item that names the horse (Horse Sugar) and the real days a name lasts</summary>
    public uint NameItem { get; set; } = 39034;

    public int NameDays { get; set; } = 30;

    /// <summary>The Horse Riding Manual: read for the points of the riding skills</summary>
    public uint ManualItem { get; set; } = 50060;

    /// <summary>The Horse Riding Manual: the rider's level to read it (our choice: 50)</summary>
    public int ManualMinLevel { get; set; } = 50;

    /// <summary>The chance in percent that a read gives one riding point (our choice: 50)</summary>
    public int ManualChance { get; set; } = 50;

    /// <summary>The wait after a read that gave a point, in whole hours between the two numbers (our choice: 18 to 30)</summary>
    public int ManualWaitMinHours { get; set; } = 18;

    public int ManualWaitMaxHours { get; set; } = 30;

    /// <summary>A manual is refused while this many riding points are unspent (our choice: 20)</summary>
    public int ManualMaxPoints { get; set; } = 20;

    /// <summary>Seconds after a hit given to or taken from a player in which mounting is refused (0: no wait, as the classic game)</summary>
    public int MountAfterPvpHitSeconds { get; set; }

    /// <summary>Seconds that must pass between getting on and getting off, and the other way round (ours)</summary>
    public int ToggleSeconds { get; set; } = 2;

    /// <summary>Seconds after a call that succeeded before the seal calls again (ours: no summoning in a loop, and no entity churn)</summary>
    public int CallPauseSeconds { get; set; } = 3;

    /// <summary>Milliseconds after getting off in which a step reported from the saddle still counts at the speed of the saddle</summary>
    public int StepGraceMs { get; set; } = 500;

    public bool IsValid => SpeedPercent is >= 100 and <= 1000 && MountAfterPvpHitSeconds >= 0 && TicketMinLevel is >= 1 and <= 120 && TicketPrice >= 0 && TicketSeconds is >= 1 and <= 36000 && ToggleSeconds >= 1 && StepGraceMs is >= 0 and <= 5000 && StepGraceMs <= ToggleSeconds * 1000 && CallPauseSeconds >= 0 && HealthHours is >= 1 and <= 500 && RestPercent is > 0 and <= 1000 && BeginnerMinutes > 0 && WarMinutes > 0 && MilitaryMinutes > 0 &&
        BeginnerStep >= 0 && WarStep >= 0 && MilitaryStep >= 0 && NameDays is >= 1 and <= 365 &&
        ManualMinLevel is >= 1 and <= 120 && ManualChance is >= 0 and <= 100 && ManualWaitMinHours is >= 0 && ManualWaitMinHours <= ManualWaitMaxHours && ManualWaitMaxHours <= 8760 && ManualMaxPoints >= 1;

    public const string Error = "Game:Horse: HealthHours (1 to 500), RestPercent (1 to 1000) and the minutes of each kind must be above 0, the steps 0 or more, NameDays 1 to 365, SpeedPercent 100 to 1000, ToggleSeconds 1 or more, CallPauseSeconds 0 or more, StepGraceMs 0 to 5000 and not above the ToggleSeconds, MountAfterPvpHitSeconds 0 or more, TicketMinLevel 1 to 120, TicketPrice 0 or more, TicketSeconds 1 to 36000, ManualMinLevel 1 to 120, ManualChance 0 to 100, ManualWaitMinHours 0 or more and not above ManualWaitMaxHours, ManualWaitMaxHours up to 8760, ManualMaxPoints 1 or more";
}

public class QuestOptions
{
    /// <summary>
    /// A quest text that breaks the limits of the writing guide (a line over 50 characters, a key in one language only...) stops the start.
    /// Off, as in production, it is logged and used; on in the development executable
    /// </summary>
    public bool RefuseBadTexts { get; set; }

    /// <summary>Clicks on a line of the quest page one player may make in a minute</summary>
    public int LetterClicksPerMinute { get; set; } = 30;

    /// <summary>Info requests of the lines of the quest page one player may make in a minute (the client asks for each line it shows)</summary>
    public int LetterInfosPerMinute { get; set; } = 120;

    /// <summary>
    /// Ids of quests this realm turns off (<c>Game:Quests:Off:0</c> = <c>sino_01</c>): for the quests that ship with the server and whose NPC numbers
    /// mean something else in this realm. Logged at the start of each
    /// </summary>
#pragma warning disable CA1819 // configuration binds an array
    public string[] Off { get; set; } = [];
#pragma warning restore CA1819

    /// <summary>What a quest may give (<c>Game:Quests:Limits</c>): a script over a limit stops the start, with its line and the limit</summary>
    public QuestLimits Limits { get; set; } = new();

    /// <summary>The time of day the daily quests open again (<c>Game:Quests:DailyResetTime</c>), as hours and minutes in <see cref="DailyResetZone"/></summary>
    public string DailyResetTime { get; set; } = "06:00";

    /// <summary>The time zone of <see cref="DailyResetTime"/> (<c>Game:Quests:DailyResetZone</c>): a name of the system's list, such as <c>Europe/Lisbon</c></summary>
    public string DailyResetZone { get; set; } = "Europe/Lisbon";

    /// <summary><see cref="DailyResetTime"/> as a time of day; zero if it is not valid</summary>
    public TimeSpan ResetAt => TimeSpan.TryParseExact(DailyResetTime, @"hh\:mm", System.Globalization.CultureInfo.InvariantCulture, out var at) ? at : TimeSpan.Zero;

    public bool DailyResetIsValid => TimeSpan.TryParseExact(DailyResetTime, @"hh\:mm", System.Globalization.CultureInfo.InvariantCulture, out var at) && at < TimeSpan.FromDays(1) &&
        TimeZoneInfo.TryFindSystemTimeZoneById(DailyResetZone, out _);

    public const string DailyResetError = "Game:Quests: DailyResetTime is hours and minutes as 06:00 and DailyResetZone a time zone of the system, such as Europe/Lisbon";

    /// <summary>
    /// The monsters that look the same and are one for every quest: the key is the second kind, the value the first (<c>Game:Quests:SameMonster:171</c> = <c>101</c>).
    /// A kill of either counts as the first kind and either drops what a quest drops; a quest names the first only. Nothing configured: no id changes.
    /// The two kinds of the first quests (101 and 171, 102 and 172, and so on) are in the appsettings that ship with the server
    /// </summary>
    public Dictionary<uint, uint> SameMonster { get; set; } = [];

    public static string SameMonsterError =>
        "Game:Quests:SameMonster: a monster cannot be paired with itself, and a first kind cannot be the second kind of another (no chains)";

    /// <summary>No pair of a monster with itself, no chain: the value of a pair is not the key of another</summary>
    public bool SameMonsterIsValid => SameMonster.All(p => p.Key != p.Value && !SameMonster.ContainsKey(p.Value));

    /// <summary>
    /// The places a script names (<c>place mill = "old_mill"</c> is <c>Game:Quests:Places:old_mill</c>), so that no script holds a coordinate and a realm with other
    /// maps changes one line
    /// </summary>
    public Dictionary<string, QuestPlace> Places { get; set; } = [];

    public static string PlacesError => "Game:Quests:Places: each place has a Map, X and Y of 0 or more (the world's coordinates) and a Radius of 100 to 5000";

    public bool PlacesAreValid => Places.Values.All(p => p is { Map.Length: > 0, X: >= 0, Y: >= 0, Radius: >= 100 and <= 5000 });

    public static string LettersError => "Game:Quests: LetterClicksPerMinute and LetterInfosPerMinute are 1 or more";

    public bool LettersAreValid => LetterClicksPerMinute >= 1 && LetterInfosPerMinute >= 1;

    /// <summary>The kind a quest names: the id itself, or the first kind when it is the second of a pair</summary>
    public uint KindOf(uint monster) => SameMonster.TryGetValue(monster, out var first) ? first : monster;
}

/// <summary>A round place of a map (<see cref="QuestOptions.Places"/>)</summary>
public class QuestPlace
{
    /// <summary>The name of the map</summary>
    public string Map { get; set; } = "";

    /// <summary>The middle, in the world's coordinates</summary>
    public int X { get; set; }

    public int Y { get; set; }

    /// <summary>How near counts as arrived</summary>
    public int Radius { get; set; } = 600;
}

/// <summary>The most a quest may give; a missing option is the safe default, to give more the realm raises it on purpose</summary>
public class QuestLimits
{
    /// <summary>Yang of one reward</summary>
    public uint MaxYang { get; set; } = 100_000;

    /// <summary>Count of one item in one reward, and the most of an item a quest drop holds: one full stack (200 arrows)</summary>
    public int MaxItemCount { get; set; } = 200;

    /// <summary>Items in one reward</summary>
    public int MaxItemsPerReward { get; set; } = 6;

    /// <summary>The highest chance, in percent, of one quest drop. 100: a boss of which one stands on a map gives its piece at every kill. Each drop has its own end (<c>max</c>, <c>up to</c>)</summary>
    public int MaxDropPercent { get; set; } = 100;

    /// <summary>
    /// The highest chance of a drop that no hand-over of its step asks for (<c>Game:Quests:Limits:MaxDropPercentWithoutBring</c>): what is asked for ends when it is
    /// brought, the rest falls again each time the player throws it away
    /// </summary>
    public int MaxDropPercentWithoutBring { get; set; } = 25;

    /// <summary>Drops on one step</summary>
    public int MaxDropsPerStep { get; set; } = 4;

    /// <summary>Yang of one round of a daily quest, all its payments together</summary>
    public uint MaxYangDaily { get; set; } = 20_000;

    /// <summary>Experience points of one reward: an amount above it is a fault, a part of what the player misses is paid up to it</summary>
    public uint MaxExperience { get; set; } = 1_000_000;

    /// <summary><see cref="MaxYang"/> of one reward of a quest that comes again ('daily', 'repeats', 'each time'); null: the same</summary>
    public uint? MaxYangRepeating { get; set; }

    /// <summary><see cref="MaxExperience"/> of one reward of a quest that comes again; null: the same</summary>
    public uint? MaxExperienceRepeating { get; set; }

    /// <summary>The yang limit of one reward, and the option that sets it</summary>
    internal (uint Most, string Option) YangLimit(bool comesAgain) =>
        comesAgain && MaxYangRepeating is { } most ? (most, nameof(MaxYangRepeating)) : (MaxYang, nameof(MaxYang));

    /// <summary>The experience limit of one reward, and the option that sets it</summary>
    internal (uint Most, string Option) ExperienceLimit(bool comesAgain) =>
        comesAgain && MaxExperienceRepeating is { } most ? (most, nameof(MaxExperienceRepeating)) : (MaxExperience, nameof(MaxExperience));

    /// <summary>The highest part, in percent, of the missing experience in one reward</summary>
    public int MaxExperiencePercent { get; set; } = 50;

    /// <summary>The same for one round of a daily quest, all its payments together</summary>
    public int MaxExperiencePercentDaily { get; set; } = 10;

    /// <summary>
    /// The lasting bonuses that scripts may give (<c>bonus life 100</c>), by their names in the language, each with the most of it that all the scripts of the realm
    /// give together (<c>Game:Quests:Limits:LastingBonuses:life</c> = 1000). Empty, as it comes: a script that gives one is a fault
    /// </summary>
    public Dictionary<string, int> LastingBonuses { get; set; } = [];

    /// <summary>The bonuses for a time that a prize may give (<c>boost attack 50 for 30 minutes</c>), each with the most of it in one prize. Empty, as it comes: a script that gives one is a fault</summary>
    public Dictionary<string, int> TimedBonuses { get; set; } = [];

    public static string TimedBonusesError =>
        $"Game:Quests:Limits:TimedBonuses: a name and its highest value, 1 to 100000. The names are {string.Join(", ", Quest.Scripts.ScriptBonus.Names.Keys)}";

    public bool TimedBonusesAreValid => TimedBonuses.All(b => Quest.Scripts.ScriptBonus.Names.ContainsKey(b.Key) && b.Value is >= 1 and <= 100_000);

    public static string LastingBonusesError =>
        $"Game:Quests:Limits:LastingBonuses: a name and its highest value, 1 to 100000. The names are {string.Join(", ", Quest.Scripts.ScriptBonus.Names.Keys)}";

    public bool LastingBonusesAreValid => LastingBonuses.All(b => Quest.Scripts.ScriptBonus.Names.ContainsKey(b.Key) && b.Value is >= 1 and <= 100_000);

    /// <summary>Items no quest of a file gives, besides the built-in minimum (the money): the realm may add, never take away</summary>
#pragma warning disable CA1819 // configuration binds an array
    public uint[] ItemsNeverGiven { get; set; } = [];

    /// <summary>NPCs no quest of a file uses, besides the built-in minimum (the teleporters and the guards of the dungeons): the realm may add, never take away</summary>
    public uint[] NpcsNeverUsed { get; set; } = [];
#pragma warning restore CA1819
}

/// <summary>
/// The special items: what the two special places take, which items exclude each other and what each kind does (docs/design/items/special-slots.md). The
/// bonuses that are plain applies (wind shoes, bone jewels) come from the item data and need no entry here; an entry gives an item a rule of the server
/// </summary>
public class SpecialItemsOptions
{
    /// <summary>
    /// The kinds: one list for each, with the numbers of the items, and the effect they have (<see cref="SpecialItemEffect"/>, by name) with its percent
    /// where it has one. Two worn items of one kind are refused, as are two of the same item. Empty (the default): the classic kinds
    /// (<see cref="OriginalKinds"/>). An entry here replaces them all
    /// </summary>
    public IReadOnlyList<SpecialKind> Kinds { get; set; } = [];

    /// <summary>
    /// The items that are fireworks and the kind of each (docs/design/items/fireworks.md). Empty (the default): the classic seven
    /// (<see cref="ClassicFireworks"/>). A list here replaces them
    /// </summary>
    public IReadOnlyList<FireworkItem> Fireworks { get; set; } = [];

    /// <summary>Six colours (purple, yellow, sky blue, red, green, white) and the one of Christmas</summary>
    public static readonly IReadOnlyList<FireworkItem> ClassicFireworks =
        [new(50100, 7), new(50101, 8), new(50102, 9), new(50103, 10), new(50104, 11), new(50105, 12), new(50106, 13)];

    /// <summary>The least time between two fireworks of one player (0: none)</summary>
    public int FireworkWaitMs { get; set; } = 1000;

    /// <summary>The kind of the firework that the item is, or null</summary>
    internal byte? FireworkOf(uint item)
    {
        foreach (var firework in Fireworks.Count > 0 || !ClassicItems ? Fireworks : ClassicFireworks)
        {
            if (firework.Item == item) return firework.Kind;
        }

        return null;
    }

    /// <summary>
    /// One switch for the four lists that are classic when empty: <see cref="Fireworks"/>, <see cref="Kinds"/>, <see cref="DeathOptions.HalfLossItems"/> and
    /// <see cref="DeathItemsOptions.GuardItems"/>. False: an empty list means no item does it. A list of the operator counts either way
    /// </summary>
    public bool ClassicItems { get; set; } = true;

    private static readonly IReadOnlyList<SpecialKind> NoKinds = [];

    /// <summary>Putting a special item on is refused for this long after his own last attack or skill (taking it off is not)</summary>
    public int PutOnAfterAttackMs { get; set; } = 1500;

    /// <summary>The player is told this many minutes before a worn item runs out (0: never told before)</summary>
    public int WarnMinutes { get; set; } = 5;

    /// <summary>How often the time left of a worn item is saved, in minutes (it is also saved when it is taken off and at a logout; a map change does not save)</summary>
    public int SaveMinutes { get; set; } = 10;

    /// <summary>
    /// The classic items whose effect the public wikis state: 70050 (the rank recovers faster by time), 70051 (faster by kill), the Thief's Gloves
    /// (the chance of the items doubled), the Experience Ring (50 % more experience), the Leader's Book (30 % for the party) and the Fugitive's Cape (the rank shows as neutral). The rings are one
    /// kind, and so are the gloves: that is our choice, so that two never add up
    /// </summary>
    public static readonly IReadOnlyList<SpecialKind> OriginalKinds =
    [
        new() { Name = "rank-by-time", Items = [70050], Effect = nameof(SpecialItemEffect.RankByTime) },
        new() { Name = "rank-by-kill", Items = [70051], Effect = nameof(SpecialItemEffect.RankByKill) },
        new() { Name = "double-items", Items = [70043, 72004, 72005, 72006], Effect = nameof(SpecialItemEffect.DropChance) },
        new() { Name = "experience", Items = [70005, 72001, 72002, 72003], Effect = nameof(SpecialItemEffect.Experience), Percent = 50 },
        new() { Name = "fugitive-cape", Items = [70048], Effect = nameof(SpecialItemEffect.HideRank) },
        new() { Name = "orc-stubbornness", Items = [70040], Effect = nameof(SpecialItemEffect.StaminaSaver), Percent = 50 },
        new() { Name = "leader-book", Items = [70003], Effect = nameof(SpecialItemEffect.LeaderBook), Percent = 30 },
        new() { Name = "language-ring", Items = [70006, 70047, 71005, 71006, 71007], Effect = nameof(SpecialItemEffect.LanguageRing) },
    ];

    /// <summary>The kinds in use: the operator's, or the classic ones unless <see cref="ClassicItems"/> is off</summary>
    public IReadOnlyList<SpecialKind> InUse => Kinds is { Count: > 0 } ? Kinds : ClassicItems ? OriginalKinds : NoKinds;

    /// <summary>The index of one list of kinds: one reference, read once, so a reader never sees a list with the index of another</summary>
    private sealed class KindIndex(IReadOnlyList<SpecialKind> from, Dictionary<uint, (int Kind, SpecialItemEffect Effect, int Percent)> map)
    {
        public IReadOnlyList<SpecialKind> From { get; } = from;

        public Dictionary<uint, (int Kind, SpecialItemEffect Effect, int Percent)> Map { get; } = map;

        public bool AsksEmotionMask { get; } =
            from.Any(k => string.Equals(k.Effect, nameof(SpecialItemEffect.EmotionMask), StringComparison.OrdinalIgnoreCase));
    }

    private volatile KindIndex? _index;

    /// <summary>A kind has the effect <see cref="SpecialItemEffect.EmotionMask"/>: only then an emotion asks for the mask</summary>
    internal bool AsksEmotionMask => Index().AsksEmotionMask;

    /// <summary>The kind, the effect and the percent of an item, or null: one lookup, no allocation (the index is built when the list changes)</summary>
    internal (int Kind, SpecialItemEffect Effect, int Percent)? Find(uint item) => Index().Map.TryGetValue(item, out var found) ? found : null;

    private KindIndex Index()
    {
        var inUse = InUse;
        var cached = _index;
        if (cached is null || !ReferenceEquals(cached.From, inUse))
        {
            var index = new Dictionary<uint, (int, SpecialItemEffect, int)>();
            for (var k = 0; k < inUse.Count; k++)
            {
                _ = Enum.TryParse<SpecialItemEffect>(inUse[k].Effect, ignoreCase: true, out var effect);
                foreach (var vnum in inUse[k].Items) index.TryAdd(vnum, (k, effect, inUse[k].Percent));
            }

            _index = cached = new KindIndex(inUse, index);
        }

        return cached;
    }

    /// <summary>What is wrong with the entries, in words, or null</summary>
    public string? Problem()
    {
        if (PutOnAfterAttackMs is < 0 or > 60_000) return "Game:Special:PutOnAfterAttackMs goes from 0 to 60000";
        if (WarnMinutes is < 0 or > 1440) return "Game:Special:WarnMinutes goes from 0 to 1440";
        if (SaveMinutes is < 1 or > 1440) return "Game:Special:SaveMinutes goes from 1 to 1440";
        if (FireworkWaitMs is < 0 or > 60_000) return "Game:Special:FireworkWaitMs goes from 0 to 60000";
        if (Fireworks is null || Fireworks.Count > 100 || Fireworks.Any(f => f is null || f.Item == 0 || f.Kind is < 7 or > 13) || Fireworks.DistinctBy(f => f.Item).Count() != Fireworks.Count)
            return "Game:Special:Fireworks has up to 100 entries, each an Item (not 0, no two the same) and a Kind from 7 to 13";
        var seen = new Dictionary<uint, string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var kind in InUse)
        {
            if (kind is null || string.IsNullOrWhiteSpace(kind.Name)) return "Game:Special:Kinds: every kind needs a Name";
            if (!names.Add(kind.Name)) return $"Game:Special:Kinds: the name '{kind.Name}' is used twice";
            if (kind.Items is null || kind.Items.Count == 0 || kind.Items.Count > 1000 || kind.Items.Any(v => v == 0)) return $"Game:Special:Kinds '{kind.Name}': Items needs 1 to 1000 item numbers, none 0";
            var effect = SpecialItemEffect.None;
            if (!string.IsNullOrEmpty(kind.Effect) && (!Enum.TryParse(kind.Effect, ignoreCase: true, out effect) || effect == SpecialItemEffect.None || !kind.Effect.All(char.IsAsciiLetter)))
            {
                return $"Game:Special:Kinds '{kind.Name}': the effect '{kind.Effect}' is not known; the effects are {string.Join(", ", Enum.GetNames<SpecialItemEffect>().Where(n => n != nameof(SpecialItemEffect.None)))}";
            }

            var most = effect switch { SpecialItemEffect.Experience => 1000, SpecialItemEffect.LeaderBook or SpecialItemEffect.MoveSpeed or SpecialItemEffect.StaminaSaver => 100, _ => 0 };
            if (most > 0 ? kind.Percent < 1 || kind.Percent > most : kind.Percent != 0)
            {
                return most > 0
                    ? $"Game:Special:Kinds '{kind.Name}': {effect} needs a Percent from 1 to {most}"
                    : $"Game:Special:Kinds '{kind.Name}': the effect {effect} has no Percent: leave it out";
            }

            foreach (var vnum in kind.Items)
            {
                if (!seen.TryAdd(vnum, kind.Name)) return $"Game:Special:Kinds: item {vnum} is in two kinds ('{seen[vnum]}' and '{kind.Name}')";
            }
        }

        return null;
    }

    /// <summary>The two items are the same, or of one kind</summary>
    public bool Excludes(uint a, uint b)
    {
        if (a == b) return true;
        return Find(a) is { } x && Find(b) is { } y && x.Kind == y.Kind;
    }
}

/// <summary>An item that is a firework, and the kind the client draws for it</summary>
public sealed record FireworkItem(uint Item, byte Kind)
{
    public FireworkItem() : this(0, 0) { }
}

/// <summary>A kind of special item: the numbers of the items, and what they do</summary>
public class SpecialKind
{
    public string Name { get; set; } = "";

    public IReadOnlyList<uint> Items { get; set; } = [];

    /// <summary>The name of a <see cref="SpecialItemEffect"/>; empty: the kind only excludes (two of it cannot be worn)</summary>
    public string Effect { get; set; } = "";

    /// <summary>The percent (or points) of the effect, for those that have one (Experience, LeaderBook, MoveSpeed); 0 for the others</summary>
    public int Percent { get; set; }
}

/// <summary>Seconds, 0 is no wait</summary>
public class LogoutOptions
{
    public int Seconds { get; set; } = 3;

    /// <summary>The wait of who gave or took a hit, an arrow or a skill in the last <see cref="FightSeconds"/> seconds, and for that long</summary>
    public int FightSeconds { get; set; } = 10;

    /// <summary>For this long after a trade, a shop, a storage, a craft or an upgrade has closed, no wait to leave starts</summary>
    public int AfterWindowSeconds { get; set; } = 10;

    internal bool IsValid => Seconds is >= 0 and <= 600 && FightSeconds is >= 0 and <= 600 && AfterWindowSeconds is >= 0 and <= 600;
}

/// <summary>The stamina of running (docs/design/characters/running-stamina.md)</summary>
public class StaminaOptions
{
    /// <summary>Off: nothing falls and nobody is made to walk</summary>
    public bool Enabled { get; set; } = true;

    public int Base { get; set; } = 800;

    public int PerVitality { get; set; } = 5;

    public int FallPerSecond { get; set; } = 25;

    /// <summary>It falls only this long after an own attack</summary>
    public int AfterAttackSeconds { get; set; } = 20;

    /// <summary>Standing this long, it is full again</summary>
    public int StandSeconds { get; set; } = 3;

    /// <summary>Walking this long, it is full again</summary>
    public int WalkSeconds { get; set; } = 5;

    /// <summary>The Fruit Cake: fills it, and is used up. 0: none</summary>
    public uint FruitCakeItem { get; set; } = 50022;

    public const string Error = "Game:Stamina: Base 1 to 1000000, PerVitality 0 to 1000, FallPerSecond 1 to 10000, the three times 0 to 3600 seconds";

    public bool IsValid => Base is >= 1 and <= 1_000_000 && PerVitality is >= 0 and <= 1000 && FallPerSecond is >= 1 and <= 10_000 &&
                           AfterAttackSeconds is >= 0 and <= 3600 && StandSeconds is >= 0 and <= 3600 && WalkSeconds is >= 0 and <= 3600;
}

/// <summary>Belts (docs/design/items/belts.md): the worn slot, and the small bag whose open cells the belt's grade (value 0 of the item) gives</summary>
public class BeltOptions
{
    /// <summary>Whether belts can be worn. Off (the classic game has none): nothing of them changes</summary>
    public bool Enabled { get; set; }

    /// <summary>The open cells by grade: entry 0 for grade 0, and the last for every higher one. Empty: <see cref="PublicWikiCells"/></summary>
    public IReadOnlyList<int> Cells { get; set; } = [];

    /// <summary>The counts of the public wiki's belt pages</summary>
    public static readonly IReadOnlyList<int> PublicWikiCells = [0, 1, 2, 4, 6, 9, 12, 16];

    /// <summary>The first item position of the belt's bag. 242 is our choice: set it to the value of the client in use</summary>
    public int BagStart { get; set; } = 242;

    public bool IsValid => BagStart is >= 212 and <= 1000 && Cells.All(c => c is >= 0 and <= PlayerUtils.Equipment.BeltCells);

    public const string Error = "Game:Belts: BagStart goes from 212 to 1000 and each entry of Cells from 0 to 16";

    /// <summary>The open cells of a belt of this grade</summary>
    public int CellsOf(int grade)
    {
        var cells = Cells.Count > 0 ? Cells : PublicWikiCells;
        return cells[Math.Clamp(grade, 0, cells.Count - 1)];
    }
}

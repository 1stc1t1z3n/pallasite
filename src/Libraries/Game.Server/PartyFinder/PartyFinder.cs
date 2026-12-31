using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PartyFinding;

/// <summary>
/// The party finder (docs/design/social/party-finder.md, PF-01): the listings of parties that look for people for a target, the asks to join them, the
/// limits and the ends. Core, not a feature: one instance, on the tick only, no <c>await</c>, no I/O. Everything it needs of a player and of the
/// world comes through <see cref="FinderHost"/>, and its time from the <see cref="TimeProvider"/>. Listings live in memory: a restart ends them.
/// There is no packet yet: the answers are <see cref="FinderResult"/>s.
/// </summary>
internal sealed class PartyFinder
{
    // The limits of section 3, by account and by listing
    public const int MaxListings = 1_000, MaxAccounts = 10_000, MaxPairs = 20_000, MaxAsksPerListing = 8;
    public static readonly TimeSpan ListingLife = TimeSpan.FromMinutes(30), AskLife = TimeSpan.FromSeconds(60), LeaderAway = TimeSpan.FromSeconds(60),
        ListWait = TimeSpan.FromSeconds(30), PairWait = TimeSpan.FromMinutes(5), AskWindow = TimeSpan.FromMinutes(1), GetWindow = TimeSpan.FromMinutes(1),
        TellEvery = TimeSpan.FromSeconds(60), GoneFor = TimeSpan.FromSeconds(60), PurgeEvery = TimeSpan.FromMinutes(1), UpdateEvery = TimeSpan.FromSeconds(1);

    public const int AsksPerWindow = 5, GetsPerWindow = 60;

    /// <summary>Ended numbers kept for "gone": they are dropped after <see cref="GoneFor"/> anyway</summary>
    private const int MaxEnded = 4 * MaxListings;

    /// <summary>Lines of chat that wait or were told less than a minute ago</summary>
    private const int MaxTells = 10 * MaxListings;

    private readonly TimeProvider _time;
    private readonly IPartyManager _parties;
    private readonly FinderHost _host;
    private readonly PartyFinderOptions _options;
    private readonly ILogger? _log;
    private readonly Func<uint> _numbers;

    private readonly Dictionary<uint, Listing> _listings = [];
    private readonly Dictionary<uint, Listing> _byLeader = [];
    private readonly Dictionary<Guid, uint> _byAccount = [];
    private readonly Dictionary<int, int> _perTarget = [];
    private readonly Dictionary<uint, Ask> _asks = [];
    private readonly Dictionary<Guid, Limits> _accounts = [];
    private readonly Dictionary<(Guid Asker, Guid Leader), long> _pairs = [];
    private readonly Dictionary<uint, long> _ended = [];
    private readonly Dictionary<uint, Tell> _tells = [];

    /// <summary>The ready lists, one for each kingdom and target that has a listing: they go with the listings, so they are never more than those</summary>
    private readonly Dictionary<int, List<PartyView>> _pages = [];

    private readonly long _start;
    private IReadOnlyList<FinderTarget> _targets = [];
    private long _nextUpdate, _nextPurge;

    // The players whose "mine" changed (the leader of a listing whose asks changed, the asker whose ask ended), pushed to them in the tick: at most
    // one push a PushEvery for a player, the changes of that time joined; what he was last sent is kept so that nothing changed sends nothing
    private readonly Dictionary<uint, Guid> _touched = [];
    private readonly Dictionary<uint, (long At, int Hash)> _pushed = [];
    private readonly List<uint> _due = [];

    /// <summary>The shortest time between two pushes to one player: 4 a second at most</summary>
    public static readonly TimeSpan PushEvery = TimeSpan.FromMilliseconds(250);

    private void Touch(uint pid, Guid account)
    {
        if (_host.Mine is not null && _touched.Count < 2 * MaxListings) _touched[pid] = account;
    }

    private void Push()
    {
        if (_touched.Count == 0 || _host.Mine is null) return;
        var now = Now;
        _due.Clear();
        foreach (var (pid, _) in _touched)
            if (!_pushed.TryGetValue(pid, out var last) || now - last.At >= Ms(PushEvery)) _due.Add(pid);
        foreach (var pid in _due)
        {
            var account = _touched[pid];
            _touched.Remove(pid);
            var mine = MineOf(pid, account);
            var hash = HashCode.Combine(mine.Listing, mine.Target, mine.OwnAsk, mine.Lines.Count);
            foreach (var line in mine.Lines) hash = HashCode.Combine(hash, line.Kind, line.Number, line.Name, line.Class, line.Level);
            if (_pushed.TryGetValue(pid, out var before) && before.Hash == hash) continue; // nothing changed since the last
            if (_pushed.Count >= 4096) _pushed.Clear(); // a ceiling: a few repeats are better than a table that grows
            _pushed[pid] = (now, hash);
            _host.Mine(pid, mine);
        }
    }

    private sealed class Listing(uint number, uint leader, Guid account, EEmpire empire, FinderTarget target, long at)
    {
        public readonly uint Number = number, Leader = leader;
        public readonly Guid Account = account;
        public readonly EEmpire Empire = empire;
        public readonly FinderTarget Target = target;
        public readonly long Created = at;
        public bool HadParty;
        public long LeaderAwaySince = -1;
        public readonly HashSet<uint> Hidden = [], Told = [];
        public readonly List<Ask> Asks = [];

        // what the last look found
        public MemberLine[] Lines = [];
        public int Total, Offline;
        public bool Shown = true, Full;
        public uint?[] Guilds = [];
    }

    private readonly record struct MemberLine(uint Pid, string Name, byte Class, byte Level, bool Online);

    private sealed class Ask(uint number, uint pid, Guid account, Listing listing, long at)
    {
        public readonly uint Number = number, Pid = pid;
        public readonly Guid Account = account;
        public readonly Listing Listing = listing;
        public readonly long At = at;
    }

    /// <summary>What an account has running: kept by the finder with the server's clock, so that a new login, another character or another map does not clear it</summary>
    private sealed class Limits
    {
        public Ask? Open;
        public readonly Queue<long> AskTimes = new();
        public long ListAfter, GetStart = long.MinValue / 2, AskEnded = long.MinValue / 2;
        public int Gets;
    }

    private sealed class Tell
    {
        public long NextAt;
        public bool Pending;
        public FinderNoteKind Kind;
        public uint Listing;
        public string Target = "", TargetEn = "", Leader = "";
    }

    /// <param name="numbers">The numbers of listings and asks: random, never a counter. None: 32 bits from the system's random generator</param>
    public PartyFinder(TimeProvider time, IPartyManager parties, FinderHost host, PartyFinderOptions options, ILogger? log = null, Func<uint>? numbers = null)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(parties);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(options);
        (_time, _parties, _host, _options, _log) = (time, parties, host, options, log);
        _numbers = numbers ?? (() => BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4)));
        _start = time.GetTimestamp();
    }

    public bool Enabled => _options.Enabled;

    /// <summary>The targets a party may look for, in the order of the window</summary>
    public IReadOnlyList<FinderTarget> Targets => _targets;

    public int Listings => _listings.Count;

    /// <summary>How many each table holds (for the tests and the logs of the server)</summary>
    public (int Listings, int Asks, int Accounts, int Pairs, int Ended, int Tells, int Pages) Sizes =>
        (_listings.Count, _asks.Count, _accounts.Count, _pairs.Count, _ended.Count, _tells.Count, _pages.Count);

    /// <summary>Milliseconds on the monotonic clock: a change of the wall clock moves no lifetime and no limit</summary>
    private long Now => (long)_time.GetElapsedTime(_start).TotalMilliseconds;

    /// <summary>Makes the catalogue, once the maps are loaded and only when the finder is on: the bosses of the spawn files do not change until a restart</summary>
    public void Load()
    {
        if (Enabled) _targets = _host.Targets();
    }

    private static long Ms(TimeSpan span) => (long)span.TotalMilliseconds;

    private uint NewNumber()
    {
        for (var tries = 0; ; tries++)
        {
            var number = _numbers();
            if (number != 0 && !_listings.ContainsKey(number) && !_asks.ContainsKey(number) && !_ended.ContainsKey(number)) return number;
            if (tries > 100) throw new InvalidOperationException("The generator of numbers gives no new one");
        }
    }

    private Limits LimitsOf(Guid account) => _accounts.TryGetValue(account, out var found) ? found : _accounts[account] = new Limits();

    /// <summary>An account may be given a limit entry: false when the table is full and nothing that runs can be dropped to make room</summary>
    private bool RoomForAccount(Guid account)
    {
        if (_accounts.ContainsKey(account) || _accounts.Count < MaxAccounts) return true;
        PurgeFull(Now);
        return _accounts.Count < MaxAccounts;
    }

    // ---- listing ----------------------------------------------------------------------------------------------

    /// <summary>
    /// The party of <paramref name="me"/> looks for people for a target. The first rule that fails is the answer, with the name of the member
    /// if it is about one (section 3).
    /// </summary>
    public FinderResult List(FinderPlayer me, ushort target)
    {
        if (!Enabled) return new(FinderCode.Closed);
        var party = _parties.GetPartyByMemberId(me.Pid);
        // 1
        if (party is not null && party.LeaderId != me.Pid) return new(FinderCode.LeaderOnly);
        if (_byLeader.ContainsKey(me.Pid) || _byAccount.ContainsKey(me.Account)) return new(FinderCode.AlreadyListed); // one for each account, whatever the character or the party
        // 2
        var targets = _targets;
        if (target >= targets.Count) return new(FinderCode.NoTarget);
        var wanted = targets[target];
        var members = new List<FinderPlayer> { me };
        if (party is not null)
        {
            foreach (var member in party.Members)
                if (member.Id != me.Pid && _host.Find(member.Id) is { Visible: true } online) members.Add(online);
        }

        foreach (var member in members)
        {
            if (member.InPlace) return new(FinderCode.InPlace, Name: member.Name);
            if (!wanted.Allows(member.Level)) return new(FinderCode.LevelRange, Name: member.Name);
        }

        // 3
        if ((party?.Members.Count ?? 1) >= wanted.Room) return new(FinderCode.Full);
        // 4
        if (me.RefusesParty) return new(FinderCode.Blocks);
        // 5: monsters may be fought, people looking for a party hunt
        if (me.Busy is { } why && why != Reason.Gone) return new(FinderCode.Busy);
        if (me.Fighting) return new(FinderCode.Fighting);
        // the account's own wait, and the tables
        var now = Now;
        if (_accounts.TryGetValue(me.Account, out var limits) && limits.ListAfter > now) return new(FinderCode.ListWait);
        if (_listings.Count >= MaxListings || !RoomForAccount(me.Account)) return new(FinderCode.TryLater);

        var listing = new Listing(NewNumber(), me.Pid, me.Account, me.Empire, wanted, now) { HadParty = party is not null };
        listing.Told.Add(me.Pid);
        _listings.Add(listing.Number, listing);
        _byLeader.Add(me.Pid, listing);
        _byAccount.Add(me.Account, listing.Number);
        _perTarget[Key(me.Empire, wanted.Number)] = _perTarget.GetValueOrDefault(Key(me.Empire, wanted.Number)) + 1;
        Look(listing, me, first: true);
        if (_log?.IsEnabled(LogLevel.Information) == true) _log.LogInformation("Party finder: listing {Number} for target {Target} by player {Leader}", listing.Number, target, me.Pid);
        foreach (var line in listing.Lines)
            if (line.Online) Queue(line.Pid, FinderNoteKind.Listed, listing);
        Flush(now);
        return new(FinderCode.Ok, listing.Number);
    }

    /// <summary>The leader stops his listing. Its asks end</summary>
    public FinderResult Stop(uint leader)
    {
        if (!Enabled) return new(FinderCode.Closed);
        if (!_byLeader.TryGetValue(leader, out var listing)) return new(FinderCode.NotListed);
        End(listing, "stopped", FinderCode.Gone);
        return new(FinderCode.Ok, listing.Number);
    }

    /// <summary>A member hides his name in the listing of his party (or shows it again). The leader cannot: it is his listing</summary>
    public FinderResult HideName(uint pid, bool hide)
    {
        if (!Enabled) return new(FinderCode.Closed);
        if (_parties.GetPartyByMemberId(pid) is not { } party || party.LeaderId == pid || !_byLeader.TryGetValue(party.LeaderId, out var listing))
            return new(FinderCode.NotListed);
        if (hide ? listing.Hidden.Add(pid) : listing.Hidden.Remove(pid)) Changed(listing);
        return new(FinderCode.Ok, listing.Number);
    }

    // ---- asking -----------------------------------------------------------------------------------------------

    /// <summary>Asks for a place in the listing with this number. Rules 2 (for himself) and 5, and the limits; what is of the leader is "try again later"</summary>
    public FinderResult AskToJoin(FinderPlayer me, uint number)
    {
        if (!Enabled) return new(FinderCode.Closed);
        var now = Now;
        if (!_listings.TryGetValue(number, out var listing) || !Seen(listing, me)) return Missing(number, now);
        var wanted = listing.Target;
        if (!wanted.Allows(me.Level)) return new(FinderCode.LevelRange);
        if (me.InPlace) return new(FinderCode.InPlace);
        if (me.Busy is { } why && why != Reason.Gone) return new(FinderCode.Busy);
        if (me.Fighting) return new(FinderCode.Fighting);
        if (_parties.GetPartyByMemberId(me.Pid) is not null) return new(FinderCode.InParty);
        if (_byLeader.ContainsKey(me.Pid)) return new(FinderCode.OwnListing);
        if (_accounts.TryGetValue(me.Account, out var limits))
        {
            if (limits.Open is not null) return new(FinderCode.AskOpen);
            Trim(limits.AskTimes, now);
            if (limits.AskTimes.Count >= AsksPerWindow) return new(FinderCode.AskLimit);
        }

        if (_pairs.TryGetValue((me.Account, listing.Account), out var until) && until > now) return new(FinderCode.PairWait);
        if (_host.Find(listing.Leader) is not { } leader) return Missing(number, now); // out of the world for a moment: not shown
        if (PartyRules.CheckJoin(listing.Empire, leader.Level, me.Empire, me.Level, false, listing.Total) == PartyJoinError.LevelGap) return new(FinderCode.LevelGap);
        if (listing.Full || listing.Total >= wanted.Room) return new(FinderCode.Full);
        // what is of the leader, and the tables: one answer
        if (leader.Fighting || leader.InPlace || listing.Asks.Count >= MaxAsksPerListing || _asks.Count >= MaxListings * MaxAsksPerListing || !RoomForAccount(me.Account))
            return new(FinderCode.TryLater);
        if (_pairs.Count >= MaxPairs)
        {
            PurgeFull(now);
            if (_pairs.Count >= MaxPairs) return new(FinderCode.TryLater);
        }

        limits = LimitsOf(me.Account);
        var ask = new Ask(NewNumber(), me.Pid, me.Account, listing, now);
        _asks.Add(ask.Number, ask);
        listing.Asks.Add(ask);
        Touch(listing.Leader, listing.Account);
        Touch(me.Pid, me.Account);
        limits.Open = ask;
        limits.AskTimes.Enqueue(now);
        return new(FinderCode.Ok, ask.Number);
    }

    /// <summary>He takes back his ask</summary>
    public FinderResult Withdraw(Guid account)
    {
        if (!Enabled) return new(FinderCode.Closed);
        if (!_accounts.TryGetValue(account, out var limits)) return new(FinderCode.NotFound);
        // his ask ended a moment ago (an answer, a time-out): an honest late click, which is no abuse
        if (limits.Open is not { } ask) return new(Now - limits.AskEnded < Ms(GoneFor) ? FinderCode.Gone : FinderCode.NotFound);
        Remove(ask, null, pair: false);
        return new(FinderCode.Ok, ask.Number);
    }

    /// <summary>The leader takes the one who asked. Everything is checked again in this step, except <c>WhyNot</c>, where only "gone" counts: joining moves no items</summary>
    public FinderResult Accept(FinderPlayer leader, uint askNumber)
    {
        if (!Enabled) return new(FinderCode.Closed);
        var now = Now;
        if (!_byLeader.TryGetValue(leader.Pid, out var listing)) return Late(askNumber, now, FinderCode.NotListed);
        if (!_asks.TryGetValue(askNumber, out var ask) || ask.Listing != listing) return Missing(askNumber, now);
        // what is the leader's own is told to him; whatever keeps the asker out is one answer, without his state
        var target = listing.Target;
        if (leader.InPlace) return new(FinderCode.InPlace);
        if (leader.Fighting) return new(FinderCode.Fighting);
        if ((_parties.GetPartyByMemberId(leader.Pid)?.Members.Count ?? 1) >= target.Room) return new(FinderCode.Full);
        if (_host.Find(ask.Pid) is not { Visible: true } asker) return new(FinderCode.NotNow); // he is changing map: the ask waits
        if (asker.InPlace || asker.Fighting || !target.Allows(asker.Level)) return new(FinderCode.NotNow);
        if (_parties.GetPartyByMemberId(asker.Pid) is not null)
        {
            Remove(ask, null, pair: false);
            return new(FinderCode.NotNow);
        }

        var error = _host.Admit(leader.Pid, asker.Pid);
        if (error == PartyJoinError.PartyFull) return new(FinderCode.Full);
        if (error != PartyJoinError.None) return new(FinderCode.NotNow);

        listing.HadParty = true;
        Remove(ask, FinderCode.Ok, pair: false);
        Look(listing, leader, first: false); // the new member is told, as one who joined a listed party
        if (_log?.IsEnabled(LogLevel.Information) == true) _log.LogInformation("Party finder: ask {Ask} accepted in listing {Number}", ask.Number, listing.Number);
        if (listing.Full) FullEnd(listing);
        Flush(now);
        return new(FinderCode.Ok, ask.Number);
    }

    /// <summary>The leader refuses one ask. The asker may not ask his account again for 5 minutes</summary>
    public FinderResult Refuse(uint leader, uint askNumber)
    {
        if (!Enabled) return new(FinderCode.Closed);
        var now = Now;
        if (!_byLeader.TryGetValue(leader, out var listing)) return Late(askNumber, now, FinderCode.NotListed);
        if (!_asks.TryGetValue(askNumber, out var ask) || ask.Listing != listing) return Missing(askNumber, now);
        Remove(ask, FinderCode.Refused, pair: true);
        return new(FinderCode.Ok, askNumber);
    }

    /// <summary>"Refuse all": every ask of the listing, in one step</summary>
    public FinderResult RefuseAll(uint leader)
    {
        if (!Enabled) return new(FinderCode.Closed);
        if (!_byLeader.TryGetValue(leader, out var listing)) return new(FinderCode.NotListed);
        foreach (var ask in listing.Asks.ToArray()) Remove(ask, FinderCode.Refused, pair: true);
        return new(FinderCode.Ok, listing.Number);
    }

    /// <summary>The asks of the listing of this leader, the oldest first (the leader reads who asks)</summary>
    public IReadOnlyList<(uint Number, uint Pid)> AsksOf(uint leader) =>
        _byLeader.TryGetValue(leader, out var listing) ? [.. listing.Asks.Select(a => (a.Number, a.Pid))] : [];

    /// <summary>The number of the listing this player leads, or 0</summary>
    public uint ListingOf(uint leader) => _byLeader.TryGetValue(leader, out var listing) ? listing.Number : 0;

    /// <summary>The open ask of an account, or 0</summary>
    public uint AskOf(Guid account) => _accounts.TryGetValue(account, out var limits) && limits.Open is { } ask ? ask.Number : 0;

    /// <summary>
    /// What this player reads of his party's listing (as leader: with the asks) and of his own open ask. Everybody in his own party sees the names,
    /// also of who hid it for the list. Not listed: listing 0.
    /// </summary>
    public MineView MineOf(uint pid, Guid account)
    {
        var ownAsk = _accounts.TryGetValue(account, out var limits) && limits.Open is { } open ? open.Listing.Number : 0;
        var leader = _parties.GetPartyByMemberId(pid)?.LeaderId ?? pid;
        if (!_byLeader.TryGetValue(leader, out var listing)) return new MineView(0, 0, ownAsk, []);
        var lines = new List<MineLine>(PartyData.MaxMembers + MaxAsksPerListing);
        foreach (var line in listing.Lines)
        {
            if (!line.Online) continue;
            lines.Add(new MineLine(line.Pid == listing.Leader ? (byte)0 : listing.Hidden.Contains(line.Pid) ? (byte)3 : (byte)1, 0, line.Name, line.Class, line.Level));
        }

        if (leader == pid)
        {
            foreach (var ask in listing.Asks)
                if (_host.Find(ask.Pid) is { } asker) lines.Add(new MineLine(2, ask.Number, asker.Name, asker.Class, asker.Level));
        }

        return new MineView(listing.Number, listing.Target.Number, ownAsk, lines);
    }

    /// <summary>The window asks at most 60 times a minute for each account</summary>
    public bool AllowGet(Guid account)
    {
        if (!Enabled || !RoomForAccount(account)) return false;
        var limits = LimitsOf(account);
        var now = Now;
        if (now - limits.GetStart >= Ms(GetWindow)) (limits.GetStart, limits.Gets) = (now, 0);
        return ++limits.Gets <= GetsPerWindow;
    }

    /// <summary>A click on an ask that ended less than a minute ago is gone, not abuse; else the answer the caller has</summary>
    private FinderResult Late(uint number, long now, FinderCode otherwise) =>
        new(_ended.TryGetValue(number, out var at) && now - at < Ms(GoneFor) ? FinderCode.Gone : otherwise);

    private FinderResult Missing(uint number, long now) =>
        new(_ended.TryGetValue(number, out var at) && now - at < Ms(GoneFor) ? FinderCode.Gone : FinderCode.NotFound);

    private static void Trim(Queue<long> times, long now)
    {
        while (times.Count > 0 && now - times.Peek() >= Ms(AskWindow)) times.Dequeue();
    }

    // ---- what who looks sees ----------------------------------------------------------------------------------

    /// <summary>
    /// Whether this player sees the listing: the kingdom, the leader in the world and not hidden, and, for a boss, no war between the guilds
    /// of who looks and of an online member. A dungeon is shown: the copy is closed to others.
    /// </summary>
    private bool Seen(Listing listing, FinderPlayer viewer)
    {
        if (listing.Empire != viewer.Empire || !listing.Shown) return false;
        if (listing.Target.Kind != TargetKind.Boss || viewer.Guild is not { } mine) return true;
        var enemies = _host.EnemiesOf(mine);
        if (enemies.Count == 0) return true;
        foreach (var guild in listing.Guilds)
            if (guild is { } g && enemies.Contains(g)) return false;
        return true;
    }

    /// <summary>
    /// The listed parties for a target, newest first, as this player may see them. The list of a kingdom and a target is ready until something in
    /// a listing changes. A war is applied here, to who looks, so there is no list for each set of enemy guilds: the lists are at most one for
    /// each kingdom and target that has a listing, and one more cannot be asked for.
    /// </summary>
    public IReadOnlyList<PartyView> Parties(FinderPlayer viewer, ushort target)
    {
        if (!Enabled || target >= _targets.Count) return [];
        if (!_perTarget.ContainsKey(Key(viewer.Empire, target))) return []; // nothing is built, nothing is kept, for a target that has no listing
        if (!_pages.TryGetValue(Key(viewer.Empire, target), out var page)) _pages[Key(viewer.Empire, target)] = page = Build(viewer.Empire, target);
        if (viewer.Guild is not { } guild || _targets[target].Kind != TargetKind.Boss || _host.EnemiesOf(guild).Count == 0) return page;
        return AtWar(page, viewer);
    }

    /// <summary>Apart, so that the closure is made only when a war is on: the usual call allocates nothing</summary>
    private List<PartyView> AtWar(List<PartyView> page, FinderPlayer viewer) =>
        [.. page.Where(v => _listings.TryGetValue(v.Number, out var l) && Seen(l, viewer))];

    private List<PartyView> Build(EEmpire empire, ushort target)
    {
        var page = new List<PartyView>();
        foreach (var l in _listings.Values.Where(l => l.Empire == empire && l.Target.Number == target && l.Shown && !l.Full).OrderByDescending(l => l.Created).ThenByDescending(l => l.Number))
        {
            var members = new List<MemberView>(l.Lines.Length);
            foreach (var line in l.Lines)
            {
                if (!line.Online) continue;
                var named = line.Pid == l.Leader || (l.Told.Contains(line.Pid) && !l.Hidden.Contains(line.Pid));
                members.Add(new(named ? line.Name : null, line.Class, line.Level));
            }

            page.Add(new PartyView(l.Number, (byte)l.Offline, members));
        }

        return page;
    }

    private readonly HashSet<ushort> _cutWarned = [];

    /// <summary>The last drops worked out, by target, level and class: the tables and the rates change only with a restart. At most <see cref="MaxReadyDrops"/>; when full it starts again</summary>
    private readonly Dictionary<(ushort Target, byte Level, byte Class), FinderDrops> _readyDrops = [];

    public const int MaxReadyDrops = 64;

    /// <summary>How many times the drops were worked out and not found ready (for the tests)</summary>
    internal int DropsWorkedOut { get; private set; }

    /// <summary>
    /// The drops of a target at the level of this player, worked out now from the tables in memory (never a file): the level is the character's, never a
    /// field of a packet. A boss's rows come from the tables of its monster, a dungeon's from its prize and its monsters (<see cref="FinderDungeonDrops"/>). A target with more rows than fit is cut from the end, with one warning.
    /// The window asks at most 60 times a minute (<see cref="AllowGet"/>). The last 64 are kept ready: one worked out takes about 0.1 ms and 90 KB for 150 rows.
    /// </summary>
    public (FinderCode Code, FinderDrops? Drops) DropsOf(FinderPlayer me, ushort target)
    {
        if (!Enabled) return (FinderCode.Closed, null);
        var targets = _targets;
        if (target >= targets.Count) return (FinderCode.NoTarget, null);
        if (_readyDrops.TryGetValue((target, me.Level, me.Class), out var ready)) return (FinderCode.Ok, ready);
        var found = targets[target];
        var rows = found.Kind == TargetKind.Dungeon ? _host.DungeonDrops(found.Id, me.Level) : _host.Drops(found.Monster, me.Level);
        var drops = FinderDropList.Build(target, me.Level, me.Class, rows, _host.Item, _host.Lycan);
        DropsWorkedOut++;
        if (_readyDrops.Count >= MaxReadyDrops) _readyDrops.Clear();
        _readyDrops[(target, me.Level, me.Class)] = drops;
        if (drops.Cut > 0 && _cutWarned.Add(target)) _log?.LogWarning("Party finder: target {Target} has {Cut} drop rows more than the {Most} that fit; they are left out", target, drops.Cut, FinderDropList.MaxRows);
        return (FinderCode.Ok, drops);
    }

    /// <summary>One number for a kingdom and a target: a key that is boxed or hashed by nobody</summary>
    private static int Key(EEmpire empire, ushort target) => ((int)empire << 16) | target;

    private void Changed(Listing listing) => _pages.Remove(Key(listing.Empire, listing.Target.Number));

    // Buffers of Look: it runs for every listing every second, on the tick, so it makes no list, sort or array of its own
    private readonly List<MemberLine> _lines = new(PartyData.MaxMembers);
    private readonly List<uint?> _guilds = new(PartyData.MaxMembers);
    private readonly List<uint> _pids = [];

    /// <summary>Adds the line of one member to the buffers; true if he is online</summary>
    private bool AddLine(Listing listing, FinderPlayer? leader, uint id, string name)
    {
        var player = id == listing.Leader && leader is { } known ? known : _host.Find(id);
        if (player is { Visible: true } p)
        {
            _lines.Add(new(p.Pid, p.Name, p.Class, p.Level, true));
            _guilds.Add(p.Guild);
            return true;
        }

        _lines.Add(new(id, name, 0, 0, false));
        return false;
    }

    private bool InLines(uint pid)
    {
        foreach (var line in _lines)
            if (line.Pid == pid) return true;
        return false;
    }

    private void RemoveGone(HashSet<uint> set)
    {
        if (set.Count == 0) return;
        _pids.Clear();
        foreach (var pid in set)
            if (!InLines(pid)) _pids.Add(pid);
        foreach (var pid in _pids) set.Remove(pid);
    }

    /// <summary>Looks at the party of the listing now: who is online and who is not, the level of each, the guilds, whether it is full</summary>
    private void Look(Listing listing, FinderPlayer? leader, bool first)
    {
        var party = _parties.GetPartyByMemberId(listing.Leader);
        _lines.Clear();
        _guilds.Clear();
        var offline = 0;
        int total;
        if (party is null)
        {
            total = 1;
            if (!AddLine(listing, leader, listing.Leader, "")) offline++;
        }
        else
        {
            var members = party.Members;
            total = members.Count;
            for (var i = 0; i < members.Count; i++) // the leader first
                if (members[i].Id == listing.Leader && !AddLine(listing, leader, members[i].Id, members[i].Name)) offline++;
            for (var i = 0; i < members.Count; i++)
                if (members[i].Id != listing.Leader && !AddLine(listing, leader, members[i].Id, members[i].Name)) offline++;
        }

        // a member who left is not told any more and has no hidden name: if he comes back he is a new one
        RemoveGone(listing.Told);
        RemoveGone(listing.Hidden);
        var shown = _lines.Count > 0 && _lines[0].Pid == listing.Leader && _lines[0].Online;
        var full = total >= listing.Target.Room;
        // who joined or came back since the last look is told, once a minute at most
        if (!first)
        {
            foreach (var line in _lines)
                if (line.Online && !Online(listing, line.Pid)) Queue(line.Pid, FinderNoteKind.Listed, listing);
        }

        var same = _lines.Count == listing.Lines.Length && CollectionsMarshal.AsSpan(_lines).SequenceEqual(listing.Lines);
        if (!same || listing.Shown != shown || listing.Full != full || listing.Offline != offline) Changed(listing);
        if (!same) listing.Lines = _lines.ToArray(); // only when something changed: the usual look makes nothing
        if (!SameGuilds(listing.Guilds)) listing.Guilds = _guilds.ToArray();
        listing.Total = total;
        listing.Offline = offline;
        listing.Shown = shown;
        listing.Full = full;
        if (shown) listing.LeaderAwaySince = -1;
        else if (listing.LeaderAwaySince < 0) listing.LeaderAwaySince = Now;
    }

    private bool SameGuilds(uint?[] old)
    {
        if (old.Length != _guilds.Count) return false;
        for (var i = 0; i < old.Length; i++)
            if (old[i] != _guilds[i]) return false;
        return true;
    }

    private static bool Online(Listing listing, uint pid)
    {
        foreach (var line in listing.Lines)
            if (line.Pid == pid) return line.Online;
        return false;
    }

    // ---- ends -------------------------------------------------------------------------------------------------

    private void End(Listing listing, string reason, FinderCode asksGet)
    {
        foreach (var ask in listing.Asks.ToArray()) Remove(ask, asksGet, pair: false);
        _listings.Remove(listing.Number);
        _byLeader.Remove(listing.Leader);
        _byAccount.Remove(listing.Account);
        var key = Key(listing.Empire, listing.Target.Number);
        if (_perTarget.GetValueOrDefault(key) <= 1) _perTarget.Remove(key);
        else _perTarget[key]--;
        Changed(listing);
        if (!_perTarget.ContainsKey(key)) _pages.Remove(key); // no page for a target that has no listing
        var now = Now;
        if (_ended.Count < MaxEnded) _ended[listing.Number] = now;
        if (RoomForAccount(listing.Account)) LimitsOf(listing.Account).ListAfter = now + Ms(ListWait);
        foreach (var line in listing.Lines)
            if (line.Online) Queue(line.Pid, FinderNoteKind.Ended, listing);
        if (_log?.IsEnabled(LogLevel.Information) == true) _log.LogInformation("Party finder: listing {Number} ended: {Reason}", listing.Number, reason);
        Flush(now);
    }

    /// <summary>A full party leaves the list and its other asks end (it is in the list again if somebody leaves)</summary>
    private void FullEnd(Listing listing)
    {
        foreach (var ask in listing.Asks.ToArray()) Remove(ask, FinderCode.Full, pair: false);
        Changed(listing);
    }

    private void Remove(Ask ask, FinderCode? tell, bool pair)
    {
        _asks.Remove(ask.Number);
        ask.Listing.Asks.Remove(ask);
        Touch(ask.Listing.Leader, ask.Listing.Account);
        Touch(ask.Pid, ask.Account);
        var ended = Now;
        if (_ended.Count < MaxEnded) _ended[ask.Number] = ended; // a late click on it is gone, for a minute, as for a listing
        if (_accounts.TryGetValue(ask.Account, out var limits) && limits.Open == ask)
        {
            limits.Open = null;
            limits.AskEnded = ended;
        }

        if (pair && _pairs.Count < MaxPairs && ask.Listing.Account != ask.Account) _pairs[(ask.Account, ask.Listing.Account)] = Now + Ms(PairWait);
        if (tell is { } code) _host.AskEnded?.Invoke(ask.Pid, code);
    }

    // ---- the clock --------------------------------------------------------------------------------------------

    /// <summary>How many listings and asks one tick looks at: a round of the 1,000 that may exist is 40 ticks, a bit more than a second</summary>
    public const int PerTick = 25;

    private readonly List<Listing> _roundListings = [];
    private readonly List<Ask> _roundAsks = [];
    private int _cursorListings, _cursorAsks;
    private bool _inRound;

    /// <summary>True while a round has slices left (for the tests)</summary>
    internal bool InRound => _inRound;

    /// <summary>
    /// Every tick, a slice (<see cref="PerTick"/>) of a round that starts once a second: the ends of listings and asks, a new look at each party
    /// (who is online, the levels, who came back); at the end of the round the lines of chat that wait and, once a minute, the removal of what
    /// ended. The round copies the tables into buffers that stay: nothing is allocated for a round. Cheap when off.
    /// </summary>
    public void Update()
    {
        Push();
        if (!_inRound)
        {
            if (!Enabled && _listings.Count == 0) return;
            var start = Now;
            if (start < _nextUpdate) return;
            _nextUpdate = start + Ms(UpdateEvery);
            _roundListings.Clear();
            _roundListings.AddRange(_listings.Values);
            _roundAsks.Clear();
            _roundAsks.AddRange(_asks.Values);
            (_cursorListings, _cursorAsks, _inRound) = (0, 0, true);
        }

        var now = Now;
        var budget = PerTick;
        // what ended since the round began is not looked at
        while (budget > 0 && _cursorListings < _roundListings.Count)
        {
            var listing = _roundListings[_cursorListings++];
            if (!_listings.TryGetValue(listing.Number, out var live) || !ReferenceEquals(live, listing)) continue;
            Check(listing, now);
            budget--;
        }

        while (budget > 0 && _cursorAsks < _roundAsks.Count)
        {
            var ask = _roundAsks[_cursorAsks++];
            if (!_asks.TryGetValue(ask.Number, out var live) || !ReferenceEquals(live, ask)) continue;
            CheckAsk(ask, now);
            budget--;
        }

        if (_cursorListings < _roundListings.Count || _cursorAsks < _roundAsks.Count) return;
        _inRound = false;
        _roundListings.Clear();
        _roundAsks.Clear();
        Flush(now);
        if (now < _nextPurge) return;
        _nextPurge = now + Ms(PurgeEvery);
        Purge(now);
    }

    private void Check(Listing listing, long now)
    {
        if (!Enabled) { End(listing, "switched off", FinderCode.Closed); return; }
        var leader = _host.Find(listing.Leader);
        var party = _parties.GetPartyByMemberId(listing.Leader);
        if (party is not null && party.LeaderId != listing.Leader) { End(listing, "joined another party", FinderCode.Gone); return; }
        if (listing.HadParty && party is null) { End(listing, "the party ended", FinderCode.Gone); return; }
        if (party is not null) listing.HadParty = true;
        if (leader is { } l && (l.InPlace || l.RefusesParty)) { End(listing, l.InPlace ? "went into a copy" : "blocks requests", FinderCode.Gone); return; }
        if (now - listing.Created >= Ms(ListingLife)) { End(listing, "its 30 minutes", FinderCode.Gone); return; }
        Look(listing, leader, first: false);
        if (listing.LeaderAwaySince >= 0 && now - listing.LeaderAwaySince >= Ms(LeaderAway)) { End(listing, "the leader is away", FinderCode.Gone); return; }
        if (listing.Full) FullEnd(listing);
    }

    private void CheckAsk(Ask ask, long now)
    {
        if (now - ask.At >= Ms(AskLife)) { Remove(ask, FinderCode.TimedOut, pair: true); return; }
        var listing = ask.Listing;
        if (listing.Full) { Remove(ask, FinderCode.Full, pair: false); return; }
        // a change of map is "not in the world" for a moment, and the ask waits
        if (_host.Find(ask.Pid) is not { } asker) return;
        // his own doing: no text
        if (asker.InPlace || _byLeader.ContainsKey(ask.Pid) || _parties.GetPartyByMemberId(ask.Pid) is not null) { Remove(ask, null, pair: false); return; }
        if (!Seen(listing, asker)) Remove(ask, FinderCode.Gone, pair: false);
    }

    // ---- lines of chat ----------------------------------------------------------------------------------------

    private void Queue(uint pid, FinderNoteKind kind, Listing listing)
    {
        if (!_tells.TryGetValue(pid, out var tell))
        {
            if (_tells.Count >= MaxTells) return; // a line of chat is lost, never a limit
            _tells[pid] = tell = new Tell();
        }

        var leader = listing.Lines.Length > 0 ? listing.Lines[0].Name : "";
        (tell.Pending, tell.Kind, tell.Listing, tell.Target, tell.Leader) = (true, kind, listing.Number, listing.Target.Name, leader);
        tell.TargetEn = listing.Target.NameEn ?? listing.Target.Name;
    }

    private readonly List<uint> _idle = [];

    /// <summary>The lines that wait and may go: at most one a minute for each member, and what happened in between comes as it is then</summary>
    private void Flush(long now)
    {
        _idle.Clear();
        foreach (var (pid, tell) in _tells)
        {
            if (tell.Pending && tell.NextAt <= now)
            {
                tell.Pending = false;
                tell.NextAt = now + Ms(TellEvery);
                if (tell.Kind == FinderNoteKind.Listed)
                {
                    // the listing may have ended since: then the line that waits is the one of its end
                    if (!_listings.TryGetValue(tell.Listing, out var listing)) continue;
                    listing.Told.Add(pid);
                    Changed(listing);
                }

                _host.Tell(pid, new FinderNote(tell.Kind, tell.Target, tell.Leader, tell.TargetEn));
            }
            else if (!tell.Pending && tell.NextAt <= now) _idle.Add(pid);
        }

        foreach (var pid in _idle) _tells.Remove(pid);
    }

    // ---- what ended is removed --------------------------------------------------------------------------------

    /// <summary>How many purges a full table asked for (for the tests)</summary>
    internal int FullPurges { get; private set; }

    private long _lastFullPurge = long.MinValue / 2;

    /// <summary>A full table asks for a purge: at most once a second, so that a flood of requests does not make a scan of the tables for each</summary>
    private void PurgeFull(long now)
    {
        if (now - _lastFullPurge < Ms(UpdateEvery)) return;
        _lastFullPurge = now;
        FullPurges++;
        Purge(now);
    }

    /// <summary>Removes what ended: numbers kept for "gone", waits between two accounts, accounts with no limit running. What still runs stays</summary>
    private void Purge(long now)
    {
        foreach (var (number, at) in _ended.ToArray())
            if (now - at >= Ms(GoneFor)) _ended.Remove(number);
        foreach (var (pair, until) in _pairs.ToArray())
            if (until <= now) _pairs.Remove(pair);
        foreach (var (account, limits) in _accounts.ToArray())
        {
            Trim(limits.AskTimes, now);
            if (limits.Open is null && limits.AskTimes.Count == 0 && limits.ListAfter <= now && now - limits.GetStart >= Ms(GetWindow)) _accounts.Remove(account);
        }
    }
}

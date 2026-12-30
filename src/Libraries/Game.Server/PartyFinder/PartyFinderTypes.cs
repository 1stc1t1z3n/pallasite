using Pallasite.API.Core.Models;
using Pallasite.Game.Services;
using Pallasite.API.Game.Types;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PartyFinding;

/// <summary>
/// The answer to a listing, an ask or an accept. A closed list like the market's: below 100 done, 100 closed, then one for each refusal.
/// Numbers are never reused (they are in the packets that come with PF-02).
/// </summary>
internal enum FinderCode : ushort
{
    Ok = 0,
    Closed = 100,

    /// <summary>No such number, or one of another kingdom, or hidden by a war: the same answer. It counts as abuse (an invented number)</summary>
    NotFound = 101,

    /// <summary>It ended less than a minute ago: an honest late click, which does not count as abuse</summary>
    Gone = 102,

    /// <summary>Whatever is of the leader (a duel, a fight, too many asks) or a table that is full: one answer</summary>
    TryLater = 103,
    InParty = 104,
    LeaderOnly = 105,

    /// <summary>The target is not in the catalogue. It counts as abuse</summary>
    NoTarget = 106,
    InPlace = 107,
    LevelRange = 108,
    Full = 109,
    Blocks = 110,
    Busy = 111,
    Fighting = 112,
    AlreadyListed = 113,
    ListWait = 114,
    AskOpen = 115,
    AskLimit = 116,
    PairWait = 117,
    OwnListing = 118,
    LevelGap = 119,
    NotHere = 120,
    NotListed = 121,
    DifferentEmpire = 122,

    /// <summary>The leader accepts and the one who asked cannot join: one answer, whatever the reason, so that his state is not told</summary>
    NotNow = 123,

    /// <summary>A kind, a page or a field that means nothing: counts as abuse, like an invented number</summary>
    BadRequest = 124,

    // how an ask ends, told to who asked
    Refused = 130,
    TimedOut = 131,
    Withdrawn = 132,
}

/// <summary>The answer. <see cref="Name"/> is the member the refusal is about, when it is one</summary>
internal readonly record struct FinderResult(FinderCode Code, uint Number = 0, string? Name = null)
{
    public bool Ok => Code == FinderCode.Ok;

    /// <summary>A number or a target that never existed counts against the connection (section 6); a refusal by the rules or a late click does not</summary>
    public bool CountsAsAbuse => Code is FinderCode.NotFound or FinderCode.NoTarget or FinderCode.BadRequest;
}

/// <summary>What the finder knows of a player now: read from the player on the tick, never kept</summary>
/// <param name="Visible">In the world and not hidden by a skill or by the staff: what is not, counts as offline</param>
/// <param name="Busy">Why <c>WhyNot(Activity.FindParty)</c> says no, if it does</param>
internal readonly record struct FinderPlayer(uint Pid, Guid Account, string Name, byte Class, byte Level, EEmpire Empire, uint? Guild, bool Visible,
    bool InPlace, bool Fighting, bool RefusesParty, Reason? Busy);

internal enum FinderNoteKind : byte
{
    /// <summary>The party is listed, or he joined or came back to one that is</summary>
    Listed,
    Ended,
}

/// <summary>The line of chat a member reads</summary>
internal readonly record struct FinderNote(FinderNoteKind Kind, string Target, string Leader, string TargetEn = "");

/// <summary>A line of <see cref="MineView"/>: kind 0 leader, 1 member, 2 asks to join, 3 member with the name hidden. The number is the ask's, 0 for a member</summary>
internal readonly record struct MineLine(byte Kind, uint Number, string Name, byte Class, byte Level);

/// <summary>What a player reads of his own party's listing: its number and target (0: not listed), the listing of his own open ask, the members and, for the leader, the asks</summary>
internal sealed record MineView(uint Listing, ushort Target, uint OwnAsk, IReadOnlyList<MineLine> Lines);

/// <summary>A member of a listed party as the others see it: the name is null when he hid it, or was not told yet</summary>
internal readonly record struct MemberView(string? Name, byte Class, byte Level);

/// <summary>A listed party as the window shows it: the leader first, the online ones, and how many more are offline</summary>
internal sealed record PartyView(uint Number, byte Offline, IReadOnlyList<MemberView> Members);

/// <summary>What the finder needs from the rest of the server: plain delegates, so that it runs the same with a false clock and no world</summary>
internal sealed class FinderHost
{
    /// <summary>Game:Lycan:Enabled, for what a class can use of a target's drops</summary>
    public bool Lycan { get; init; }

    /// <summary>The player now, or null if he is not in the world (a change of map is that too)</summary>
    public required Func<uint, FinderPlayer?> Find { get; init; }

    /// <summary>The guilds at war with this one, now</summary>
    public required Func<uint, IReadOnlyList<uint>> EnemiesOf { get; init; }

    /// <summary>The way into a party that an accepted invitation takes too (<see cref="PartyRules.Admit"/>)</summary>
    public required Func<uint, uint, PartyJoinError> Admit { get; init; }

    /// <summary>The catalogue: asked once, when the maps are loaded (<see cref="PartyFinder.Load"/>)</summary>
    public required Func<IReadOnlyList<FinderTarget>> Targets { get; init; }

    /// <summary>What a monster drops for a player of this level (<see cref="DropChances.Rows"/>): in memory, no file is read</summary>
    public required Func<uint, byte, IEnumerable<DropRow>> Drops { get; init; }

    /// <summary>What a dungeon gives for a player of this level, by its id: its prize and what its monsters drop (<see cref="FinderDungeonDrops"/>); none when the file is gone</summary>
    public Func<string, byte, IEnumerable<DropRow>> DungeonDrops { get; init; } = (_, _) => [];

    /// <summary>The data of an item, for the order of the rows</summary>
    public required Func<uint, ItemData?> Item { get; init; }

    /// <summary>A line of chat for a member</summary>
    public required Action<uint, FinderNote> Tell { get; init; }

    /// <summary>An ask ended: who asked is told why (a <c>Reply</c> with request 0, with the packets)</summary>
    public Action<uint, FinderCode>? AskEnded { get; init; }

    /// <summary>What a player now reads of his party's listing and his own ask, pushed to him without his asking (the leader: a request came, was taken back or lapsed; the asker: it was answered). A client that does not know the finder's packets gets nothing</summary>
    public Action<uint, MineView>? Mine { get; init; }
}

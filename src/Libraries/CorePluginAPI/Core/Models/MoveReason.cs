namespace Pallasite.API.Core.Models;

/// <summary>
/// Why an item or yang changed hands. The numbers are stored in the movement log and never change: a new reason takes
/// a new number, an old one is never reused.
/// </summary>
public enum MoveReason : short
{
    /// <summary>A change made outside any <see cref="MoveScope"/>: a flow that forgot to say why (tests fail on it)</summary>
    Unspecified = 0,

    /// <summary>From the ground to a player (the first line of an item that a monster dropped: it had none before)</summary>
    PickedUp = 1,

    /// <summary>From a player to the ground</summary>
    Dropped = 2,

    ShopBought = 3,
    ShopSold = 4,
    Trade = 5,

    /// <summary>The item was improved (new vnum, sockets or bonuses) and what was used up</summary>
    UpgradeSuccess = 6,

    /// <summary>The item was destroyed by an upgrade that failed</summary>
    UpgradeFailed = 7,

    /// <summary>Consumed: potions, arrows (written as totals, see <see cref="MoveScope"/>)</summary>
    Used = 8,

    Quest = 9,
    GmCommand = 10,
    Expired = 11,
    CharacterDeleted = 12,

    /// <summary>Two stacks joined (a stack moved over another of its kind, up to the maximum)</summary>
    StackMerged = 13,

    /// <summary>The player destroyed the item</summary>
    Destroyed = 14,

    /// <summary>Yang from the ground to a player (written as totals)</summary>
    YangPickedUp = 16,

    /// <summary>Yang from a player to the ground</summary>
    YangDropped = 17,

    /// <summary>A command every player may use (no permission needed) moved something</summary>
    PlayerCommand = 18,

    /// <summary>An item from a player's bag into the storage of the account (S2-60)</summary>
    StorageDeposit = 19,

    /// <summary>An item from the storage of the account into a player's bag (S2-60)</summary>
    StorageWithdraw = 20,

    /// <summary>Part of a stack moved to its own slot: the new stack points to the one it came from</summary>
    StackSplit = 21,

    /// <summary>Sold in a private shop: the item from the seller to the buyer, and the yang the other way</summary>
    PrivateShop = 22,

    /// <summary>Only for the economy meter (not written in the log): what a monster's death makes, items and yang, on the ground</summary>
    MobDrop = 23,

    /// <summary>Only for the economy meter: what stayed on the ground until its time ended, nobody picked it up</summary>
    GroundExpired = 24,

    /// <summary>The bag was sorted (S2-67): the stacks of one item that were joined. Moving items between cells writes no line; one operation for the whole sort</summary>
    BagSorted = 25,

    /// <summary>The account was erased (S2-64): what its characters and its storage held is gone</summary>
    AccountDeleted = 26,

    /// <summary>Put on the player market: the item leaves the bag for a listing, and the listing fee leaves the yang</summary>
    MarketListed = 27,

    /// <summary>Taken off the market by the seller: the item back in the bag, and the fee back when it was within the first minute</summary>
    MarketWithdrawn = 28,

    /// <summary>Collected from the Market Box: the item from the box to the bag</summary>
    MarketCollected = 29,

    /// <summary>Bought on the player market: the item from the market to the buyer (bag, or box), the price out of the buyer's yang</summary>
    MarketBought = 30,

    /// <summary>Yang collected from the Market Box into the character</summary>
    MarketYangCollected = 31,

    /// <summary>A box opened (S2-68): the box leaves, its prizes come, all with the ids, in one operation. Counts in the economy (the prizes are made here)</summary>
    BoxOpened = 32,

    /// <summary>The price of a journey with a teleporter (an NPC): yang that leaves the game</summary>
    TeleporterPrice = 33,

    /// <summary>The fee of founding a guild: yang that leaves the game</summary>
    GuildFounded = 34,

    /// <summary>The fee of opening the storage the first time: yang that leaves the game</summary>
    StorageFee = 35,

    /// <summary>A refine that failed and left the item as it was or one level down: the materials, the scroll and the yang are gone, the item is not. Not a success, and not a destruction of the item</summary>
    UpgradeKept = 36,

    /// <summary>A fish caught (docs/design/items/fishing.md): the fish is made here, the bait on the rod is used up, in one operation. Counts in the economy (the fish is made here)</summary>
    Fished = 37,

    /// <summary>The yang a member pays to refill the guild's spirit: yang that leaves the game</summary>
    GuildSpirit = 38,

    /// <summary>A stack of raw ore that a dig made on the ground (docs/design/items/mining.md). Counts in the economy: the ore is made here</summary>
    Mined = 39,

    /// <summary>A smelting (docs/design/items/mining.md): the ore, the spirit stone and the yang are used up and the refined ore is made, in one operation</summary>
    Smelted = 40,

    /// <summary>From a player to the ground at his death, for his negative rank (docs/design/combat/pvp-modes.md): all the items of a death in one operation</summary>
    DroppedAtDeath = 41,

    /// <summary>The yang and the rings of an engagement or a divorce (docs/design/social/marriage.md): the yang leaves the game, the rings are made and used up here</summary>
    Marriage = 42,

    /// <summary>A piece of equipment taken apart by the Alchemist (docs/design/items/alchemist.md): the piece is destroyed and the fragments, if any, are made, in one operation</summary>
    Dismantled = 43,

    /// <summary>The Alchemist made an energy crystal, or failed: the fragments and the yang go</summary>
    Crystal = 44,

    /// <summary>Brewing: the herbs, the bottles and the yang go, the drinks come</summary>
    Brewed = 45,

    /// <summary>The gift a guest gets at the end of a wedding (docs/design/social/marriage.md)</summary>
    WeddingGift = 46,

    /// <summary>The prize of the quiz event (docs/design/events/quiz-event.md)</summary>
    QuizPrize = 47,

    /// <summary>The price of a plot of guild land (docs/design/guilds/guild-land.md): yang that leaves the game</summary>
    GuildLand = 48,

    /// <summary>The yang and materials of a building on a guild's plot (docs/design/guilds/guild-land.md): they leave the game</summary>
    GuildBuilding = 49,

    /// <summary>A member's yang put into the guild's money (docs/design/guilds/guild-land.md); it stays in the game</summary>
    GuildDeposit = 50,

    /// <summary>The owner's withdrawal of the guild's money</summary>
    GuildWithdraw = 51,

    /// <summary>The money of a guild that was removed with it (the erasure of its last member's account, the staff): yang that leaves the game</summary>
    GuildRemoved = 52,

    /// <summary>A guild's tenth of a stranger's fee at its smith: only in the meter, so that the part that stays is not counted as destroyed</summary>
    GuildShare = 53,

    /// <summary>A scroll of return took its mark, or lost the mark of a place that is gone: the scroll stays where it was, with other sockets</summary>
    ReturnScrollMarked = 54,
}

/// <summary>Who and why of a change: kept with each queued write and written with it in the movement log</summary>
public sealed class MoveTag
{
    internal MoveTag(MoveReason reason, Guid operationId, bool aggregated, Guid relatedItemId = default)
    {
        Reason = reason;
        OperationId = operationId;
        Aggregated = aggregated;
        RelatedItemId = relatedItemId;
    }

    public MoveReason Reason { get; }

    /// <summary>Joins the lines of one trade, one upgrade, one purchase (empty for the totals)</summary>
    public Guid OperationId { get; }

    /// <summary>Written as a total per player and minute, not one line per change</summary>
    public bool Aggregated { get; }

    /// <summary>The item the one of this line was split from, when there is one</summary>
    public Guid RelatedItemId { get; init; }
}

/// <summary>
/// The reason of the item and yang changes a flow queues, carried to the write-behind queue (which writes the movement
/// log in the transaction of the change). Open it where the flow starts: <c>using var _ = MoveScope.Begin(MoveReason.Trade);</c>.
/// Everything queued inside it (also after an await) carries the reason and one operation id. The changes that are
/// only a bag slot, equipment or shortcut move are not movements and need no scope.
/// </summary>
public static class MoveScope
{
    private static readonly AsyncLocal<MoveTag?> Tag = new();
    private static readonly Dictionary<MoveReason, MoveTag> Shared = new()
    {
        [MoveReason.Used] = new MoveTag(MoveReason.Used, Guid.Empty, true),
        [MoveReason.YangPickedUp] = new MoveTag(MoveReason.YangPickedUp, Guid.Empty, true),
    };

    [ThreadStatic] private static MoveTag? _now;

    /// <summary>The tag of the flow that calls (null: none was opened)</summary>
    public static MoveTag? Current => _now ?? Tag.Value;

    /// <summary>
    /// Like <see cref="Begin(MoveReason)"/> for a flow with no await inside (the compiler refuses one: a ref struct):
    /// for the hot paths, because the totals reasons then allocate nothing (an AsyncLocal does at every change).
    /// </summary>
    public static NowScope BeginNow(MoveReason reason)
    {
        var previous = _now;
        _now = Shared.TryGetValue(reason, out var shared) ? shared : new MoveTag(reason, Guid.NewGuid(), false);
        return new NowScope(previous);
    }

    /// <summary>Like <see cref="Begin"/>, but keeps the scope of the flow that called when there is one (a helper used by many flows)</summary>
    public static Scope BeginIfNone(MoveReason reason) => Tag.Value is { } current ? new Scope(current) : Begin(reason);

    /// <summary>Opens the scope; dispose it (or leave the method) to restore the one outside. The totals reasons share one tag (no new tag per call; setting the AsyncLocal still allocates a little, as any change of the execution context does).</summary>
    public static Scope Begin(MoveReason reason)
    {
        var previous = Tag.Value;
        Tag.Value = Shared.TryGetValue(reason, out var shared) ? shared : new MoveTag(reason, Guid.NewGuid(), false);
        return new Scope(previous);
    }

    /// <summary>Like <see cref="Begin(MoveReason)"/> for a reason that is normally a total, but one line per change (with the item id)</summary>
    public static Scope BeginWithLines(MoveReason reason)
    {
        var previous = Tag.Value;
        Tag.Value = new MoveTag(reason, Guid.NewGuid(), false);
        return new Scope(previous);
    }

    /// <summary>Like <see cref="Begin(MoveReason)"/>, for the item that was split from <paramref name="relatedItemId"/> (empty: none)</summary>
    public static Scope Begin(MoveReason reason, Guid relatedItemId)
    {
        if (relatedItemId == Guid.Empty) return Begin(reason);
        var previous = Tag.Value;
        Tag.Value = new MoveTag(reason, Guid.NewGuid(), false, relatedItemId);
        return new Scope(previous);
    }

    public readonly ref struct NowScope(MoveTag? previous)
    {
        private readonly MoveTag? _previous = previous;
        public void Dispose() => _now = _previous;
    }

    public readonly record struct Scope(MoveTag? Previous) : IDisposable
    {
        public void Dispose() => Tag.Value = Previous;
    }
}

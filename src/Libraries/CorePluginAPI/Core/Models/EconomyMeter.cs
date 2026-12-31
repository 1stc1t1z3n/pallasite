using System.Diagnostics.Metrics;

namespace Pallasite.API.Core.Models;

/// <summary>
/// The economy in numbers (BAL-07, docs/design/characters/game-loop-and-balance.md, section 5.4): the yang and the items that are
/// created and destroyed, by <see cref="MoveReason"/>. The count is only totals in arrays of a fixed size: adding
/// is one <see cref="Interlocked.Add(ref long, long)"/>, with no allocation, so the tick can do it. The meter reads them
/// when it is scraped.
/// <para>
/// What is created or destroyed: the movement log's lines with no owner before (created) or after (destroyed), counted when
/// the batch that wrote them is committed; what only passes from one player to another (a trade, a private shop) is
/// neither, only what is left over in the operation (the fee). The ground belongs to the supply: what a monster
/// makes is counted at its death (<see cref="MoveReason.MobDrop"/>), what nobody picks up when its time ends is
/// destroyed (<see cref="MoveReason.GroundExpired"/>), and what a player drops and another picks up is not counted.
/// </para>
/// </summary>
public static class EconomyMeter
{
    private const int Slots = 64;
    private static readonly long[] YangIn = new long[Slots];
    private static readonly long[] YangOut = new long[Slots];
    private static readonly long[] ItemsIn = new long[Slots];
    private static readonly long[] ItemsOut = new long[Slots];
    private static readonly string[] Names = NamesOfReasons();

    private static string[] NamesOfReasons()
    {
        var names = new string[Slots];
        foreach (var reason in Enum.GetValues<MoveReason>()) names[(int)reason] = reason.ToString();
        return names;
    }

    private static Func<long>? _online;

    /// <summary>Off only to measure what the count costs</summary>
    public static bool Enabled { get; set; } = true;

    /// <summary>The game server tells how to add the yang of the players who are online (the meter reads it from the scrape thread)</summary>
    public static void SetOnlineYang(Func<long> online) => _online = online;

    /// <summary>Yang made (positive) or destroyed (negative) for this reason</summary>
    public static void Yang(MoveReason reason, long delta) => Add(delta, YangIn, YangOut, reason);

    /// <summary>Items (units, not stacks) made (positive) or destroyed (negative) for this reason</summary>
    public static void Items(MoveReason reason, long delta) => Add(delta, ItemsIn, ItemsOut, reason);

    /// <summary>The total so far (for the tests)</summary>
    public static long Total(bool yang, bool created, MoveReason reason) =>
        Volatile.Read(ref (yang ? created ? YangIn : YangOut : created ? ItemsIn : ItemsOut)[Slot(reason)]);

    /// <summary>The reasons whose yang or items cannot be told one by one: what a flow moves between two players</summary>
    public static bool IsTransfer(MoveReason reason) => reason is MoveReason.Trade or MoveReason.PrivateShop;

    /// <summary>
    /// The reasons that only move or reshape what exists, so they are neither made nor destroyed (and a player cannot make the
    /// gross numbers grow with them): the ground (the ground is part of the supply) and the stacks and the storage of the account.
    /// One list: the ledger leaves these out
    /// </summary>
    public static bool IsMoveOnly(MoveReason reason) => reason is
        MoveReason.Dropped or MoveReason.DroppedAtDeath or MoveReason.PickedUp or MoveReason.YangDropped or MoveReason.YangPickedUp
        or MoveReason.StackMerged or MoveReason.StackSplit or MoveReason.StorageDeposit or MoveReason.StorageWithdraw
        or MoveReason.BagSorted
        // the market: an item in a listing or in the box still exists; the yang of a sale waits in the box of the seller. What leaves
        // the game (the fees) and what is given back is told on its own, by the flow, with <see cref="Yang"/>
        or MoveReason.MarketListed or MoveReason.MarketWithdrawn or MoveReason.MarketCollected or MoveReason.MarketBought
        or MoveReason.MarketYangCollected
        // the guild's money is still in the game
        or MoveReason.GuildDeposit or MoveReason.GuildWithdraw;

    private static int Slot(MoveReason reason) => (uint)reason < Slots ? (int)reason : 0;

    private static void Add(long delta, long[] made, long[] lost, MoveReason reason)
    {
        if (delta == 0 || !Enabled) return;
        if (delta > 0) Interlocked.Add(ref made[Slot(reason)], delta);
        else Interlocked.Add(ref lost[Slot(reason)], -delta);
    }

    private static IEnumerable<Measurement<long>> Read(long[] totals)
    {
        for (var i = 0; i < Slots; i++)
        {
            var total = Volatile.Read(ref totals[i]);
            if (total != 0) yield return new Measurement<long>(total, new KeyValuePair<string, object?>("reason", Names[i] ?? i.ToString()));
        }
    }

    /// <summary>Puts the counters in a meter (once, at the start of the server)</summary>
    public static void Register(Meter meter)
    {
        ArgumentNullException.ThrowIfNull(meter);
        meter.CreateObservableCounter("YangCreated", () => Read(YangIn), "yang", "Yang made, by reason");
        meter.CreateObservableCounter("YangDestroyed", () => Read(YangOut), "yang", "Yang destroyed, by reason (a fee is destroyed; what passes between players is not)");
        meter.CreateObservableCounter("ItemsCreated", () => Read(ItemsIn), "items", "Items made (units), by reason");
        meter.CreateObservableCounter("ItemsDestroyed", () => Read(ItemsOut), "items", "Items destroyed (units), by reason");
        meter.CreateObservableGauge("YangOnline", () => _online?.Invoke() ?? 0, "yang",
            "Yang of the players who are online now; the ones offline are not in it (the whole supply is a query to the database)");
    }
}

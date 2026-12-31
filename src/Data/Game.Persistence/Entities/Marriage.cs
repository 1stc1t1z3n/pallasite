using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pallasite.Game.Persistence.Entities;

/// <summary>The two states a pair can be saved in; a pair that is neither is not a row (docs/design/social/marriage.md)</summary>
public enum MarriageState : byte
{
    /// <summary>Not a state of a row; the value of a pair that is not saved</summary>
    None = 0,

    /// <summary>Engaged: the costs are paid. It is also the state while the ceremony runs</summary>
    Engaged = 1,

    /// <summary>Married by the Wedding Planner</summary>
    Married = 2
}

/// <summary>What a unit of the write-behind queue does to a pair (<see cref="Pallasite.Game.Persistence.WriteBehindQueue.ChangePair"/>)</summary>
public enum PairChangeKind : byte
{
    /// <summary>Not a change</summary>
    None = 0,

    /// <summary>A new row, engaged</summary>
    Engage = 1,

    /// <summary>The engaged row becomes married</summary>
    Marry = 2,

    /// <summary>The row goes</summary>
    Divorce = 3,

    /// <summary>The ceremony of an engaged row starts: it has until the given time</summary>
    Ceremony = 4,

    /// <summary>A ceremony that ended with no wedding: the engaged row goes, and what is owed to each is noted (<see cref="MarriageRefund"/>)</summary>
    Annul = 5,

    /// <summary>One owed row is paid and goes</summary>
    Claim = 6,

    /// <summary>A hall that stood empty: the engaged row loses its ceremony time, and nothing else</summary>
    Vacate = 7
}

/// <summary>
/// What a lost ceremony owes to one character (docs/design/social/marriage.md): written in the unit that deletes the pair, and deleted in the unit that pays it,
/// so it is paid once, whoever is in the game and whatever stops in between
/// </summary>
public class MarriageRefund
{
    public uint Id { get; set; }
    public uint PlayerId { get; set; }

    /// <summary>The yang to give back (0 for the ring)</summary>
    public long Yang { get; set; }

    /// <summary>True: a Wedding Ring turns back into an Engagement Ring</summary>
    public bool Ring { get; set; }

    /// <summary>Noted because the other one was deleted: whether it is given is the game's option, looked at when it is paid</summary>
    public bool FromDeletion { get; set; }

    public Player Player { get; set; } = null!;

    /// <summary>
    /// Takes away the row of a ceremony that will not happen and notes what it owes to <paramref name="owedTo"/>: his ring back, and the yang to the one
    /// who paid it. Nothing is noted unless this delete is the one that removed the row, so two that do this at the same moment note it once. In the
    /// caller's transaction; the caller saves
    /// </summary>
    internal static async Task RemoveAndOweAsync(GameDbContext db, Marriage lost, IReadOnlyList<uint> owedTo, bool fromDeletion, CancellationToken token = default)
    {
        var removed = await db.Marriages.Where(x => x.Id == lost.Id && x.State == MarriageState.Engaged && x.CeremonyUntil != null).ExecuteDeleteAsync(token);
        if (removed != 1) return;
        foreach (var one in owedTo)
        {
            db.MarriageRefunds.Add(new MarriageRefund { PlayerId = one, Ring = true, FromDeletion = fromDeletion });
            if (lost.PaidYang > 0 && lost.AskerId == one) db.MarriageRefunds.Add(new MarriageRefund { PlayerId = one, Yang = lost.PaidYang, FromDeletion = fromDeletion });
        }
    }

    /// <summary>
    /// Before characters are deleted: a pair whose wedding is booked or going on loses it with them, so the one who stays is owed what a lost ceremony
    /// owes. In the transaction that deletes; the caller saves
    /// </summary>
    internal static async Task OweThoseLeftAsync(GameDbContext db, List<uint> deleted, CancellationToken token = default)
    {
        foreach (var lost in await db.Marriages.AsNoTracking().Where(x => x.State == MarriageState.Engaged && x.CeremonyUntil != null &&
                     (deleted.Contains(x.LowPlayerId) || deleted.Contains(x.HighPlayerId))).ToListAsync(token))
        {
            await RemoveAndOweAsync(db, lost, [.. new[] { lost.LowPlayerId, lost.HighPlayerId }.Where(x => !deleted.Contains(x))], fromDeletion: true, token);
        }
    }

    internal static void Configure(EntityTypeBuilder<MarriageRefund> builder)
    {
        builder.HasOne(x => x.Player).WithMany().HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => x.PlayerId);
    }
}

/// <summary>
/// A pair of characters (docs/design/social/marriage.md): one row for the two. The lower character id is always <see cref="LowPlayerId"/>.
/// It goes with either character (cascade), so deleting a character or an account deletes it. A character is in one row at most: each column is
/// unique, and the other half (a character that is Low in one row and High in another) is checked by the one unit that writes a pair, which holds both
/// characters.
/// </summary>
public class Marriage
{
    /// <summary>The most <see cref="FightUnits"/> can hold: the largest cap (40) of the points, in units of 1,000,000</summary>
    public const long MaxFightUnits = 40_000_000;

    public uint Id { get; set; }
    public uint LowPlayerId { get; set; }
    public uint HighPlayerId { get; set; }
    public MarriageState State { get; set; }

    /// <summary>When the pair was engaged (UTC); the days of the love points count from it</summary>
    public DateTime EngagedAt { get; set; }

    public DateTime? MarriedAt { get; set; }

    /// <summary>Set from the start of the ceremony until the wedding. A row that has it with no ceremony open is annulled</summary>
    public DateTime? CeremonyUntil { get; set; }

    /// <summary>Who asked for the engagement, and the yang he paid for it: what a lost ceremony gives back</summary>
    public uint AskerId { get; set; }

    public long PaidYang { get; set; }

    /// <summary>What the pair gained fighting together, 0 to <see cref="MaxFightUnits"/></summary>
    public long FightUnits { get; set; }

    /// <summary>The day (server clock, UTC, <see cref="DateOnly.DayNumber"/>) <see cref="FightDayUnits"/> counts</summary>
    public int FightDay { get; set; }

    /// <summary>What of <see cref="FightUnits"/> was gained on <see cref="FightDay"/>: what the daily limit looks at</summary>
    public long FightDayUnits { get; set; }

    public Player LowPlayer { get; set; } = null!;
    public Player HighPlayer { get; set; } = null!;

    /// <summary>The new row of two characters, in order, engaged at <paramref name="now"/></summary>
    public static Marriage Engage(uint a, uint b, DateTime now)
    {
        if (a == b) throw new ArgumentException("A character cannot marry himself", nameof(b));
        return new Marriage { LowPlayerId = Math.Min(a, b), HighPlayerId = Math.Max(a, b), State = MarriageState.Engaged, EngagedAt = now };
    }

    /// <summary>The other one of the pair</summary>
    public uint PartnerOf(uint playerId) => playerId == LowPlayerId ? HighPlayerId : LowPlayerId;

    internal static void Configure(EntityTypeBuilder<Marriage> builder, DatabaseFacade database)
    {
        builder.HasOne(x => x.LowPlayer).WithMany().HasForeignKey(x => x.LowPlayerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(x => x.HighPlayer).WithMany().HasForeignKey(x => x.HighPlayerId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => x.LowPlayerId).IsUnique();
        builder.HasIndex(x => x.HighPlayerId).IsUnique();
    }
}

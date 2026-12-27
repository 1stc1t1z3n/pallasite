using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pallasite.Game.Persistence.Entities;

/// <summary>The two states a pair can be saved in; a pair that is neither is not a row (docs/design/marriage.md)</summary>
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
    Divorce = 3
}

/// <summary>
/// A pair of characters (docs/design/marriage.md): one row for the two. The lower character id is always <see cref="LowPlayerId"/>.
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

    /// <summary>Set while the ceremony copy is open. A row that still has it at the start of the server is deleted</summary>
    public DateTime? CeremonyUntil { get; set; }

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

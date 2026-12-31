using Pallasite.Game.Persistence.Entities;

namespace Pallasite.Game.Marriages;

/// <summary>
/// The pair of an online character, as the tick sees it (docs/design/social/marriage.md): built when he enters the game, dropped when he leaves. It holds no
/// player object, only ids and numbers, so a partner who leaves leaves nothing behind. The row in the database is the owner; this is its copy.
/// </summary>
public sealed class MarriageView(uint rowId, uint partnerId, string partnerName, MarriageState state, DateTime engagedAt, long fightUnits)
{
    public uint RowId { get; } = rowId;
    public uint PartnerId { get; } = partnerId;
    public string PartnerName { get; set; } = partnerName;
    public MarriageState State { get; set; } = state;
    public DateTime EngagedAt { get; } = engagedAt;
    public long FightUnits { get; set; } = fightUnits;

    /// <summary>The day <see cref="FightDayUnits"/> counts, and what was gained on it (the daily limit)</summary>
    public int FightDay { get; set; }

    public long FightDayUnits { get; set; }

    /// <summary>When the ceremony of an engaged pair ends; null before it starts and after the wedding</summary>
    public DateTime? CeremonyUntil { get; set; }

    /// <summary>When they married; null while engaged</summary>
    public DateTime? MarriedAt { get; set; }

    /// <summary>The row as the rules read it (the ids in order, the state and the day of the engagement)</summary>
    public Marriage ToRow(uint selfId)
    {
        var row = Marriage.Engage(selfId, PartnerId, EngagedAt);
        row.Id = RowId;
        row.State = State;
        row.FightUnits = FightUnits;
        row.MarriedAt = MarriedAt;
        return row;
    }

    /// <summary>The love points now</summary>
    public int Points(DateTime now, bool feather = false, MarriageOptions? options = null) => MarriageRules.LovePoints(EngagedAt, FightUnits, now, feather, options);
}

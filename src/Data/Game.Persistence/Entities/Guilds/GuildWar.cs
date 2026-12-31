using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pallasite.Game.Persistence.Entities.Guilds;

public enum GuildWarStatus : byte
{
    /// <summary>One leader asked, the other has not answered</summary>
    Declared = 0,

    /// <summary>Accepted; the war starts at <see cref="GuildWar.StartsAt"/></summary>
    Waiting = 1,

    /// <summary>Running until <see cref="GuildWar.EndsAt"/></summary>
    OnWar = 2,

    /// <summary>Finished; kept for the history and the repeat rule of the ladder</summary>
    Ended = 3,

    /// <summary>
    /// Never ran (refused, run out or cancelled); kept only so the two guilds wait before declaring again, and
    /// dropped once that wait is over
    /// </summary>
    Dropped = 4
}

/// <summary>A war between two guilds (docs/design/guilds/guild-wars.md). The lower guild id is always <see cref="GuildAId"/></summary>
public class GuildWar
{
    public uint Id { get; set; }
    public uint GuildAId { get; set; }
    public uint GuildBId { get; set; }

    /// <summary>The guild whose leader declared (A or B)</summary>
    public uint DeclaredBy { get; set; }

    public byte Type { get; set; }
    public GuildWarStatus Status { get; set; }
    public DateTime DeclaredAt { get; set; }

    /// <summary>When an unanswered declaration runs out</summary>
    public DateTime ExpiresAt { get; set; }

    public DateTime? StartsAt { get; set; }
    public DateTime? EndsAt { get; set; }
    public DateTime? EndedAt { get; set; }

    /// <summary>A running war on a map of its own: when the process that serves the map last said it runs it (null: not since the start)</summary>
    public DateTime? HostSeenAt { get; set; }
    public int ScoreA { get; set; }
    public int ScoreB { get; set; }

    /// <summary>Kills of different victims each guild made in the war (the ladder moves only for a real fight)</summary>
    public int KillsA { get; set; }

    public int KillsB { get; set; }

    /// <summary>The winner of an ended war; <c>null</c> for a draw (or a war that is not ended)</summary>
    public uint? WinnerId { get; set; }

    public Guild GuildA { get; set; } = null!;
    public Guild GuildB { get; set; } = null!;

    internal static void Configure(EntityTypeBuilder<GuildWar> builder, DatabaseFacade database)
    {
        builder.HasOne(x => x.GuildA).WithMany().HasForeignKey(x => x.GuildAId).OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(x => x.GuildB).WithMany().HasForeignKey(x => x.GuildBId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(x => new { x.GuildAId, x.GuildBId });
        builder.HasIndex(x => x.Status);
    }
}

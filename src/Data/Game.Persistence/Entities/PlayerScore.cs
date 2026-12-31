using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pallasite.Game.Persistence.Entities;

/// <summary>
/// A number of a feature for a character (AR-04, docs/design/combat/arenas.md). Changed only by adding, never from a value kept in memory,
/// so a character that has left or plays on another process keeps its points. It goes with the character
/// </summary>
public class PlayerScore
{
    public const int MaxNameLength = 32;

    /// <summary>The id of the feature, put by the core</summary>
    public string Feature { get; set; } = "";

    public string List { get; set; } = "";
    public uint PlayerId { get; set; }
    public Player Player { get; set; } = null!;
    public int Value { get; set; }

    internal static void Configure(EntityTypeBuilder<PlayerScore> builder, DatabaseFacade database)
    {
        builder.HasKey(x => new { x.Feature, x.List, x.PlayerId });
        builder.Property(x => x.Feature).HasMaxLength(MaxNameLength);
        builder.Property(x => x.List).HasMaxLength(MaxNameLength);
        // the order of the best: from the highest, and the oldest character first
        builder.HasIndex(x => new { x.Feature, x.List, x.Value, x.PlayerId }).IsDescending(false, false, true, false);
        builder.HasOne(x => x.Player).WithMany().HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
    }
}

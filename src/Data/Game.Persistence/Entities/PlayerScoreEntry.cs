using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pallasite.Game.Persistence.Entities;

/// <summary>
/// A recent entry of a feature for a character (the last matches of the arena): the newest <c>ScoreEntry.Keep</c> of each character and list are kept,
/// the others are deleted by the write that adds a new one. It goes with the character; the other character is not a foreign key, so that the
/// entry stays when that one is deleted (its name is then empty)
/// </summary>
public class PlayerScoreEntry
{
    public long Id { get; set; }
    public string Feature { get; set; } = "";
    public string List { get; set; } = "";
    public uint PlayerId { get; set; }
    public Player Player { get; set; } = null!;
    public uint OtherId { get; set; }
    public DateTime At { get; set; }
    public int Points { get; set; }
    public byte Outcome { get; set; }

    internal static void Configure(EntityTypeBuilder<PlayerScoreEntry> builder, DatabaseFacade database)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Feature).HasMaxLength(PlayerScore.MaxNameLength);
        builder.Property(x => x.List).HasMaxLength(PlayerScore.MaxNameLength);
        // the newest of a character in a list, and the delete of the oldest ones, are both a range of this index
        builder.HasIndex(x => new { x.Feature, x.List, x.PlayerId, x.Id });
        builder.HasOne(x => x.Player).WithMany().HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.Cascade);
    }
}

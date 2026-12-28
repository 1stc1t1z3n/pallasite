using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pallasite.Game.Persistence.Entities.Guilds;

/// <summary>A guild's mark, the small picture by its members' names. It goes with its guild (cascade)</summary>
public class GuildMark
{
    public uint GuildId { get; set; }

    /// <summary>Its place on the client's sheets: the lowest free one when the guild got its first mark, kept from then on</summary>
    public int Number { get; set; }

    /// <summary>16x12 pixels, blue green red alpha, from the top left</summary>
#pragma warning disable CA1819 // a column
    public byte[] Picture { get; set; } = [];
#pragma warning restore CA1819

    internal static void Configure(EntityTypeBuilder<GuildMark> builder)
    {
        builder.HasKey(x => x.GuildId);
        builder.Property(x => x.GuildId).ValueGeneratedNever();
        builder.HasIndex(x => x.Number).IsUnique();
        builder.Property(x => x.Picture).HasMaxLength(768);
        builder.HasOne<Guild>().WithOne().HasForeignKey<GuildMark>(x => x.GuildId).OnDelete(DeleteBehavior.Cascade);
    }
}

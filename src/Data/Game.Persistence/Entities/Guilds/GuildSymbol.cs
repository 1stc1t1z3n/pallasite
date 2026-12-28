using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pallasite.Game.Persistence.Entities.Guilds;

/// <summary>A guild's emblem, the picture on its plot. It goes with its guild (cascade) and stays when the plot is lost</summary>
public class GuildSymbol
{
    public uint GuildId { get; set; }

    /// <summary>A JPEG of 64 by 128</summary>
#pragma warning disable CA1819 // a column
    public byte[] Image { get; set; } = [];
#pragma warning restore CA1819

    internal static void Configure(EntityTypeBuilder<GuildSymbol> builder)
    {
        builder.HasKey(x => x.GuildId);
        builder.Property(x => x.GuildId).ValueGeneratedNever();
        builder.Property(x => x.Image).HasMaxLength(32 * 1024);
        builder.HasOne<Guild>().WithOne().HasForeignKey<GuildSymbol>(x => x.GuildId).OnDelete(DeleteBehavior.Cascade);
    }
}

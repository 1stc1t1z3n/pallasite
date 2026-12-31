using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pallasite.Game.Persistence.Entities.Guilds;

/// <summary>
/// One change of a guild's money (docs/design/guilds/guild-land.md): who, how much, when. Written with the change itself, so it is also what tells a
/// write that is tried again that it was already made. Kept after the guild is gone.
/// </summary>
public class GuildMoneyMove
{
    public Guid Id { get; set; }
    public uint GuildId { get; set; }
    public uint PlayerId { get; set; }

    /// <summary>Into the guild positive, out of it negative</summary>
    public long Amount { get; set; }

    public DateTime At { get; set; }

    internal static void Configure(EntityTypeBuilder<GuildMoneyMove> builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Id).ValueGeneratedNever();
        builder.HasIndex(x => new { x.GuildId, x.At });
    }
}

using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pallasite.Game.Persistence.Entities;

/// <summary>
/// A flag of the whole server or of one kingdom (QM-09), a name and a number: the bell of a village rung so many times, an
/// event that is on. Written through the write-behind queue (<see cref="WriteBehindQueue.AddFlag"/>, <see cref="WriteBehindQueue.SetFlag"/>),
/// the memory of the game server is a copy that is read once at the start. A flag at 0 may have no row.
/// </summary>
public class GameFlag
{
    public const int MaxNameLength = 64;

    public string Name { get; set; } = "";
    public long Value { get; set; }

    internal static void Configure(EntityTypeBuilder<GameFlag> builder, DatabaseFacade database)
    {
        builder.HasKey(x => x.Name);
        builder.Property(x => x.Name).HasMaxLength(MaxNameLength);
    }
}

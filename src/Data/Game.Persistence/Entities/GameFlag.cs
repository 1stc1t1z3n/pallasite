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

    /// <summary>A value stays within plus and minus this: an addition stops at it (in memory and in the database), so no flag can near the end of 64 bits and fail a batch that is tried again for ever</summary>
    public const long MaxValue = 1_000_000_000_000_000;

    /// <summary>Lower case letters, digits, <c>_</c> and <c>-</c>, up to <see cref="MaxNameLength"/>: one form in memory and in the database (MySQL does not tell <c>Bell</c> from <c>bell</c>)</summary>
    public static bool IsValidName([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? name) =>
        name is { Length: > 0 and <= MaxNameLength } && name.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-');

    /// <summary>Throws for a name or a number that a flag cannot have: a mistake of the code, refused where it is made and not inside a batch</summary>
    public static void Check(string name, long number)
    {
        if (!IsValidName(name)) throw new ArgumentException("A flag name is lower case letters, digits, _ and -, up to 64", nameof(name));
        if (number is < -MaxValue or > MaxValue) throw new ArgumentOutOfRangeException(nameof(number), number, "A flag value stays within plus and minus 10^15");
    }

    public string Name { get; set; } = "";
    public long Value { get; set; }

    internal static void Configure(EntityTypeBuilder<GameFlag> builder, DatabaseFacade database)
    {
        builder.HasKey(x => x.Name);
        builder.Property(x => x.Name).HasMaxLength(MaxNameLength);
    }
}

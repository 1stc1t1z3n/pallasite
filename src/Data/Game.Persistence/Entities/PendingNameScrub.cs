using System.ComponentModel.DataAnnotations;

namespace Pallasite.Game.Persistence.Entities;

/// <summary>
/// A name that an account erasure still has to take out of the staff logs. Written in the transaction that removes the character and
/// deleted when its name is gone from the logs, so a cut in between is finished by the next run.
/// </summary>
public class PendingNameScrub
{
    public required Guid Id { get; init; }
    [StringLength(24)] public required string Name { get; init; }
    public required DateTime CreatedAt { get; init; }
}

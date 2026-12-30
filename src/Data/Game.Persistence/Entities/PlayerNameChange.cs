using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;

namespace Pallasite.Game.Persistence.Entities;

/// <summary>
/// One change of a character's name: the audit of it, and until <see cref="ReservedUntil"/> nobody can take the old name. No
/// foreign key: the line stays when the character is deleted
/// </summary>
[Index(nameof(OldNameKey))]
public class PlayerNameChange
{
    public Guid Id { get; init; }
    public required uint PlayerId { get; init; }
    public required Guid AccountId { get; init; }
    [StringLength(24)] public required string OldName { get; init; }
    /// <summary>What the check of a reserved name searches by, so that a plain index serves it on every provider</summary>
    [StringLength(24)] public string OldNameKey { get => OldName.ToLowerInvariant(); private set { } }

    [StringLength(24)] public required string NewName { get; init; }
    public required DateTime At { get; init; }
    public required DateTime ReservedUntil { get; init; }
}

namespace Pallasite.Game.Persistence;

/// <summary>
/// A change of the storage of an account was refused whole because the rows it was read from are not as they were (S2-60):
/// another core changed them, for instance after the lock of the storage expired. Nothing of the unit was written;
/// the caller reloads from the database.
/// </summary>
public sealed class StorageConflictException : InvalidOperationException
{
    /// <summary>
    /// The conflict was the hold of a market listing or take (somebody else has it, or its time ran out), not a row of the player's own bag or
    /// storage: in the first case memory is right and goes back, in the second memory and database disagree about the player's own items
    /// </summary>
    public bool Market { get; init; }

    /// <summary>The conflict was a name mark the character has already: nothing of the player's own items is in doubt, memory goes back</summary>
    public bool NameMark { get; init; }

    public StorageConflictException() : base("The storage or the bag changed since it was read: the move was refused")
    {
    }

    public StorageConflictException(string message) : base(message)
    {
    }

    public StorageConflictException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

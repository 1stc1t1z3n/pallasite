namespace Pallasite.Game.Persistence;

/// <summary>
/// A change of the storage of an account was refused whole because the rows it was read from are not as they were (S2-60):
/// another core changed them, for instance after the lock of the storage expired. Nothing of the unit was written;
/// the caller reloads from the database.
/// </summary>
public sealed class StorageConflictException : InvalidOperationException
{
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

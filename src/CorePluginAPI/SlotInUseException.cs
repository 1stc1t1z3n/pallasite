namespace Pallasite.API;

/// <summary>
/// The slot of the account a create asked for has a character: two creates raced past the check, and the database's unique index let one in.
/// Nothing of the refused create was written.
/// </summary>
public sealed class SlotInUseException : InvalidOperationException
{
    public SlotInUseException()
    {
    }

    public SlotInUseException(string message) : base(message)
    {
    }

    public SlotInUseException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

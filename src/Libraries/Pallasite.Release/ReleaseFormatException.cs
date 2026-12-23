namespace Pallasite.Release;

/// <summary>An index, a pack or a chunk that is not what the format allows</summary>
public sealed class ReleaseFormatException : Exception
{
    public ReleaseFormatException(string message) : base(message)
    {
    }

    public ReleaseFormatException(string message, Exception inner) : base(message, inner)
    {
    }

    public ReleaseFormatException()
    {
    }
}

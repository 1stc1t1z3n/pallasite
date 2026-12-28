namespace Pallasite.Networking;

/// <summary>
/// Service to read packets from a (network) stream
/// </summary>
public interface IPacketReader
{
    /// <summary>
    /// Reads packets from a (network) stream.
    /// </summary>
    /// <param name="stream">The stream to read from</param>
    /// <param name="token"></param>
    /// <returns>An <see cref="IAsyncEnumerable{T}"/> which yields every time a new package is successfully read</returns>
    IAsyncEnumerable<object> EnumerateAsync(Stream stream, CancellationToken token = default);

    /// <summary>
    /// As <see cref="EnumerateAsync(Stream, CancellationToken)"/>, for a connection that may at times send a packet larger than the read
    /// buffer: <paramref name="mayReadLargePackets"/> is asked as such a packet is read
    /// </summary>
    IAsyncEnumerable<object> EnumerateAsync(Stream stream, Func<bool> mayReadLargePackets, CancellationToken token = default) =>
        EnumerateAsync(stream, token);

    /// <summary>The header of a packet this reader read, without allocating (S2-35); false if not one of its own</summary>
    bool TryGetHeader(object packet, out byte header)
    {
        header = 0;
        return false;
    }
}
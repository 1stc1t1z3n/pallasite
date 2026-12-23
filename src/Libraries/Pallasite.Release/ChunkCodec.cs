using System.Buffers;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Pallasite.Release;

/// <summary>Turns the bytes stored in a pack back into the chunk, and refuses anything that is not that chunk</summary>
public static class ChunkCodec
{
    /// <summary>
    /// The decoded bytes of <paramref name="chunk"/>, or null if <paramref name="stored"/> is not it (wrong length, bad zstd, wrong
    /// SHA-256). The output buffer has the length the index declares, which the index parser caps: a small input cannot make it grow.
    /// </summary>
    public static byte[]? Decode(Chunk chunk, ReadOnlySpan<byte> stored)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        if (stored.Length != chunk.StoredLength) return null;
        byte[] raw;
        if (chunk.Compressed)
        {
            raw = new byte[chunk.RawLength];
            if (!TryDecompress(stored, raw)) return null;
        }
        else
        {
            raw = stored.ToArray();
        }

        return IsChunk(chunk, raw) ? raw : null;
    }

    /// <summary>
    /// The largest window a frame may declare: 2^22 is the size of the largest chunk, and a frame cut from at most that many bytes never needs more.
    /// The platform's own default accepts frames that declare windows up to 2^30 (a decoder would then ask for that much memory), so it is not used.
    /// </summary>
    public const int MaxWindowLog = 22;

    /// <summary>Any refusal, and any exception the decoder throws on bad data, is the same answer: not the chunk</summary>
    private static bool TryDecompress(ReadOnlySpan<byte> stored, Span<byte> raw)
    {
        try
        {
            using var decoder = new ZstandardDecoder(MaxWindowLog);
            var status = decoder.Decompress(stored, raw, out var consumed, out var written);
            return status == OperationStatus.Done && consumed == stored.Length && written == raw.Length;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or InvalidOperationException or NotSupportedException or OutOfMemoryException)
        {
            return false;
        }
    }

    /// <summary>Whether <paramref name="raw"/> is the chunk: its length and its SHA-256</summary>
    public static bool IsChunk(Chunk chunk, ReadOnlySpan<byte> raw)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        return raw.Length == chunk.RawLength && Convert.ToHexStringLower(SHA256.HashData(raw)) == chunk.Id;
    }
}

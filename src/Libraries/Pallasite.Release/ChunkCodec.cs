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
            if (!ZstandardDecoder.TryDecompress(stored, raw, out var written) || written != chunk.RawLength) return null;
        }
        else
        {
            raw = stored.ToArray();
        }

        return IsChunk(chunk, raw) ? raw : null;
    }

    /// <summary>Whether <paramref name="raw"/> is the chunk: its length and its SHA-256</summary>
    public static bool IsChunk(Chunk chunk, ReadOnlySpan<byte> raw)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        return raw.Length == chunk.RawLength && Convert.ToHexStringLower(SHA256.HashData(raw)) == chunk.Id;
    }
}

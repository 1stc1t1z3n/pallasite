using System.Security.Cryptography;
using AwesomeAssertions;
using Pallasite.Release;
using Xunit;

namespace Release.Tests;

public sealed class ChunkCodecTests
{
    /// <summary>A zstd frame that declares a window of 2^(10+exponent) and holds one raw block of zeros</summary>
    private static byte[] Frame(int exponent, int length)
    {
        var frame = new List<byte> { 0x28, 0xB5, 0x2F, 0xFD, 0x00, (byte)(exponent << 3) };
        var header = (length << 3) | 1; // last block, raw
        frame.AddRange([(byte)header, (byte)(header >> 8), (byte)(header >> 16)]);
        frame.AddRange(new byte[length]);
        return [.. frame];
    }

    private static Chunk ChunkOf(byte[] stored, int raw) =>
        new(Convert.ToHexStringLower(SHA256.HashData(new byte[raw])), 0, 0, stored.Length, raw, true);

    [Fact]
    public void AValidFrameWithASmallWindow_IsDecoded()
    {
        var stored = Frame(0, 1000);
        ChunkCodec.Decode(ChunkOf(stored, 1000), stored).Should().Equal(new byte[1000]);
    }

    [Theory]
    [InlineData(13)] // 2^23, past the largest chunk
    [InlineData(17)] // 2^27, what the platform accepts by default
    [InlineData(20)] // 2^30
    public void AFrameThatDeclaresAHugeWindow_IsRefused_NotDecoded(int exponent)
    {
        var stored = Frame(exponent, 1000);
        ChunkCodec.Decode(ChunkOf(stored, 1000), stored).Should().BeNull();
    }

    [Fact]
    public void GarbageATruncatedFrameAndTheWrongLength_AreRefusedWithoutAnException()
    {
        var good = Frame(0, 1000);
        var cut = good.AsSpan(0, good.Length - 5).ToArray();
        ChunkCodec.Decode(ChunkOf(cut, 1000), cut).Should().BeNull();
        var garbage = new byte[good.Length];
        RandomNumberGenerator.Fill(garbage);
        ChunkCodec.Decode(ChunkOf(garbage, 1000), garbage).Should().BeNull();
        ChunkCodec.Decode(ChunkOf(good, 999), good).Should().BeNull("the frame holds more than the index says");
        ChunkCodec.Decode(ChunkOf(good, 1001), good).Should().BeNull("the frame holds less than the index says");
    }
}

using System.Buffers.Binary;
using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.Game.Services;
using Xunit;

namespace Core.Tests;

/// <summary>The terrain read from <c>server_attr</c>: every cell of every sectree keeps its flags, whatever the server keeps them in</summary>
public sealed class MapAttributeProviderTests : IDisposable
{
    private const int CELLS = 128, CELL = 50, SECTREE = CELLS * CELL;
    private readonly string _folder = Directory.CreateTempSubdirectory("qc-attr-").FullName;

    [Fact]
    public async Task EveryCellKeepsItsFlags()
    {
        // 4 x 4 sectrees (one map unit): mixed ones, and whole ones of each kind, some of them twice
        var written = new uint[16][];
        for (var s = 0; s < written.Length; s++)
        {
            written[s] = new uint[CELLS * CELLS];
            for (var i = 0; i < CELLS * CELLS; i++)
                written[s][i] = (s % 4) switch { 0 => (uint)(i * 7 + s) & 0x87, 1 => 1, 2 => 0, _ => i == s ? 0x80u : 4 };
        }

        var file = Path.Combine(_folder, "maps", "m", "server_attr");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await using (var stream = File.Create(file))
        {
            Write(stream, 4);
            Write(stream, 4);
            foreach (var sectree in written)
            {
                var block = Stored(sectree);
                Write(stream, block.Length);
                await stream.WriteAsync(block, TestContext.Current.CancellationToken);
            }
        }

        using var files = new PhysicalFileProvider(_folder);
        var corner = new Coordinates(25_600, 51_200);
        var read = await new MapAttributeProvider(files, NullLogger<MapAttributeProvider>.Instance)
            .GetAttributesAsync("m", corner, 1, 1, TestContext.Current.CancellationToken);

        var wrong = 0;
        for (var s = 0; s < written.Length; s++)
        for (var i = 0; i < CELLS * CELLS; i++)
        {
            var at = corner + new Coordinates((uint)(s % 4 * SECTREE + i % CELLS * CELL), (uint)(s / 4 * SECTREE + i / CELLS * CELL));
            if (read!.GetAttributesAt(at) != (EMapAttributes)written[s][i]) wrong++;
        }

        wrong.Should().Be(0);
    }

    private static void Write(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        stream.Write(bytes);
    }

    /// <summary>The cells as one run of literals: valid to the decompressor, with nothing compressed</summary>
    private static byte[] Stored(uint[] cells)
    {
        var length = cells.Length * 4 - 18;
        var zeros = (length - 1) / 255;
        byte[] block = [.. new byte[1 + zeros], (byte)(length - zeros * 255), .. new byte[cells.Length * 4], 0x11, 0, 0];
        for (var i = 0; i < cells.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(block.AsSpan(2 + zeros + i * 4), cells[i]);
        return block;
    }

    public void Dispose() => Directory.Delete(_folder, true);
}

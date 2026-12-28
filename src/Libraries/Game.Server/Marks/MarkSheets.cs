using System.Buffers.Binary;

namespace Pallasite.Game.Marks;

/// <summary>
/// How guild marks lie on the client's sheets: a mark is 16x12 pixels of 4 bytes, a block 4x4 marks, a sheet 512x512 with 8 blocks across and
/// 10 down, so 32 marks to a row and 1,280 to a sheet
/// </summary>
internal static class MarkSheets
{
    public const int Width = 16, Height = 12, MarkBytes = Width * Height * 4;
    public const int Sheets = 5, MarksPerRow = 32, MarksPerSheet = 1280, Blocks = 80;
    public const int BlockBytes = 4 * Width * 4 * Height * 4;

    /// <summary>The blocks of a sheet with these marks on it (number on the sheet, 0 to 1279; picture)</summary>
    public static byte[][] Draw(IEnumerable<(int Number, byte[] Picture)> marks)
    {
        var blocks = new byte[Blocks][];
        for (var i = 0; i < Blocks; i++) blocks[i] = new byte[BlockBytes];
        foreach (var (number, picture) in marks)
        {
            var (column, row) = (number % MarksPerRow, number / MarksPerRow);
            var block = blocks[row / 4 * 8 + column / 4];
            for (var y = 0; y < Height; y++)
            {
                picture.AsSpan(y * Width * 4, Width * 4).CopyTo(block.AsSpan(((row % 4 * Height + y) * 4 * Width + column % 4 * Width) * 4));
            }
        }

        return blocks;
    }

    /// <summary>A sheet ready to be served: each block's CRC and the block packed</summary>
    public sealed class Packed(uint[] crcs, byte[][] blocks)
    {
        /// <summary>What the client has not got: number, packed length and the packed block, for each whose CRC differs</summary>
        public (uint Count, byte[] Data) Changed(ReadOnlySpan<uint> theirs)
        {
            var data = new List<byte>();
            uint count = 0;
            Span<byte> length = stackalloc byte[4];
            for (var i = 0; i < blocks.Length; i++)
            {
                if (crcs[i] == theirs[i]) continue;
                BinaryPrimitives.WriteInt32LittleEndian(length, blocks[i].Length);
                data.Add((byte)i);
                data.AddRange(length);
                data.AddRange(blocks[i]);
                count++;
            }

            return (count, [.. data]);
        }
    }

    public static Packed Pack(byte[][] blocks) =>
        new([.. blocks.Select(x => Crc32(x))], [.. blocks.Select(x => Lzo1x.Compress(x))]);

    private static readonly uint[] CrcTable = [.. Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
        return c;
    })];

    /// <summary>The CRC-32 of zip and PNG</summary>
    public static uint Crc32(ReadOnlySpan<byte> data)
    {
        var crc = uint.MaxValue;
        foreach (var b in data) crc = CrcTable[(byte)(crc ^ b)] ^ (crc >> 8);
        return ~crc;
    }
}
